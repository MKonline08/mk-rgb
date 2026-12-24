using System.Buffers;
using MkRgb.Core;

namespace MkRgb.Hardware;

/// <summary>How a screen wants its pictures.</summary>
public enum ScreenFormat { Jpeg, Bgr888, Rgb565, Rgb565Swapped, Q565 }

/// <summary>An open connection to one cooler's screen. It only ever sends pictures, never anything about the pump or fans.</summary>
public interface IScreenLink : IDisposable
{
    ScreenFormat Format { get; }
    /// <summary>What the screen really measures, which some coolers only tell once they are asked.</summary>
    (int Width, int Height) Size { get; }
    /// <summary>The most pictures a second the cooler can take.</summary>
    int MaxFps { get; }
    /// <summary>A still picture is sent again after this many seconds, or the cooler goes back to its own.</summary>
    double Repeat { get; }
    /// <summary>The longest JPEG it can take.</summary>
    int MaxBytes => int.MaxValue;
    /// <summary>How far a picture has to be turned clockwise, for a cooler that is mounted turned by this much.</summary>
    int Angle(int turn) => turn;
    void Show(byte[] picture);
    /// <summary>Gives the screen back to the cooler.</summary>
    void Leave();
}
/// <summary>The cooler answered, but it can't be used, and the message says why.</summary>
public sealed class ScreenRefused(string message) : IOException(message);

/// <summary>For trying things out without such a cooler. It behaves like a connection, but there is nothing at the other end.</summary>
public sealed class PretendScreen(CoolerScreen screen) : IScreenLink
{
    public ScreenFormat Format => ScreenFormat.Jpeg;
    public (int Width, int Height) Size { get; init; } = (screen.Width, screen.Height);
    public int MaxFps => 30;
    public double Repeat => 1;
    public int Shown { get; private set; }
    public byte[] Last { get; private set; } = [];
    public bool Left { get; private set; }
    public void Show(byte[] picture) { Shown++; Last = picture; }
    public void Leave() => Left = true;
    public void Dispose() { }
}
public static class ScreenPixels
{
    /// <summary>Turns rows of blue, green and red bytes into what a screen wants.</summary>
    public static byte[] Pack(ReadOnlySpan<byte> bgr, int width, ScreenFormat format)
    {
        var n = bgr.Length / 3;
        if (format == ScreenFormat.Bgr888) return bgr.ToArray();
        if (format == ScreenFormat.Q565) return Q565(bgr, width);
        var to = new byte[n * 2];
        for (var i = 0; i < n; i++)
        {
            var v = Short(bgr, i);
            var (low, high) = format == ScreenFormat.Rgb565 ? (0, 1) : (1, 0);
            to[i * 2 + low] = (byte)v; to[i * 2 + high] = (byte)(v >> 8);
        }
        return to;
    }
    static ushort Short(ReadOnlySpan<byte> bgr, int i) => (ushort)((bgr[i * 3 + 2] >> 3) << 11 | (bgr[i * 3 + 1] >> 2) << 5 | bgr[i * 3] >> 3);

    /// <summary>
    /// Q565, a small and fast way to pack 16-bit pictures (github.com/seritools/q565). Each pixel becomes a repeat of the one before,
    /// a color seen a moment ago, a small step from the last one, or the color itself.
    /// </summary>
    static byte[] Q565(ReadOnlySpan<byte> bgr, int width)
    {
        int n = bgr.Length / 3, height = n / width, at = 0, run = 0;
        var to = ArrayPool<byte>.Shared.Rent(8 + n * 3 + 1);
        foreach (var b in "q565"u8) to[at++] = b;
        to[at++] = (byte)width; to[at++] = (byte)(width >> 8); to[at++] = (byte)height; to[at++] = (byte)(height >> 8);
        Span<ushort> seen = stackalloc ushort[64];
        seen.Clear();
        ushort last = 0;
        for (var i = 0; i < n; i++)
        {
            var v = Short(bgr, i);
            if (v == last)
            {
                if (++run == 62) { to[at++] = 0xC0 | 61; run = 0; }
                continue;
            }
            if (run > 0) { to[at++] = (byte)(0xC0 | run - 1); run = 0; }
            int red = Step(v >> 11, last >> 11, 5), green = Step(v >> 5 & 63, last >> 5 & 63, 6), blue = Step(v & 31, last & 31, 5);
            var place = (byte)v + (byte)(v >> 8) & 63;
            last = v;
            if (seen[place] == v) { to[at++] = (byte)place; continue; }
            // The cooler does not remember these small steps, so neither may this.
            if (red is >= -2 and <= 1 && green is >= -2 and <= 1 && blue is >= -2 and <= 1) { to[at++] = (byte)(0x40 | red + 2 << 4 | green + 2 << 2 | blue + 2); continue; }
            if (red - green is >= -8 and <= 7 && blue - green is >= -8 and <= 7 && green is >= -16 and <= 15) { to[at++] = (byte)(0x80 | green + 16); to[at++] = (byte)(red - green + 8 << 4 | blue - green + 8); }
            else { to[at++] = 0xFE; to[at++] = (byte)v; to[at++] = (byte)(v >> 8); }
            seen[place] = v;
        }
        if (run > 0) to[at++] = (byte)(0xC0 | run - 1);
        to[at++] = 0xFF;
        var packed = to[..at];
        ArrayPool<byte>.Shared.Return(to);
        return packed;
    }
    /// <summary>The way from one value to another, the short way round.</summary>
    static int Step(int to, int from, int bits) { var d = to - from & (1 << bits) - 1; return d >= 1 << bits - 1 ? d - (1 << bits) : d; }
}
public static class ScreenLinks
{
    /// <summary>Opens the screen of a cooler, or returns null when it isn't there or another program holds it.</summary>
    public static IScreenLink? Open(Cooler cooler) => cooler.Screen?.Driver switch
    {
        "corsair" => Hid(cooler, 1024, r => new CorsairScreen(r, 0)),
        "corsair-link" => Hid(cooler, 1024, r => new CorsairScreen(r, 1)),
        "ryujin3" => Both(cooler, 65, 1, (r, p) => new RyujinScreen(r, p, false)),
        "ryujin2" => Both(cooler, 65, 1, (r, p) => new RyujinScreen(r, p, true)),
        "kraken-elite-2024" => Both(cooler, 64, 2, (r, p) => new KrakenScreen(r, p, KrakenModel.Elite2024)),
        "kraken-elite-2023" => Both(cooler, 64, 2, (r, p) => new KrakenScreen(r, p, KrakenModel.Elite2023)),
        "kraken-plus" => Both(cooler, 64, 2, (r, p) => new KrakenScreen(r, p, KrakenModel.Plus)),
        "kraken-2023" => Both(cooler, 64, 2, (r, p) => new KrakenScreen(r, p, KrakenModel.Kraken2023)),
        "thermalright-hid" => Hid(cooler, 512, r => new ThermalrightReports(r)),
        "thermalright-usb" => Pictures(cooler, 1, 0x81, p => new ThermalrightPipe(p)),
        _ => null
    };
    static IScreenLink? Hid(Cooler c, int length, Func<IReports, IScreenLink> make) => HidReports.Open(c.Id, length) is { } r ? Start(() => make(r), r) : null;
    static IScreenLink? Pictures(Cooler c, byte to, byte from, Func<IPipe, IScreenLink> make) => WinUsbPipe.Open(c.Id, to, from) is { } p ? Start(() => make(p), p) : null;
    static IScreenLink? Both(Cooler c, int length, byte to, Func<IReports, IPipe, IScreenLink> make)
    {
        if (HidReports.Open(c.Id, length) is not { } r) return null;
        if (WinUsbPipe.Open(c.Id, to, 0) is not { } p) { r.Dispose(); return null; }
        return Start(() => make(r, p), r, p);
    }
    static IScreenLink Start(Func<IScreenLink> make, params IDisposable[] parts)
    {
        try { return make(); }
        catch { foreach (var p in parts) p.Dispose(); throw; }
    }
}
