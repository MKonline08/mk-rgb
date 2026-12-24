using System.Buffers.Binary;
using System.IO.Compression;

namespace MkRgb.Core;

/// <param name="Low">Lowest reading in the slice of time this point covers.</param>
public readonly record struct HistoryPoint(long At, float Low, float Average, float High);

/// <summary>
/// Sensor history in one file per UTC day. Readings collect in memory for ten minutes, then each sensor's column is
/// compressed on its own, so a chart reads only the column it needs. A small journal protects the open block from
/// crashes. Old days are removed by deleting their file, which returns the space at once.
/// </summary>
public sealed class History : IDisposable
{
    const uint Magic = 0x31424B4D; // "MKB1"
    public const int BlockTicks = 600;
    const int HeaderSize = 28, EntrySize = 24;
    readonly string folder;
    readonly object sync = new();
    readonly List<string> names = [];
    readonly Dictionary<string, int> indexes = [];
    readonly long[] times = new long[BlockTicks];
    float[][] columns = [];
    int ticks;
    FileStream? journal;
    readonly MemoryStream queued = new();
    float[] journaled = [];
    int sinceFlush;
    long lastTick;
    string NamesPath => Path.Combine(folder, "sensors.txt");
    string JournalPath => Path.Combine(folder, "open.mkj");
    public long BytesWritten { get; private set; }

    public History(string folder)
    {
        this.folder = folder;
        Directory.CreateDirectory(folder);
        if (File.Exists(NamesPath))
            foreach (var n in File.ReadAllLines(NamesPath)) { indexes.TryAdd(n, names.Count); names.Add(n); }
        columns = [.. names.Select(_ => NewColumn())];
        Recover();
        journal = SettingsStore.Patiently(() => new FileStream(JournalPath, FileMode.Create, FileAccess.Write, FileShare.Read, 1));
        ResetJournal();
    }
    static float[] NewColumn() { var c = new float[BlockTicks]; Array.Fill(c, float.NaN); return c; }
    int IndexOf(string id)
    {
        if (indexes.TryGetValue(id, out var i)) return i;
        if (id.AsSpan().IndexOfAny('\r', '\n') >= 0) id = id.ReplaceLineEndings(" ");
        i = names.Count;
        names.Add(id);
        indexes[id] = i;
        File.AppendAllText(NamesPath, id + "\n");
        Array.Resize(ref columns, i + 1);
        columns[i] = NewColumn();
        return i;
    }

    /// <summary>Records one moment. Values that are missing or not finite are stored as gaps.</summary>
    public void Add(long at, IReadOnlyList<string> ids, ReadOnlySpan<float> values)
    {
        lock (sync)
        {
            if (at <= lastTick) return;
            // A block covers one stretch of one day, so start a new one after a gap or at midnight.
            if (ticks > 0 && (at - times[ticks - 1] > 60_000 || at / 86_400_000 != times[0] / 86_400_000)) Seal();
            lastTick = at;
            times[ticks] = at;
            for (var i = 0; i < values.Length; i++)
            {
                var c = IndexOf(ids[i]); // May replace the columns array, so look it up first.
                columns[c][ticks] = float.IsFinite(values[i]) ? values[i] : float.NaN;
            }
            Journal(ticks);
            if (++ticks == BlockTicks) Seal();
        }
    }
    void Journal(int row)
    {
        if (journal is null) return;
        if (journaled.Length != columns.Length) { var n = journaled.Length; Array.Resize(ref journaled, columns.Length); Array.Fill(journaled, float.NaN, n, columns.Length - n); }
        using var w = new BinaryWriter(queued, System.Text.Encoding.UTF8, true);
        var start = queued.Position;
        w.Write(times[row]);
        w.Write((ushort)0);
        ushort count = 0;
        for (var i = 0; i < columns.Length; i++)
        {
            var v = columns[i][row];
            if (BitConverter.SingleToInt32Bits(v) == BitConverter.SingleToInt32Bits(journaled[i])) continue;
            journaled[i] = v;
            w.Write((ushort)i);
            w.Write(v);
            count++;
        }
        w.Flush();
        BinaryPrimitives.WriteUInt16LittleEndian(queued.GetBuffer().AsSpan((int)start + 8), count);
        if (++sinceFlush >= 30) FlushJournal();
    }
    void FlushJournal()
    {
        if (journal is null || queued.Length == 0) return;
        journal.Write(queued.GetBuffer(), 0, (int)queued.Length);
        journal.Flush();
        BytesWritten += queued.Length;
        queued.SetLength(0);
        sinceFlush = 0;
    }
    void ResetJournal()
    {
        queued.SetLength(0);
        sinceFlush = 0;
        journal?.SetLength(0);
        journaled = [];
        for (var i = 0; i < ticks; i++) Journal(i);
        FlushJournal();
    }
    void Recover()
    {
        if (!File.Exists(JournalPath)) return;
        var data = File.ReadAllBytes(JournalPath);
        var last = new float[names.Count];
        Array.Fill(last, float.NaN);
        var p = 0;
        while (p + 10 <= data.Length)
        {
            var at = BitConverter.ToInt64(data, p);
            var n = BitConverter.ToUInt16(data, p + 8);
            // The final record can be cut off if the power went out mid-write.
            if (p + 10 + n * 6 > data.Length || at <= 0) break;
            p += 10;
            var valid = true;
            for (var i = 0; i < n; i++, p += 6)
            {
                var index = BitConverter.ToUInt16(data, p);
                if (index < last.Length) last[index] = BitConverter.ToSingle(data, p + 2); else valid = false;
            }
            if (!valid || at <= lastTick) continue;
            if (ticks > 0 && (at - times[ticks - 1] > 60_000 || at / 86_400_000 != times[0] / 86_400_000)) Seal();
            times[ticks] = lastTick = at;
            for (var i = 0; i < last.Length; i++) columns[i][ticks] = last[i];
            if (++ticks == BlockTicks) Seal();
        }
    }

    string DayPath(long at) => Path.Combine(folder, DateTimeOffset.FromUnixTimeMilliseconds(at).UtcDateTime.ToString("yyyyMMdd") + ".mkh");
    void Seal()
    {
        if (ticks == 0) return;
        var block = Encode(times.AsSpan(0, ticks), columns, ticks);
        using (var f = new FileStream(DayPath(times[0]), FileMode.Append, FileAccess.Write, FileShare.Read, 1))
            f.Write(block);
        BytesWritten += block.Length;
        foreach (var c in columns) Array.Fill(c, float.NaN);
        ticks = 0;
        ResetJournal();
    }
    static byte[] Encode(ReadOnlySpan<long> times, float[][] columns, int ticks)
    {
        // Clock steps are nearly always the same, so their small differences compress to almost nothing.
        var steps = new byte[ticks * 4];
        for (var i = 1; i < ticks; i++)
        {
            var d = (int)(times[i] - times[i - 1]);
            for (var b = 0; b < 4; b++) steps[b * ticks + i] = (byte)(d >> (b * 8));
        }
        var clock = Pack(steps);
        using var body = new MemoryStream();
        using var entries = new BinaryWriter(new MemoryStream());
        var count = 0;
        for (var c = 0; c < columns.Length; c++)
        {
            var values = columns[c].AsSpan(0, ticks);
            float low = float.MaxValue, high = float.MinValue; double sum = 0; var n = 0;
            foreach (var v in values) if (!float.IsNaN(v)) { low = Math.Min(low, v); high = Math.Max(high, v); sum += v; n++; }
            if (n == 0) continue;
            var (codec, data) = EncodeColumn(values, n == ticks && low == high);
            entries.Write((ushort)c); entries.Write((byte)codec); entries.Write((byte)0);
            entries.Write((int)body.Length); entries.Write(data.Length);
            entries.Write(low); entries.Write((float)(sum / n)); entries.Write(high);
            body.Write(data);
            count++;
        }
        entries.Flush();
        var table = ((MemoryStream)entries.BaseStream).ToArray();
        using var o = new MemoryStream();
        using var w = new BinaryWriter(o);
        w.Write(Magic); w.Write(HeaderSize + clock.Length + table.Length + (int)body.Length);
        w.Write(times[0]); w.Write(ticks); w.Write(count); w.Write(clock.Length);
        w.Write(clock); w.Write(table); body.Position = 0; body.CopyTo(o);
        return o.ToArray();
    }
    static byte[] Pack(ReadOnlySpan<byte> raw)
    {
        var to = new byte[BrotliEncoder.GetMaxCompressedLength(raw.Length)];
        BrotliEncoder.TryCompress(raw, to, out var n, 11, 16);
        return to[..n];
    }
    /// <summary>Tries each layout and keeps the smallest: 0 constant, 1 split bytes, 2 list of repeated values.</summary>
    static (int, byte[]) EncodeColumn(ReadOnlySpan<float> v, bool constant)
    {
        if (constant) return (0, BitConverter.GetBytes(v[0]));
        var n = v.Length;
        var split = new byte[n * 4];
        var seen = new Dictionary<int, byte>();
        var list = new byte[n];
        var fits = true;
        for (var i = 0; i < n; i++)
        {
            var bits = BitConverter.SingleToInt32Bits(v[i]);
            for (var b = 0; b < 4; b++) split[(3 - b) * n + i] = (byte)(bits >> (b * 8));
            if (!fits) continue;
            if (!seen.TryGetValue(bits, out var k))
            {
                if (seen.Count == 255) { fits = false; continue; }
                seen[bits] = k = (byte)seen.Count;
            }
            list[i] = k;
        }
        var best = (1, Pack(split));
        if (fits)
        {
            // Numbering values from low to high keeps neighbours close, which compresses better.
            var order = seen.Keys.OrderBy(BitConverter.Int32BitsToSingle).ToArray();
            var rank = new byte[order.Length];
            var raw = new byte[1 + order.Length * 4 + n];
            raw[0] = (byte)order.Length;
            for (var r = 0; r < order.Length; r++)
            {
                rank[seen[order[r]]] = (byte)r;
                for (var b = 0; b < 4; b++) raw[1 + (3 - b) * order.Length + r] = (byte)(order[r] >> (b * 8));
            }
            for (var i = 0; i < n; i++) raw[1 + order.Length * 4 + i] = rank[list[i]];
            var packed = Pack(raw);
            if (packed.Length < best.Item2.Length) best = (2, packed);
        }
        return best;
    }
    static void DecodeColumn(int codec, ReadOnlySpan<byte> data, Span<float> to)
    {
        var n = to.Length;
        if (codec == 0) { to.Fill(BitConverter.ToSingle(data)); return; }
        Span<byte> raw = new byte[n * 4 + 1024];
        if (!BrotliDecoder.TryDecompress(data, raw, out var size)) throw new InvalidDataException("Damaged history column.");
        if (codec == 1)
        {
            if (size != n * 4) throw new InvalidDataException("Damaged history column.");
            for (var i = 0; i < n; i++)
                to[i] = BitConverter.Int32BitsToSingle(raw[i] << 24 | raw[n + i] << 16 | raw[2 * n + i] << 8 | raw[3 * n + i]);
            return;
        }
        int m = raw[0];
        if (codec != 2 || size != 1 + m * 4 + n) throw new InvalidDataException("Damaged history column.");
        for (var i = 0; i < n; i++)
        {
            int k = raw[1 + m * 4 + i];
            if (k >= m) throw new InvalidDataException("Damaged history column.");
            to[i] = BitConverter.Int32BitsToSingle(raw[1 + k] << 24 | raw[1 + m + k] << 16 | raw[1 + 2 * m + k] << 8 | raw[1 + 3 * m + k]);
        }
    }

    public IReadOnlyList<string> Sensors { get { lock (sync) return [.. names]; } }

    /// <summary>Readings between two times, merged into at most <paramref name="limit"/> points that keep every peak.</summary>
    public List<HistoryPoint> Read(string id, long from, long to, int limit = 600)
    {
        lock (sync)
        {
            if (!indexes.TryGetValue(id, out var index) || to <= from) return [];
            var width = Math.Max(1, (to - from + limit - 1) / limit);
            // Slices line up with the clock, so a chart that refreshes does not shimmer.
            var first = from - from % width;
            limit++;
            var low = new float[limit]; var high = new float[limit]; var sum = new double[limit]; var count = new long[limit];
            Array.Fill(low, float.MaxValue); Array.Fill(high, float.MinValue);
            void Put(long at, float lo, float avg, float hi, int n)
            {
                if (at < from || at > to || float.IsNaN(avg)) return;
                var k = Math.Min(limit - 1, (int)((at - first) / width));
                low[k] = Math.Min(low[k], lo); high[k] = Math.Max(high[k], hi); sum[k] += (double)avg * n; count[k] += n;
            }
            var clock = new long[BlockTicks];
            var values = new float[BlockTicks];
            foreach (var file in Days(from, to))
                Blocks(file, (f, start, n, columnCount, clockSize) =>
                {
                    if (start > to || start + 86_400_000 < from) return;
                    Span<byte> table = new byte[columnCount * EntrySize];
                    var head = f.Position;
                    f.Position = head + clockSize;
                    f.ReadExactly(table);
                    for (var c = 0; c < columnCount; c++)
                    {
                        var e = table[(c * EntrySize)..];
                        if (BinaryPrimitives.ReadUInt16LittleEndian(e) != index) continue;
                        // The summary is enough when one point covers more time than the block does.
                        if (width >= 1000L * BlockTicks && start >= from)
                        {
                            Put(start, BitConverter.ToSingle(e[12..]), BitConverter.ToSingle(e[16..]), BitConverter.ToSingle(e[20..]), n);
                            return;
                        }
                        var body = head + clockSize + table.Length;
                        var data = new byte[BinaryPrimitives.ReadInt32LittleEndian(e[8..])];
                        f.Position = body + BinaryPrimitives.ReadInt32LittleEndian(e[4..]);
                        f.ReadExactly(data);
                        DecodeColumn(e[2], data, values.AsSpan(0, n));
                        ReadClock(f, head, clockSize, start, clock.AsSpan(0, n));
                        for (var i = 0; i < n; i++) Put(clock[i], values[i], values[i], values[i], 1);
                        return;
                    }
                });
            var open = columns[index];
            for (var i = 0; i < ticks; i++) Put(times[i], open[i], open[i], open[i], 1);
            var points = new List<HistoryPoint>();
            for (var k = 0; k < limit; k++)
                if (count[k] > 0) points.Add(new(first + k * width + width / 2, low[k], (float)(sum[k] / count[k]), high[k]));
            return points;
        }
    }
    IEnumerable<string> Days(long from, long to)
    {
        for (var day = DateTimeOffset.FromUnixTimeMilliseconds(from).UtcDateTime.Date; day <= DateTimeOffset.FromUnixTimeMilliseconds(to).UtcDateTime.Date; day = day.AddDays(1))
        {
            var path = Path.Combine(folder, day.ToString("yyyyMMdd") + ".mkh");
            if (File.Exists(path)) yield return path;
        }
    }
    static void ReadClock(FileStream f, long at, int size, long start, Span<long> to)
    {
        var data = new byte[size];
        f.Position = at;
        f.ReadExactly(data);
        var n = to.Length;
        var steps = new byte[n * 4];
        if (!BrotliDecoder.TryDecompress(data, steps, out var got) || got != n * 4) throw new InvalidDataException("Damaged history clock.");
        for (var i = 0; i < n; i++)
            to[i] = i == 0 ? start : to[i - 1] + (steps[i] | steps[n + i] << 8 | steps[2 * n + i] << 16 | steps[3 * n + i] << 24);
    }
    static void Blocks(string file, Action<FileStream, long, int, int, int> visit)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096);
        Span<byte> h = stackalloc byte[HeaderSize];
        long at = 0;
        while (at + HeaderSize <= f.Length)
        {
            f.Position = at;
            f.ReadExactly(h);
            var size = BinaryPrimitives.ReadInt32LittleEndian(h[4..]);
            // Stop at a damaged or half-written block; everything before it is still good.
            if (BinaryPrimitives.ReadUInt32LittleEndian(h) != Magic || size < HeaderSize || at + size > f.Length) return;
            var n = BinaryPrimitives.ReadInt32LittleEndian(h[16..]);
            if (n is < 1 or > BlockTicks) return;
            try { visit(f, BinaryPrimitives.ReadInt64LittleEndian(h[8..]), n, BinaryPrimitives.ReadInt32LittleEndian(h[20..]), BinaryPrimitives.ReadInt32LittleEndian(h[24..])); }
            // One damaged block costs ten minutes of readings, never the rest.
            catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException or IndexOutOfRangeException or OverflowException) { }
            at += size;
        }
    }
    static readonly int[] steps = [1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];
    /// <summary>
    /// Writes a table for a spreadsheet: a row for every step in time and a column for every sensor. A long history gets
    /// longer steps with averages, or no spreadsheet could open it. Recording goes on meanwhile.
    /// </summary>
    /// <param name="title">Turns the number of a sensor into the name above its column.</param>
    public void Export(TextWriter to, Func<string, string>? title = null, int most = 20_000)
    {
        string[] heads; long[] lastTimes; float[][] lastColumns;
        lock (sync) { heads = [.. names]; lastTimes = times[..ticks]; lastColumns = [.. columns.Select(c => c[..ticks])]; }
        var files = Directory.GetFiles(folder, "????????.mkh").Order().ToArray();
        // First only a look at the tables: which sensors have readings, and from when to when.
        var used = new bool[heads.Length]; long first = long.MaxValue, last = 0;
        void Span(long from, long until) { first = Math.Min(first, from); last = Math.Max(last, until); }
        foreach (var file in files)
            Blocks(file, (f, start, n, columnCount, clockSize) =>
            {
                var table = new byte[columnCount * EntrySize]; f.Position += clockSize; f.ReadExactly(table);
                for (var c = 0; c < columnCount; c++) if (BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(c * EntrySize)) is var k && k < used.Length) used[k] = true;
                Span(start, start + n * 1000L);
            });
        for (var c = 0; c < lastColumns.Length; c++) used[c] |= lastColumns[c].Any(v => !float.IsNaN(v));
        if (lastTimes.Length > 0) Span(lastTimes[0], lastTimes[^1]);
        var show = Enumerable.Range(0, heads.Length).Where(c => used[c]).ToArray();
        static string Cell(string text) => text.AsSpan().IndexOfAny(",\"\r\n") < 0 ? text : '"' + text.Replace("\"", "\"\"") + '"';
        to.Write("Time"); foreach (var c in show) { to.Write(','); to.Write(Cell(title?.Invoke(heads[c]) ?? heads[c])); }
        to.WriteLine();
        var step = 1000L * steps.FirstOrDefault(x => (last - first) / 1000 / x < most, steps[^1]);
        var sum = new double[heads.Length]; var count = new int[heads.Length]; long row = -1, seen = 0;
        var text = new System.Text.StringBuilder();
        void Row()
        {
            if (row >= 0 && show.Any(c => count[c] > 0))
            {
                text.Append(DateTimeOffset.FromUnixTimeMilliseconds(row * step).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"));
                foreach (var c in show) { text.Append(','); if (count[c] > 0) text.Append((sum[c] / count[c]).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)); }
                text.Append(Environment.NewLine);
            }
            Array.Clear(sum); Array.Clear(count);
        }
        void Take(ReadOnlySpan<long> clock, float[]?[] values)
        {
            for (var i = 0; i < clock.Length; i++)
            {
                // The open block may have been closed and written to its file a moment ago.
                if (clock[i] <= seen) continue;
                seen = clock[i];
                if (clock[i] / step != row) { Row(); row = clock[i] / step; }
                foreach (var c in show) if (c < values.Length && values[c] is { } v && !float.IsNaN(v[i])) { sum[c] += v[i]; count[c]++; }
            }
        }
        foreach (var file in files)
        {
            Blocks(file, (f, start, n, columnCount, clockSize) =>
            {
                var head = f.Position; var clock = new long[n]; var values = new float[]?[heads.Length];
                ReadClock(f, head, clockSize, start, clock);
                var table = new byte[columnCount * EntrySize]; f.ReadExactly(table);
                var body = f.Position;
                for (var c = 0; c < columnCount; c++)
                {
                    var e = table.AsSpan(c * EntrySize);
                    if (BinaryPrimitives.ReadUInt16LittleEndian(e) is var k && k >= heads.Length) continue;
                    var data = new byte[BinaryPrimitives.ReadInt32LittleEndian(e[8..])];
                    f.Position = body + BinaryPrimitives.ReadInt32LittleEndian(e[4..]); f.ReadExactly(data);
                    DecodeColumn(e[2], data, values[k] = new float[n]);
                }
                Take(clock, values);
            });
            // Not inside the block above: a full drive must be reported, not taken for a damaged block.
            to.Write(text); text.Clear();
        }
        Take(lastTimes, lastColumns);
        Row();
        to.Write(text);
    }
    public void Prune(int days, DateTime? now = null)
    {
        var oldest = (now ?? DateTime.UtcNow).Date.AddDays(-days);
        lock (sync)
            foreach (var file in Directory.GetFiles(folder, "????????.mkh"))
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var day) && day < oldest)
                    File.Delete(file);
    }
    /// <summary>Compresses whatever is still open.</summary>
    public void Finish() { lock (sync) Seal(); }
    /// <summary>Adds finished blocks from another folder in front of this one's, matching sensors by name.</summary>
    public void Merge(string from)
    {
        lock (sync)
        {
            var map = File.ReadAllLines(Path.Combine(from, "sensors.txt")).Select(IndexOf).ToArray();
            foreach (var file in Directory.GetFiles(from, "*.mkh"))
            {
                var data = File.ReadAllBytes(file);
                Blocks(file, (f, _, _, columnCount, clockSize) =>
                {
                    var table = (int)f.Position + clockSize;
                    for (var c = 0; c < columnCount; c++)
                    {
                        var at = data.AsSpan(table + c * EntrySize);
                        BinaryPrimitives.WriteUInt16LittleEndian(at, (ushort)map[BinaryPrimitives.ReadUInt16LittleEndian(at)]);
                    }
                });
                var to = Path.Combine(folder, Path.GetFileName(file));
                using (var o = new FileStream(to + ".new", FileMode.Create))
                {
                    o.Write(data);
                    if (File.Exists(to)) { using var i = File.OpenRead(to); i.CopyTo(o); }
                }
                File.Move(to + ".new", to, true);
            }
        }
    }
    public long Size => Directory.GetFiles(folder).Sum(f => new FileInfo(f).Length);
    public void Dispose()
    {
        lock (sync)
        {
            FlushJournal();
            journal?.Dispose();
            journal = null;
        }
    }
}
