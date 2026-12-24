using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Numerics;
using System.Runtime.InteropServices;
using MkRgb.Core;

namespace MkRgb.App;

/// <summary>The readings a cooler screen can show. Not a number means there is none.</summary>
public readonly record struct ScreenFacts(double Cpu, double Gpu, double CpuLoad, double GpuLoad, DateTime Now, bool Fahrenheit, float[] Sound, float Bass, bool TwelveHours = false)
{
    /// <summary>Any other sensor, by its number.</summary>
    public Func<string, Reading>? Sensor { get; init; }
    /// <summary>The last readings of a sensor, one per second with the newest last.</summary>
    public Func<string, int, float[]>? Trail { get; init; }
    public Reading Read(string id) => id switch { "cpu" => new(Cpu), "gpu" => new(Gpu), "cpu-load" => new(CpuLoad, SensorKind.Load), "gpu-load" => new(GpuLoad, SensorKind.Load), _ => Sensor?.Invoke(id) ?? Reading.None };
}

/// <summary>
/// Draws the picture for one cooler screen, the way it is seen. Nothing here touches the cooler.
/// Everything is laid out on 480 units for the shorter side, so one drawing fits every screen.
/// </summary>
public sealed partial class ScreenPainter : IDisposable
{
    const float Tau = MathF.PI * 2;
    readonly int width, height;
    readonly float unit, wide, high;
    readonly Bitmap canvas;
    Graphics g;
    static readonly FontFamily face = Face();
    readonly Dictionary<(float, FontStyle), Font> fonts = [];
    readonly Star[] stars = new Star[220];
    readonly Column[] columns;
    readonly Random random = new(7);
    // Windows refuses to use one of these from two threads at once, and the editor draws next to the cooler. So every painter has its own.
    readonly ImageAttributes mirrored = Mirrored();
    readonly StringFormat middle = Placed(StringAlignment.Center, StringFormat.GenericTypographic.FormatFlags), plain = new(StringFormat.GenericTypographic), measured;
    readonly Dictionary<string, StringFormat> sides;
    static StringFormat Placed(StringAlignment side, StringFormatFlags flags) => new(StringFormat.GenericTypographic) { Alignment = side, LineAlignment = StringAlignment.Center, FormatFlags = flags };
    // Without this, the edges of a stretched picture fade into black.
    static ImageAttributes Mirrored() { var a = new ImageAttributes(); a.SetWrapMode(WrapMode.TileFlipXY); return a; }
    Palette palette = Palette.Rainbow;
    string paletteOf = "?", lookOf = "";
    double last = double.NaN, shownCpu = double.NaN, shownLoad = double.NaN;
    Bitmap[]? glyphs;
    ScreenMedia? picture;
    string pictureOf = "";
    ScreenLook? look;
    ScreenDesign? ready;
    string readyOf = "";
    /// <summary>For small pictures in a list. Those use the small videos, so nothing has to be made ready for them.</summary>
    public bool Sketch { get; init; }

    struct Star { public float X, Y, Z, Tint; }
    struct Column { public float Head, Speed; public int Length, Seed; }

    public (int Width, int Height) Size => (width, height);
    public ScreenPainter(int width, int height)
    {
        this.width = width; this.height = height;
        unit = Math.Min(width, height) / 480f; wide = width / unit / 2; high = height / unit / 2;
        canvas = new(width, height, PixelFormat.Format24bppRgb);
        g = Soft(canvas);
        var free = StringFormat.GenericTypographic.FormatFlags | StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap | StringFormatFlags.NoClip; measured = new(StringFormat.GenericTypographic) { FormatFlags = free };
        sides = new() { ["left"] = Placed(StringAlignment.Near, free), ["center"] = Placed(StringAlignment.Center, free), ["right"] = Placed(StringAlignment.Far, free) };
        for (var i = 0; i < stars.Length; i++) stars[i] = new() { X = random.NextSingle() * 2 - 1, Y = random.NextSingle() * 2 - 1, Z = random.NextSingle(), Tint = random.NextSingle() };
        columns = new Column[(int)MathF.Ceiling(wide * 2 / 26)];
        for (var i = 0; i < columns.Length; i++) columns[i] = new() { Head = random.NextSingle() * 40 - 10, Speed = 5 + random.NextSingle() * 8, Length = 12 + random.Next(14), Seed = random.Next(999) };
    }

    /// <param name="path">The file of an own picture, or the folder with the pictures of an own design.</param>
    /// <param name="hold">The thing in a design that is being dragged, which shouldn't move by itself.</param>
    /// <returns>A picture that stays valid until the next call.</returns>
    static Graphics Soft(Bitmap on) { var g = Graphics.FromImage(on); g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.Half; return g; }
    public Bitmap Draw(ScreenSetup s, IReadOnlyList<string> colors, ScreenFacts facts, double time, string? path = null, ScreenDesign? design = null, string? hold = null)
    {
        var dt = double.IsNaN(last) || time < last ? 0 : (float)Math.Min(time - last, .25); last = time;
        var code = string.Join(' ', colors);
        if (code != paletteOf) { palette = colors.Count == 0 ? Palette.Rainbow : new(colors); paletteOf = code; DropGlyphs(); }
        if (s.Look != lookOf) { lookOf = s.Look; look = ScreenLooks.Find(s.Look); ready = null; DropPicture(); DropOwn(); DropFilms(); }
        // Numbers glide, so a gauge never jumps.
        void Glide(ref double shown, double to) => shown = !double.IsFinite(to) ? double.NaN : !double.IsFinite(shown) || dt == 0 ? to : shown + (to - shown) * (1 - Math.Exp(-dt * 4));
        Glide(ref shownCpu, facts.Cpu); Glide(ref shownLoad, facts.CpuLoad);
        g.ResetTransform(); g.Clear(Color.Black);
        g.TranslateTransform(width / 2f, height / 2f); g.ScaleTransform(unit, unit);
        var t = (float)(time * (.25 + s.Speed * 1.5));
        var step = dt * (float)(.25 + s.Speed * 1.5);
        switch (s.Look)
        {
            case "reactor": Reactor(t); break;
            case "warp": Warp(step); break;
            case "code": Code(step); break;
            case "music": Music(t, facts); break;
            case "gauge": Gauge(facts); break;
            case "picture": Picture(path, time * (.25 + s.Speed * 1.5)); break;
            case "own": if (design is null) Text("Nothing here yet", 0, 0, 40, new(.7f)); else Own(design, path, colors, facts, time, dt, hold); break;
            case var _ when look is { Ready: true }:
                // Made once for these colors, and drawn like a screen of your own.
                if (ready is null || readyOf != code) { ready = ReadyScreens.Make(look, wide, high, colors); readyOf = code; }
                Own(ready, null, colors, facts, time, dt, null); break;
            case var _ when look is { Video.Length: > 0 }: Film(look.Video, time * (.25 + s.Speed * 1.5)); break;
        }
        if (s.Brightness < .995) { g.ResetTransform(); using var dim = new SolidBrush(Color.FromArgb((int)((1 - Math.Clamp(s.Brightness, 0, 1)) * 255), 0, 0, 0)); g.FillRectangle(dim, 0, 0, width, height); }
        g.Flush(FlushIntention.Sync);
        return canvas;
    }

    // ---- Helpers ----
    static float Smooth(float a, float b, float x) { x = Math.Clamp((x - a) / (b - a), 0, 1); return x * x * (3 - 2 * x); }
    static int Pack(Vector3 c) { c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255; return (int)c.X << 16 | (int)c.Y << 8 | (int)c.Z; }
    static float Frac(float x) => x - MathF.Floor(x);

    // ---- Drawn pictures ----
    static Color Of(Vector3 c, float alpha = 1) { c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255; return Color.FromArgb((int)(Math.Clamp(alpha, 0, 1) * 255), (int)c.X, (int)c.Y, (int)c.Z); }
    static Vector3 Pale(Vector3 c, float k) => Vector3.Lerp(c, Vector3.One, k);
    void Dot(Vector3 c, float alpha, float x, float y, float r) { if (r <= .2f || alpha <= .01f) return; using var b = new SolidBrush(Of(c, alpha)); g.FillEllipse(b, x - r, y - r, r * 2, r * 2); }
    void Ring(Vector3 c, float alpha, float r, float thick, float from = 0, float sweep = 360, bool caps = false)
    {
        if (alpha <= .01f || r <= 0 || MathF.Abs(sweep) < .05f) return; using var p = new Pen(Of(c, alpha), thick); if (caps) p.StartCap = p.EndCap = LineCap.Round;
        if (sweep >= 360) g.DrawEllipse(p, -r, -r, r * 2, r * 2); else g.DrawArc(p, -r, -r, r * 2, r * 2, from, sweep);
    }
    /// <summary>A ring with light around it, like a tube.</summary>
    void Glow(Vector3 c, float r, float thick, float from = 0, float sweep = 360, float power = 1)
    {
        Ring(c, .07f * power, r, thick * 5, from, sweep, true); Ring(c, .13f * power, r, thick * 3, from, sweep, true); Ring(c, .25f * power, r, thick * 1.8f, from, sweep, true); Ring(Pale(c, .18f * power), power, r, thick, from, sweep, true);
    }
    void Halo(Vector3 c, float alpha, float x, float y, float r)
    {
        using var path = new GraphicsPath(); path.AddEllipse(x - r, y - r, r * 2, r * 2);
        using var b = new PathGradientBrush(path) { CenterColor = Of(c, alpha), SurroundColors = [Of(c, 0)] }; g.FillPath(b, path);
    }
    Font Letter(float size, FontStyle style = FontStyle.Regular) => fonts.TryGetValue((size, style), out var f) ? f : fonts[(size, style)] = new(face, size, style, GraphicsUnit.Pixel);
    static FontFamily Face() { try { return new("Bahnschrift"); } catch (ArgumentException) { return new("Segoe UI"); } }
    void Text(string text, float x, float y, float size, Vector3 c, float alpha = 1, FontStyle style = FontStyle.Regular) { using var b = new SolidBrush(Of(c, alpha)); g.DrawString(text, Letter(size, style), b, x, y + size * .06f, middle); }
    void Reactor(float t)
    {
        Vector3 a = palette.Open(0), b = palette.Open(1); var beat = .5f + .5f * MathF.Sin(t * 2.2f);
        Halo(a, .42f, 0, 0, 250);
        for (var i = 0; i < 3; i++) Glow(b, 206, 7, t * 34 + i * 120, 74, .85f);
        Ring(a, .28f, 222, 1.5f); Ring(a, .2f, 187, 1.5f);
        for (var i = 0; i < 60; i++) { var on = Frac(i / 60f - t * .22f); Ring(b, .12f + .75f * MathF.Pow(on, 6), 172, 13, i * 6 - 1.5f, 3); }
        for (var i = 0; i < 10; i++) { Ring(a, .24f, 133, 40, i * 36 - t * 16 + 3, 30); Ring(Pale(a, .25f), .3f + .6f * MathF.Pow(.5f + .5f * MathF.Sin(t * 2.4f - i * Tau / 10), 3), 133, 26, i * 36 - t * 16 + 6, 24); }
        for (var i = 0; i < 2; i++) Glow(b, 97, 4, -t * 60 + i * 180, 128, .9f);
        Halo(a, .9f, 0, 0, 92 + beat * 10); Halo(Vector3.One, .95f, 0, 0, 56 + beat * 8); Ring(Vector3.One, .5f, 60, 2);
    }
    void Warp(float step)
    {
        Halo(palette.Open(0), .3f, 0, 0, 260); var reach = MathF.Max(wide, high) * 1.1f;
        for (var i = 0; i < stars.Length; i++)
        {
            ref var s = ref stars[i]; var before = s.Z; s.Z -= step * .42f;
            if (s.Z <= .035f) { s = new() { X = random.NextSingle() * 2 - 1, Y = random.NextSingle() * 2 - 1, Z = 1, Tint = random.NextSingle() }; continue; }
            float x = s.X / s.Z * 130, y = s.Y / s.Z * 130; if (MathF.Abs(x) > reach && MathF.Abs(y) > reach) { s.Z = 0; continue; }
            var tail = MathF.Min(1.15f, s.Z + .012f + (before - s.Z) * 1.8f + (1 - s.Z) * .03f); var near = 1 - s.Z;
            using var p = new Pen(Of(Pale(palette.Open(s.Tint), .35f), .15f + near * near * 1.1f), .8f + near * 4.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(p, s.X / tail * 130, s.Y / tail * 130, x, y);
        }
    }
    const string Letters = "01アイウエカキクケサシスセタチツテナニヌネハヒフヘホ23456789";
    void DropGlyphs() { if (glyphs != null) foreach (var b in glyphs) b.Dispose(); glyphs = null; }
    void Code(float step)
    {
        const int levels = 7; var cell = (int)MathF.Ceiling(26 * unit);
        if (glyphs is null)
        {
            // Every sign is drawn once for each brightness, then only copied.
            glyphs = new Bitmap[Letters.Length * levels]; using var font = new Font("Yu Gothic UI", 25 * unit, FontStyle.Bold, GraphicsUnit.Pixel);
            for (var l = 0; l < levels; l++)
                for (var i = 0; i < Letters.Length; i++)
                {
                    var b = glyphs[l * Letters.Length + i] = new(cell, cell, PixelFormat.Format32bppPArgb); using var q = Graphics.FromImage(b); q.TextRenderingHint = TextRenderingHint.AntiAlias;
                    var c = l == levels - 1 ? Pale(palette.Open(0), .82f) : palette.Open(1 - l / (float)(levels - 2)) * (.12f + .88f * l / (levels - 2)); using var brush = new SolidBrush(Of(c)); q.DrawString(Letters[i].ToString(), font, brush, cell / 2f, cell / 2f, middle);
                }
        }
        var was = g.Save(); g.ResetTransform(); g.InterpolationMode = InterpolationMode.NearestNeighbor; var rows = height / cell + 1;
        for (var i = 0; i < columns.Length; i++)
        {
            ref var c = ref columns[i]; c.Head += step * c.Speed * 1.6f; if (c.Head - c.Length > rows) c = new() { Head = -random.NextSingle() * 4, Speed = 5 + random.NextSingle() * 8, Length = 12 + random.Next(14), Seed = random.Next(999) };
            for (var j = 0; j < c.Length; j++)
            {
                var row = (int)c.Head - j; if (row < 0 || row >= rows) continue;
                // Some signs keep changing on their way down.
                var sign = (row * 31 + c.Seed + (row % 5 == 0 ? (int)(c.Head * 1.3f) : 0)) % Letters.Length; var level = j == 0 ? levels - 1 : Math.Clamp((int)((1 - j / (float)c.Length) * (levels - 1)), 0, levels - 2);
                g.DrawImageUnscaled(glyphs[level * Letters.Length + sign], i * cell, row * cell);
            }
        }
        g.Restore(was);
    }
    void Music(float t, ScreenFacts f)
    {
        var n = f.Sound.Length; var push = 1 + f.Bass * .16f; Halo(palette.Open(0), .2f + f.Bass * .45f, 0, 0, 215);
        for (var i = 0; i < n * 2; i++)
        {
            var band = i < n ? i : n * 2 - 1 - i; var v = f.Sound[band]; var a = (i + .5f) / (n * 2) * Tau + MathF.PI / 2 + t * .05f; float c = MathF.Cos(a), s = MathF.Sin(a), r0 = 104 * push, r1 = r0 + 7 + v * 104;
            using var p = new Pen(Of(Pale(palette.Open(band / (float)(n - 1)), v * .3f), .5f + v * .5f), 8) { StartCap = LineCap.Round, EndCap = LineCap.Round }; g.DrawLine(p, c * r0, s * r0, c * r1, s * r1);
        }
        Glow(palette.Open(.15f), 88 * push, 4, 0, 360, .85f); Halo(palette.Open(0), .35f + f.Bass * .6f, 0, 0, 78 * push);
        // A note in the middle, moving with the bass.
        var k = push * push; using var b = new SolidBrush(Of(Vector3.One, .92f)); using var pen = new Pen(Of(Vector3.One, .92f), 7 * k);
        g.FillEllipse(b, -32 * k, 11 * k, 27 * k, 21 * k); g.FillEllipse(b, 12 * k, 4 * k, 27 * k, 21 * k); g.DrawLine(pen, -8.5f * k, 21 * k, -8.5f * k, -29 * k); g.DrawLine(pen, 35.5f * k, 14 * k, 35.5f * k, -36 * k); using var bar = new Pen(Of(Vector3.One, .92f), 13 * k); g.DrawLine(bar, -12 * k, -26 * k, 39 * k, -33 * k);
    }
    // ---- Readings ----
    static string Degrees(double v, bool fahrenheit) => double.IsFinite(v) ? $"{(fahrenheit ? v * 1.8 + 32 : v):0}" : "–";
    void Number(double v, ScreenFacts f, float x, float y, float size)
    {
        var text = Degrees(v, f.Fahrenheit); Text(text, x, y, size, Vector3.One); if (!double.IsFinite(v)) return;
        var w = g.MeasureString(text, Letter(size), PointF.Empty, plain).Width; Text("°", x + w / 2 + size * .16f, y - size * .06f, size * .72f, Vector3.One, .85f);
    }
    /// <summary>From 20 to 95 degrees, which is where a PC lives.</summary>
    static float Heat(double c) => double.IsFinite(c) ? Math.Clamp((float)(c - 20) / 75, 0, 1) : 0;
    void Arc(float value, float r, float thick, float from, float sweep)
    {
        Ring(new(.16f, .16f, .19f), 1, r, thick, from, sweep, true); var steps = (int)(MathF.Abs(sweep) / 4);
        var lit = value * steps; if (value <= 0) return;
        Glow(palette.Open(value), r, thick * .55f, from, sweep * value, .3f);
        for (var i = 0; i < lit; i++) { var part = MathF.Min(1, lit - i); Ring(palette.Open(i / (float)steps), 1, r, thick, from + i * sweep / steps, sweep / steps * part + MathF.Sign(sweep) * .5f, i == 0 || i >= lit - 1); }
        var end = (from + sweep * value) / 360 * Tau; Dot(Vector3.One, 1, MathF.Cos(end) * r, MathF.Sin(end) * r, thick * .3f);
    }
    void Gauge(ScreenFacts f)
    {
        Halo(palette.Open(Heat(shownCpu)), .2f, 0, 0, 190); Arc(Heat(shownCpu), 198, 26, 135, 270);
        Text("CPU", 0, -112, 36, new(.72f)); Number(shownCpu, f, 0, -4, 156); if (double.IsFinite(shownLoad)) Text($"{shownLoad:0}%", 0, 106, 44, palette.Open(Heat(shownCpu)));
    }

    // ---- Own picture ----
    void DropPicture() { picture?.Dispose(); picture = null; pictureOf = ""; }
    void Picture(string? path, double time)
    {
        if (path != pictureOf || picture is null)
        {
            DropPicture(); pictureOf = path ?? "";
            if (path is null || !File.Exists(path)) { Text("No picture yet", 0, 0, 40, new(.7f)); return; }
            try { picture = new(path); }
            catch (Exception e) when (ScreenMedia.Unreadable(e)) { DropPicture(); Text("Can't show this picture", 0, 0, 34, new(.7f)); return; }
        }
        Cover(picture, time);
    }
    void Cover(ScreenMedia m, double time)
    {
        var now = m.At(time); var k = Math.Max(wide * 2 / m.Width, high * 2 / m.Height); float w = m.Width * k, h = m.Height * k; g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.DrawImage(now, [new(-w / 2, -h / 2), new(w / 2, -h / 2), new(-w / 2, h / 2)], new RectangleF(0, 0, m.Width, m.Height), GraphicsUnit.Pixel, mirrored);
    }
    // ---- Videos that come with the app ----
    readonly Dictionary<string, (ScreenMedia? Media, string Path, int Version)> films = [];
    /// <summary>The video, or its small stand-in until the good one is ready.</summary>
    ScreenMedia? Reel(string id)
    {
        if (films.TryGetValue(id, out var f) && (Sketch || f.Version == Footage.Version)) return f.Media;
        var now = Footage.Version; var path = Sketch ? Footage.Small(id) : Footage.Find(id);
        if (path == f.Path && f.Media != null) { films[id] = f with { Version = now }; return f.Media; }
        ScreenMedia? next = null; try { next = new(path); } catch (Exception e) when (ScreenMedia.Unreadable(e)) { }
        f.Media?.Dispose(); films[id] = (next, path, now); return next;
    }
    void DropFilms(HashSet<string>? keep = null) { foreach (var id in films.Keys.Where(k => keep?.Contains(k) != true).ToList()) { films[id].Media?.Dispose(); films.Remove(id); } }
    void Film(string id, double time) { if (Reel(id) is { } m) Cover(m, time); }
    public void Dispose() { DropFilms(); DropPicture(); DropOwn(); DropGlyphs(); foreach (var f in fonts.Values) f.Dispose(); foreach (var s in sides.Values) s.Dispose(); middle.Dispose(); plain.Dispose(); measured.Dispose(); mirrored.Dispose(); g.Dispose(); canvas.Dispose(); }
}
