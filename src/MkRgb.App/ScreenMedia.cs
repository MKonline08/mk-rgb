using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MkRgb.Core;

namespace MkRgb.App;

/// <summary>A picture, GIF or clip that can be shown at any moment in time.</summary>
public sealed class ScreenMedia : IDisposable
{
    readonly Image? image;
    readonly int[] delays = [];
    readonly int total;
    readonly FileStream? clip;
    readonly long[] starts = [];
    readonly double fps;
    Image? shown;
    MemoryStream? held;
    int frame = -1;
    public int Width { get; }
    public int Height { get; }
    public double Seconds { get; }
    public ScreenMedia(string path)
    {
        if (path.EndsWith(".clip"))
        {
            clip = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 16);
            try
            {
                using var r = new BinaryReader(clip, System.Text.Encoding.ASCII, true);
                if (r.ReadUInt64() != Clip.Mark) throw new InvalidDataException();
                Width = r.ReadInt32(); Height = r.ReadInt32(); fps = r.ReadDouble(); var count = r.ReadInt32();
                if (Width is < 1 or > 4096 || Height is < 1 or > 4096 || !(fps is >= 1 and <= 120) || count is < 1 or > 100_000) throw new InvalidDataException();
                starts = new long[count];
                for (var i = 0; i < count; i++)
                {
                    starts[i] = clip.Position; var n = r.ReadInt32();
                    if (n is < 4 or > 20_000_000 || clip.Position + n > clip.Length || r.ReadByte() != 0xFF || r.ReadByte() != 0xD8) throw new InvalidDataException();
                    clip.Position += n - 2;
                }
                Seconds = count / fps;
            }
            catch { clip.Dispose(); throw; }
            return;
        }
        // From memory, so the file itself is never locked.
        var bytes = File.ReadAllBytes(path); if (Ending(bytes) == "") throw new InvalidDataException();
        image = Image.FromStream(new MemoryStream(bytes));
        (Width, Height) = (image.Width, image.Height);
        var frames = image.FrameDimensionsList.Contains(FrameDimension.Time.Guid) ? image.GetFrameCount(FrameDimension.Time) : 1; delays = new int[frames];
        var raw = frames > 1 && image.PropertyIdList.Contains(0x5100) ? image.GetPropertyItem(0x5100)?.Value : null;
        // GIFs count in hundredths of a second. Very small numbers mean "normal speed" to every browser.
        for (var i = 0; i < frames; i++) { var d = raw != null && raw.Length >= (i + 1) * 4 ? BitConverter.ToInt32(raw, i * 4) * 10 : 100; delays[i] = d < 20 ? 100 : d; }
        total = delays.Sum(); Seconds = frames > 1 ? total / 1000d : 0;
    }
    /// <summary>The picture for that moment. It repeats forever and stays valid until the next call.</summary>
    public Image At(double time)
    {
        if (clip != null)
        {
            var want = (int)((long)Math.Floor(Math.Max(0, time) * fps + 1e-6) % starts.Length);
            if (want == frame && shown != null) return shown;
            clip.Position = starts[want]; Span<byte> n = stackalloc byte[4]; clip.ReadExactly(n);
            var data = new byte[BitConverter.ToInt32(n)]; clip.ReadExactly(data);
            var memory = new MemoryStream(data);
            var next = Image.FromStream(memory, false, false);
            if (next.Width != Width || next.Height != Height) { next.Dispose(); throw new InvalidDataException(); }
            shown?.Dispose(); held?.Dispose();
            (shown, held, frame) = (next, memory, want);
            return shown;
        }
        if (delays.Length > 1)
        {
            var at = (int)(Math.Max(0, time) * 1000 % total); var want = 0; while (want < delays.Length - 1 && at >= delays[want]) at -= delays[want++];
            if (want != frame) { image!.SelectActiveFrame(FrameDimension.Time, want); frame = want; }
        }
        return image!;
    }
    public void Dispose() { shown?.Dispose(); held?.Dispose(); clip?.Dispose(); image?.Dispose(); }

    /// <summary>What reading a file that is damaged or not a picture can throw.</summary>
    public static bool Unreadable(Exception e) => e is ArgumentException or IOException or InvalidDataException or ExternalException or OutOfMemoryException or UnauthorizedAccessException or OverflowException;
    /// <summary>Windows can read more kinds, such as EMF, which is a list of drawing commands. Files from strangers never get that far.</summary>
    static string Ending(ReadOnlySpan<byte> start) => start.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? ".png" : start.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? ".jpg" : start.StartsWith("GIF8"u8) ? ".gif" : start.StartsWith("BM"u8) ? ".bmp" : "";
    /// <summary>Checks a picture and says which ending it gets.</summary>
    public static string Kind(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var start = new byte[8]; var ending = Ending(start.AsSpan(0, file.ReadAtLeast(start, start.Length, false)));
            if (ending == "") return "";
            file.Position = 0;
            using var i = Image.FromStream(file, false, false);
            if ((long)i.Width * i.Height > 40_000_000) throw new InvalidOperationException("That picture has too many pixels. Use a smaller one.");
            return ending;
        }
        catch (Exception e) when (Unreadable(e)) { return ""; }
    }
}
/// <summary>
/// Videos are turned into a row of small JPEGs once, at the size of the cooler. That way showing one costs next to nothing,
/// needs no video player in the background, and works with the window closed.
/// </summary>
public static class Clip
{
    public const ulong Mark = 0x0031_5049_4C43_4B4D; // "MKCLIP1"
    public const double Longest = 60;
    const int Fps = 24;
    /// <summary>Converts part of a video. The clip covers a screen of the given size and is never larger than the video.</summary>
    public static void Make(string video, string to, double start, double length, int width, int height, Action<double>? progress = null, CancellationToken stop = default)
    {
        using var v = new VideoFile(video);
        length = Math.Clamp(length, .1, Longest); start = Math.Max(0, start);
        if (v.Seconds > 0) length = Math.Clamp(length, .05, Math.Max(.05, v.Seconds - start));
        var k = Math.Min(1, Math.Max(width / (double)v.Width, height / (double)v.Height));
        int w = Math.Max(1, (int)Math.Round(v.Width * k)), h = Math.Max(1, (int)Math.Round(v.Height * k)), count = 0, most = Math.Max(1, (int)Math.Round(length * Fps));
        var temporary = to + ".tmp";
        try
        {
            using (var file = File.Create(temporary))
            using (var o = new BinaryWriter(file))
            using (var small = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            using (var jpeg = new Jpeg())
            {
                o.Write(Mark); o.Write(w); o.Write(h); o.Write((double)Fps); o.Write(0);
                byte[]? last = null;
                v.Seek(start);
                while (count < most && v.Next() is { } next)
                {
                    stop.ThrowIfCancellationRequested();
                    // Some videos don't begin at zero.
                    if (last is null && next > start) start = next;
                    // Each picture stays until the next one begins, so any video becomes an even row.
                    while (last != null && count < most && Tick(count + .5) <= next) Add(last);
                    if (count >= most) break;
                    // Fast videos have more pictures than the clip. Those in between are only passed by.
                    if (Tick(count - .5) > next) continue;
                    v.Draw(small); last = jpeg.Make(small, 84); Add(last);
                    progress?.Invoke(count / (double)most);
                }
                // The last picture has a length of its own.
                for (var n = 0; last != null && v.Seconds > 0 && count < most && n < Fps; n++) Add(last);
                if (count == 0) throw new InvalidOperationException("That part of the video is empty.");
                file.Position = 24; o.Write(count);
                double Tick(double n) => start + n / Fps;
                void Add(byte[] data) { o.Write(data.Length); o.Write(data); count++; }
            }
            File.Move(temporary, to, true);
        }
        finally { File.Delete(temporary); }
    }
}
/// <summary>Reads pictures out of a video with the video support that is part of Windows (Media Foundation).</summary>
public sealed unsafe class VideoFile : IDisposable
{
    const uint First = 0xFFFFFFFC, All = 0xFFFFFFFE, Whole = 0xFFFFFFFF;
    static readonly Guid major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), video = new("73646976-0000-0010-8000-00AA00389B71"), rgb32 = new("00000016-0000-0010-8000-00AA00389B71"),
        frameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), stride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), aperture = new("d7388766-18fe-48c6-a177-ee894867c8c4"), aspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"),
        rotation = new("c380465d-2271-428c-9b83-ecea3b4a85c1"), duration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a"), processing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFShutdown();
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateAttributes(out nint a, uint size);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMediaType(out nint t);
    [DllImport("mfreadwrite.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);
    static nint At(nint o, int slot) => (*(nint**)o)[slot];
    static void Check(int code) { if (code < 0) throw new InvalidOperationException("Windows can't read that video. Try an MP4 file."); }
    static uint Number(nint o, Guid key, uint other = 0) { uint v; return ((delegate* unmanaged<nint, Guid*, uint*, int>)At(o, 7))(o, &key, &v) < 0 ? other : v; }
    static (int, int) Pair(nint o, Guid key, (int, int) other = default) { ulong v; return ((delegate* unmanaged<nint, Guid*, ulong*, int>)At(o, 8))(o, &key, &v) < 0 ? other : ((int)(v >> 32), (int)(uint)v); }
    static void Set(nint o, Guid key, uint v) => Check(((delegate* unmanaged<nint, Guid*, uint, int>)At(o, 21))(o, &key, v));
    static void Set(nint o, Guid key, Guid v) => Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)At(o, 24))(o, &key, &v));
    static void Drop(ref nint o) { if (o != 0) Marshal.Release(o); o = 0; }

    nint reader, sample;
    readonly bool started;
    int codedWidth, codedHeight, left, top, cutWidth, cutHeight, row, turn;
    double wider = 1;
    double at;
    /// <summary>The size as it is meant to be seen.</summary>
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>The length in seconds, or 0 when the file doesn't say.</summary>
    public double Seconds { get; }
    public VideoFile(string path)
    {
        try
        {
            // Some editions of Windows come without it.
            try { Check(MFStartup(0x00020070, 1)); started = true; }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { throw new InvalidOperationException("This Windows has no video support. Install the Media Feature Pack from Windows' optional features."); }
            Check(MFCreateAttributes(out var a, 1));
            try { Set(a, processing, 1); Check(MFCreateSourceReaderFromURL(Path.GetFullPath(path), a, out reader)); } finally { Marshal.Release(a); }
            var select = (delegate* unmanaged<nint, uint, int, int>)At(reader, 4);
            Check(select(reader, All, 0)); Check(select(reader, First, 1));
            nint native; Check(((delegate* unmanaged<nint, uint, uint, nint*, int>)At(reader, 5))(reader, First, 0, &native));
            // Phones store a turned picture and a note about it.
            turn = (int)Number(native, rotation); Marshal.Release(native);
            Check(MFCreateMediaType(out var t));
            try { Set(t, major, video); Set(t, subtype, rgb32); Check(((delegate* unmanaged<nint, uint, uint*, nint, int>)At(reader, 7))(reader, First, null, t)); } finally { Marshal.Release(t); }
            Measure();
            // Some decoders only know the real size once they have read a picture.
            Next(); Seek(0);
            var p = stackalloc long[3]; var key = duration;
            if (((delegate* unmanaged<nint, uint, Guid*, long*, int>)At(reader, 12))(reader, Whole, &key, p) >= 0) Seconds = p[1] / 1e7;
        }
        catch { Dispose(); throw; }
    }
    void Measure()
    {
        nint t; Check(((delegate* unmanaged<nint, uint, nint*, int>)At(reader, 6))(reader, First, &t));
        try
        {
            (codedWidth, codedHeight) = Pair(t, frameSize);
            if (codedWidth is < 1 or > 8192 || codedHeight is < 1 or > 8192) throw new InvalidOperationException("That video is too large. Use one of up to 8K.");
            row = (int)Number(t, stride, (uint)(codedWidth * 4)); (left, top, cutWidth, cutHeight) = (0, 0, codedWidth, codedHeight);
            // The stored picture can be a little larger than what should be seen.
            var area = stackalloc int[4]; var key = aperture; uint n;
            if (((delegate* unmanaged<nint, Guid*, int*, uint, uint*, int>)At(t, 15))(t, &key, area, 16, &n) >= 0 && n == 16 && area[2] > 0 && area[3] > 0)
            {
                int x = area[0] >> 16, y = area[1] >> 16;
                if (x >= 0 && y >= 0 && x + area[2] <= codedWidth && y + area[3] <= codedHeight) (left, top, cutWidth, cutHeight) = (x, y, area[2], area[3]);
            }
            var (a, b) = Pair(t, aspect, (1, 1)); wider = a > 0 && b > 0 ? Math.Clamp(a / (double)b, .25, 4) : 1;
            int w = Math.Max(1, (int)Math.Round(cutWidth * wider)), h = cutHeight;
            (Width, Height) = turn is 90 or 270 ? (h, w) : (w, h);
        }
        finally { Marshal.Release(t); }
    }
    /// <summary>Goes to a moment, or a little before it: videos can only start at some of their pictures.</summary>
    public void Seek(double seconds)
    {
        var v = stackalloc long[3]; v[0] = 20; v[1] = (long)(Math.Max(0, seconds) * 1e7); var none = Guid.Empty; // 20 is a 64-bit number.
        Check(((delegate* unmanaged<nint, Guid*, long*, int>)At(reader, 8))(reader, &none, v));
    }
    /// <summary>Reads the next picture and returns its moment in seconds, or null at the end.</summary>
    public double? Next()
    {
        while (true)
        {
            Drop(ref sample);
            uint stream, flags; long time; nint s;
            Check(((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)At(reader, 9))(reader, First, 0, &stream, &flags, &time, &s));
            sample = s;
            if ((flags & 0x20) != 0) Measure(); // The size changed halfway.
            if ((flags & 1) != 0) throw new InvalidOperationException("Windows can't read that video. Try an MP4 file.");
            if (sample != 0) return at = time / 1e7;
            if ((flags & 2) != 0) return null;
        }
    }
    /// <summary>Draws the picture that was read last, filling the whole bitmap.</summary>
    public void Draw(Bitmap to)
    {
        if (sample == 0) return;
        nint buffer; Check(((delegate* unmanaged<nint, nint*, int>)At(sample, 41))(sample, &buffer));
        try
        {
            byte* data; uint most, used; Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)At(buffer, 3))(buffer, &data, &most, &used));
            try
            {
                if (used < (long)Math.Abs(row) * codedHeight) throw new InvalidOperationException("Windows can't read that video. Try an MP4 file.");
                // Upside down pictures start with their last row.
                var first = row < 0 ? data + (long)-row * (codedHeight - 1) : data;
                first += (long)top * row + left * 4;
                bool side = turn is 90 or 270; int w = side ? to.Height : to.Width, h = side ? to.Width : to.Height;
                // First whole steps by averaging, which keeps fine detail calm, then the rest.
                var f = Math.Max(1, Math.Min(cutWidth / w, cutHeight / h)); int sw = cutWidth / f, sh = cutHeight / f;
                var points = new int[sw * sh];
                System.Threading.Tasks.Parallel.For(0, sh, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = 3 }, y =>
                {
                    for (var x = 0; x < sw; x++)
                    {
                        int r = 0, g = 0, b = 0;
                        for (var j = 0; j < f; j++) { var p = first + (long)(y * f + j) * row + x * f * 4; for (var i = 0; i < f; i++, p += 4) { b += p[0]; g += p[1]; r += p[2]; } }
                        var n = f * f; points[y * sw + x] = 255 << 24 | r / n << 16 | g / n << 8 | b / n;
                    }
                });
                fixed (int* at = points)
                {
                    using var source = new Bitmap(sw, sh, sw * 4, PixelFormat.Format32bppRgb, (nint)at);
                    if (turn != 0) source.RotateFlip(turn switch { 90 => RotateFlipType.Rotate90FlipNone, 180 => RotateFlipType.Rotate180FlipNone, 270 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone });
                    using var g = Graphics.FromImage(to); using var edge = new ImageAttributes(); edge.SetWrapMode(WrapMode.TileFlipXY);
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.PixelOffsetMode = PixelOffsetMode.Half; g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(source, new Rectangle(0, 0, to.Width, to.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, edge);
                }
            }
            finally { ((delegate* unmanaged<nint, int>)At(buffer, 4))(buffer); }
        }
        finally { Marshal.Release(buffer); }
    }
    public void Dispose() { Drop(ref sample); Drop(ref reader); if (started) MFShutdown(); }
}
