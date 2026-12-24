using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using MkRgb.Core;

namespace MkRgb.App;

// Words, numbers and shapes often stay the same for a second or longer while a video plays behind them.
// Neighbors like that are drawn together once, and that finished layer is laid over every picture until one of them changes.
public sealed partial class ScreenPainter
{
    sealed class Layer { public string Code = ""; public int X, Y, Width, Height; public int[]? Pixels; }
    readonly Dictionary<int, Layer> layers = [];
    Bitmap? pad;
    Graphics? padInk;

    /// <summary>What the thing looks like right now, or nothing if it moves.</summary>
    static string? Still(ScreenItem i, IReadOnlyList<string> lights, ScreenFacts f)
    {
        if (i.Hidden || i.Opacity <= 0) return "";
        if (i.Motion != "") return null;
        string what;
        switch (i.Kind)
        {
            case "text" or "shape": what = ""; break;
            case "time": what = Moment(i, f); break;
            case "reading": var r = f.Read(i.Source); var (number, unit) = r.Write(f.Fahrenheit, i.Decimals); what = $"{number}{unit}{(i.ByValue ? r.Value : 0)}"; break;
            default: return null;
        }
        return i.Match ? what + string.Join(' ', lights) : what;
    }
    /// <param name="draw">Draws the things of this layer onto <see cref="g"/>.</param>
    void Lay(int first, string code, Action draw)
    {
        if (!layers.TryGetValue(first, out var l)) layers[first] = l = new();
        // Something that is being changed all the time is not worth a layer. It gets one when it stays.
        if (l.Code != code) { l.Code = code; l.Pixels = null; draw(); return; }
        if (l.Pixels is null) Keep(l, draw);
        Cover(l);
    }
    unsafe void Keep(Layer l, Action draw)
    {
        if (pad is null) { pad = new(width, height, PixelFormat.Format32bppPArgb); padInk = Soft(pad); }
        var under = g; padInk!.Clear(Color.Transparent); padInk.Transform = under.Transform; g = padInk;
        try { draw(); } finally { g = under; }
        padInk.Flush(FlushIntention.Sync); var d = pad.LockBits(new(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
        try
        {
            int left = width, top = height, right = -1, bottom = -1;
            for (var y = 0; y < height; y++)
            {
                var row = new ReadOnlySpan<int>((byte*)d.Scan0 + y * d.Stride, width); var from = row.IndexOfAnyExcept(0); if (from < 0) continue;
                left = Math.Min(left, from); right = Math.Max(right, row.LastIndexOfAnyExcept(0)); top = Math.Min(top, y); bottom = y;
            }
            (l.X, l.Y, l.Width, l.Height) = right < 0 ? (0, 0, 0, 0) : (left, top, right - left + 1, bottom - top + 1); l.Pixels = new int[l.Width * l.Height];
            for (var y = 0; y < l.Height; y++) new ReadOnlySpan<int>((byte*)d.Scan0 + (l.Y + y) * d.Stride + l.X * 4, l.Width).CopyTo(l.Pixels.AsSpan(y * l.Width));
        }
        finally { pad.UnlockBits(d); }
    }
    unsafe void Cover(Layer l)
    {
        if (l.Width == 0) return;
        g.Flush(FlushIntention.Sync); var d = canvas.LockBits(new(l.X, l.Y, l.Width, l.Height), ImageLockMode.ReadWrite, PixelFormat.Format24bppRgb);
        try
        {
            fixed (int* pixels = l.Pixels)
                for (var y = 0; y < l.Height; y++)
                {
                    var from = (uint*)pixels + y * l.Width; var to = (byte*)d.Scan0 + y * d.Stride;
                    for (var end = from + l.Width; from < end; from++, to += 3)
                    {
                        var p = *from; if (p == 0) continue;
                        var rest = 255 - (p >> 24); to[0] = Over(p & 255, to[0], rest); to[1] = Over(p >> 8 & 255, to[1], rest); to[2] = Over(p >> 16 & 255, to[2], rest);
                    }
                }
        }
        finally { canvas.UnlockBits(d); }
        // The colors already carry their own strength.
        static byte Over(uint color, uint under, uint rest) { var v = under * rest + 128; return (byte)Math.Min(255, color + (v + (v >> 8) >> 8)); }
    }
    void DropLayers() { layers.Clear(); padInk?.Dispose(); pad?.Dispose(); padInk = null; pad = null; }
}
