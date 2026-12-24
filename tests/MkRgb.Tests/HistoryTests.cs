using MkRgb.Core;

namespace MkRgb.Tests;

public sealed class HistoryTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mk-rgb-history-").FullName;
    public void Dispose() => Directory.Delete(folder, true);
    static readonly long Start = new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    static float Value(int sensor, int tick) => sensor switch { 0 => 42, 1 => 40 + MathF.Sin(tick * .01f) * 9, 2 => (tick * 7919 % 1000) / 7f, _ => tick % 50 < 10 ? float.NaN : tick };
    static readonly string[] Ids = ["/still", "/smooth", "/noisy", "/gaps,\"quoted\""];
    static void Fill(History h, int ticks, int from = 0) { for (var t = from; t < from + ticks; t++) h.Add(Start + t * 1000L, Ids, [Value(0, t), Value(1, t), Value(2, t), Value(3, t)]); }
    static void Check(History h, int ticks)
    {
        for (var s = 0; s < Ids.Length; s++)
        {
            var got = h.Read(Ids[s], Start, Start + ticks * 1000L, ticks * 4).ToDictionary(p => p.At / 1000 * 1000, p => p.Average);
            for (var t = 0; t < ticks; t++)
            {
                var want = Value(s, t);
                if (float.IsNaN(want)) Assert.False(got.ContainsKey(Start + t * 1000L));
                else Assert.Equal(want, got[Start + t * 1000L]);
            }
        }
    }
    [Theory]
    [InlineData(1)]
    [InlineData(599)]
    [InlineData(600)]
    [InlineData(601)]
    [InlineData(2500)]
    public void ReadingsComeBackExactly(int ticks) { using (var h = new History(folder)) { Fill(h, ticks); Check(h, ticks); } using (var h = new History(folder)) Check(h, ticks); }
    [Fact]
    public void ACrashLosesAtMostThirtySeconds()
    {
        var copy = Directory.CreateTempSubdirectory("mk-rgb-crash-").FullName;
        try
        {
            using (var h = new History(folder))
            {
                Fill(h, 1000);
                // What is on disk at this moment is what a power cut would leave.
                foreach (var f in Directory.GetFiles(folder)) { using var from = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var to = File.Create(Path.Combine(copy, Path.GetFileName(f))); from.CopyTo(to); }
            }
            using var back = new History(copy);
            Assert.True(back.Read("/still", Start, Start + 1_000_000, 4000).Count >= 970);
            Fill(back, 100, 1000);
            Assert.Equal(1000 + 99, (back.Read("/still", Start, Start + 2_000_000, 4000)[^1].At - Start) / 1000);
        }
        finally { Directory.Delete(copy, true); }
    }
    [Fact]
    public void ADamagedFileNeverStopsTheApp()
    {
        using (var h = new History(folder)) Fill(h, 1800);
        var random = new Random(5);
        var good = Directory.GetFiles(folder).ToDictionary(f => f, File.ReadAllBytes);
        foreach (var (f, bytes) in good.Where(g => !g.Key.EndsWith(".txt") && g.Value.Length > 0))
            for (var round = 0; round < 40; round++)
            {
                foreach (var x in Directory.GetFiles(folder)) File.Delete(x);
                foreach (var (name, content) in good) File.WriteAllBytes(name, content);
                var broken = (byte[])bytes.Clone();
                if (round % 2 == 0) broken[random.Next(broken.Length)] ^= (byte)random.Next(1, 256); else broken = broken[..random.Next(broken.Length)];
                File.WriteAllBytes(f, broken);
                using var h = new History(folder);
                _ = h.Read("/smooth", Start, Start + 2_000_000);
                h.Add(Start + 5_000_000, ["/still"], [1]);
                Assert.NotEmpty(h.Read("/still", Start + 4_999_000, Start + 5_001_000));
            }
    }
    [Fact]
    public void ManyPointsAreSummedUpWithoutLosingPeaks()
    {
        using var h = new History(folder);
        for (var t = 0; t < 5000; t++) h.Add(Start + t * 1000L, ["/x"], [t == 3210 ? 99 : 1]);
        var p = h.Read("/x", Start, Start + 5_000_000, 100);
        Assert.InRange(p.Count, 50, 110);
        Assert.Equal(99, p.Max(x => x.High));
        Assert.Equal(1, p.Min(x => x.Low));
    }
    [Fact]
    public void OldDaysAreDeletedAndNewOnesStay()
    {
        using var h = new History(folder);
        var now = DateTimeOffset.UtcNow;
        for (var d = 12; d >= 0; d--) h.Add(now.AddDays(-d).ToUnixTimeMilliseconds(), ["/x"], [d]);
        h.Prune(7);
        var left = h.Read("/x", now.AddDays(-20).ToUnixTimeMilliseconds(), now.AddDays(1).ToUnixTimeMilliseconds(), 4000);
        Assert.InRange(left.Count, 7, 9);
        Assert.Equal(0, left[^1].Average);
    }
    static string[][] Export(History h, Func<string, string>? title = null, int most = 20_000)
    {
        var text = new StringWriter(); h.Export(text, title, most);
        return [.. text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').Split(','))];
    }
    [Fact]
    public void ExportIsATableWithEveryReading()
    {
        using var h = new History(folder);
        Fill(h, 1500);
        var rows = Export(h, id => id == "/still" ? "Still, \"warm\"" : id.Trim('/').Replace(",\"quoted\"", ""));
        Assert.Equal(["Time", "\"Still", " \"\"warm\"\"\"", "smooth", "noisy", "gaps"], rows[0]);
        Assert.Equal(1501, rows.Length);
        for (var t = 0; t < 1500; t++)
        {
            var r = rows[t + 1];
            Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Start + t * 1000L).LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"), r[0]);
            for (var s = 0; s < 4; s++)
                if (float.IsNaN(Value(s, t))) Assert.Equal("", r[s + 1]);
                else Assert.Equal(Value(s, t), double.Parse(r[s + 1], System.Globalization.CultureInfo.InvariantCulture), .00051);
        }
    }
    [Fact]
    public void ALongExportHasFewerRowsWithAverages()
    {
        using var h = new History(folder);
        for (var t = 0; t < 6000; t++) h.Add(Start + t * 1000L, ["/x", "/never"], [t % 60, float.NaN]);
        var rows = Export(h, null, 101);
        Assert.Equal(["Time", "/x"], rows[0]); // A sensor without readings gets no column.
        Assert.Equal(101, rows.Length);
        Assert.All(rows[1..], r => Assert.Equal("29.5", r[1]));
        using var empty = new History(Path.Combine(folder, "empty")); Assert.Single(Export(empty));
    }
    [Fact]
    public async Task RecordingGoesOnDuringAnExport()
    {
        using var h = new History(folder);
        Fill(h, 2000); var written = 0;
        var exports = Task.Run(() => { while (Volatile.Read(ref written) == 0) { var rows = Export(h); Assert.True(rows.Length > 2000); Assert.Equal(rows.Length, rows.Select(r => r[0]).Distinct().Count()); } });
        Fill(h, 4000, 2000); Volatile.Write(ref written, 1);
        await exports;
        Assert.Equal(6001, Export(h).Length);
    }
    [Fact]
    public async Task ReadingWhileRecordingIsSafe()
    {
        using var h = new History(folder);
        var reader = Task.Run(() => { for (var i = 0; i < 300; i++) _ = h.Read("/noisy", Start, Start + 9_000_000, 200); });
        Fill(h, 3000);
        await reader;
        Check(h, 3000);
    }
    [Fact]
    public void WritesAreSmall()
    {
        using var h = new History(folder);
        var ids = Enumerable.Range(0, 241).Select(i => "/s" + i).ToArray();
        var v = new float[241];
        for (var t = 0; t < 3600; t++) { for (var i = 0; i < 241; i++) v[i] = i % 3 == 0 ? 5 : MathF.Round(40 + MathF.Sin((t + i) * .02f) * 5, 1); h.Add(Start + t * 1000L, ids, v); }
        Assert.True(h.BytesWritten < 8_000_000, $"{h.BytesWritten} bytes in an hour");
    }
}
