using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using MkRgb.Core;

namespace MkRgb.App;

// The screens you make yourself. The editor shows these very pictures, so what you see there is what the cooler gets.
public sealed partial class ScreenPainter
{
    readonly Dictionary<string, ScreenMedia?> media = [];
    readonly Dictionary<string, ScreenPainter> inner = [];
    readonly Dictionary<string, Bitmap> veils = [];
    readonly Dictionary<string, Palette> palettes = [];
    readonly Dictionary<string, double> gliding = [];
    readonly Dictionary<(string, FontStyle, float), Font> letters = [];
    static readonly Dictionary<string, FontFamily> families = [];
    ScreenDesign? drawn;
    Bitmap? sheet;
    Graphics? sheetInk;

    void Own(ScreenDesign d, string? folder, IReadOnlyList<string> lights, ScreenFacts f, double time, float dt, string? hold)
    {
        if (!ReferenceEquals(d, drawn)) { drawn = d; layers.Clear(); Forget(d); }
        var back = Colored(d.Colors);
        if (d.Colors.Count == 1) g.Clear(Of(back.Open(0)));
        else { using var b = Fade(back, new(-wide - 1, -high - 1, wide * 2 + 2, high * 2 + 2), (float)d.Slant); g.FillRectangle(b, -wide - 1, -high - 1, wide * 2 + 2, high * 2 + 2); }
        for (var n = 0; n < d.Items.Count; n++)
        {
            int first = n, to = n; var code = ""; while (to < d.Items.Count && Still(d.Items[to], lights, f) is { } now) { code += now + '\n'; to++; }
            if (to == n) { One(d.Items[n]); continue; }
            Lay(first, code, () => { for (var k = first; k < to; k++) One(d.Items[k]); }); n = to - 1;
        }
        void One(ScreenItem i)
        {
            if (i.Hidden || i.Opacity <= 0) return;
            var before = g.Save();
            try { Item(i, folder, i.Match ? lights : i.Colors, f, time, dt, i.Id == hold); }
            // One thing that can't be drawn must not take the others with it.
            catch (Exception e) when (ScreenMedia.Unreadable(e)) { }
            finally { g.Restore(before); }
        }
    }
    void Item(ScreenItem i, string? folder, IReadOnlyList<string> colors, ScreenFacts f, double time, float dt, bool hold)
    {
        float w = i.Full ? wide * 2 : (float)i.W, h = i.Full ? high * 2 : (float)i.H, x = i.Full ? 0 : (float)i.X, y = i.Full ? 0 : (float)i.Y, turn = i.Full ? 0 : (float)i.Angle, size = 1, alpha = (float)i.Opacity;
        var pace = time * (.25 + i.Speed * 1.5); var t = (float)(pace % 100000);
        if (!hold)
            switch (i.Motion)
            {
                case "spin": turn += (float)(pace * 60 % 360); break;
                case "pulse": size = 1 + .08f * MathF.Sin(t * 3); break;
                case "float": y += MathF.Sin(t * 1.6f) * 10; break;
                case "sway": turn += MathF.Sin(t * 1.8f) * 8; break;
                case "blink": alpha *= Smooth(.1f, .6f, .5f + .5f * MathF.Sin(t * 4)); break;
                case "slide": x = wide + w / 2 - Frac(t * .12f) * (wide * 2 + w); break;
                case "bounce": x = Swing(t * .13f) * MathF.Abs(wide - w / 2); y = Swing(t * .097f + .4f) * MathF.Abs(high - h / 2); break;
            }
        if (alpha <= .004f) return;
        g.TranslateTransform(x, y); if (turn != 0) g.RotateTransform(turn); if (size != 1) g.ScaleTransform(size, size);
        // What is made of several parts is drawn whole first, or its parts would shine through each other.
        if (alpha > .995f || i.Kind is "picture" or "look" || i.Kind is "text" or "time" or "reading" or "bar" or "shape" && i.Glow <= 0 && i.Outline <= 0 && i.Back == "") { Part(alpha); return; }
        if (sheet is null) { sheet = new(width, height, PixelFormat.Format32bppPArgb); sheetInk = Soft(sheet); }
        var under = g; sheetInk!.Clear(Color.Transparent); sheetInk.Transform = under.Transform; g = sheetInk;
        try { Part(1); } finally { g = under; }
        g.ResetTransform(); using var fade = new ImageAttributes(); fade.SetColorMatrix(new() { Matrix33 = alpha });
        g.DrawImage(sheet, new Rectangle(0, 0, width, height), 0, 0, width, height, GraphicsUnit.Pixel, fade);
        void Part(float alpha) => Kind(i, folder, colors, f, time, pace, dt, w, h, alpha);
    }
    void Kind(ScreenItem i, string? folder, IReadOnlyList<string> colors, ScreenFacts f, double time, double pace, float dt, float w, float h, float alpha)
    {
        switch (i.Kind)
        {
            case "text": Words(i.Text, i, Colored(colors), w, h, alpha); break;
            case "time": Words(Moment(i, f), i, Colored(colors), w, h, alpha); break;
            case "reading":
                {
                    var r = f.Read(i.Source); var (number, unit) = r.Write(f.Fahrenheit, i.Decimals);
                    Words(i.Text + number, i, Colored(colors), w, h, alpha, i.ByValue ? Part(i, r.Value) : null, i.Unit ? unit : ""); break;
                }
            case "ring": Dial(i, Colored(colors), Part(i, Glide(i, f, dt)), w, h, alpha); break;
            case "bar": Bar(i, Colored(colors), Part(i, Glide(i, f, dt)), w, h, alpha); break;
            case "graph": Graph(i, Colored(colors), f, w, h, alpha); break;
            case "clock": Hands(i, Colored(colors), f, MathF.Min(w, h) / 2, alpha); break;
            case "shape": Shape(i, Colored(colors), w, h, alpha); break;
            case "picture": Photo(i, Media(i.File, folder), pace, w, h, alpha); break;
            // A video that comes with the app is a picture like any other.
            case "look" when !i.Clear && ScreenLooks.Find(i.Look) is { Ready: false, Video: { Length: > 0 } film }: Photo(i, Reel(film), pace, w, h, alpha); break;
            case "look": Inner(i, colors, f, time, w, h, alpha); break;
        }
    }
    /// <summary>Light around things is made of this many thin veils.</summary>
    const int Soften = 8;
    static float Swing(float t) => 1 - MathF.Abs(Frac(t) * 2 - 1) * 2;
    Palette Colored(IReadOnlyList<string> colors)
    {
        if (colors.Count == 0) return Palette.Rainbow;
        var code = string.Join(' ', colors);
        if (palettes.TryGetValue(code, out var p)) return p;
        if (palettes.Count > 100) palettes.Clear();
        return palettes[code] = new(colors);
    }
    static LinearGradientBrush Fade(Palette p, RectangleF r, float slant, float alpha = 1)
    {
        var b = new LinearGradientBrush(r, Color.Black, Color.White, slant); var n = p.Colors <= 1 ? 2 : 17;
        b.InterpolationColors = new(n) { Colors = [.. Enumerable.Range(0, n).Select(i => Of(p.Open(i / (float)(n - 1)), alpha))], Positions = [.. Enumerable.Range(0, n).Select(i => i / (float)(n - 1))] };
        return b;
    }
    /// <summary>Lets go of everything the changed design no longer uses.</summary>
    void Forget(ScreenDesign? d)
    {
        var files = d?.Items.Where(i => i.Kind == "picture").Select(i => i.File).ToHashSet() ?? []; var ids = d?.Items.Select(i => i.Id).ToHashSet() ?? [];
        foreach (var k in media.Keys.Where(k => !files.Contains(k)).ToList()) { media[k]?.Dispose(); media.Remove(k); }
        DropFilms(d?.Items.Where(i => i.Kind == "look").Select(i => ScreenLooks.Find(i.Look)?.Video ?? "").ToHashSet() ?? []);
        foreach (var k in inner.Keys.Where(k => !ids.Contains(k)).ToList()) { inner[k].Dispose(); inner.Remove(k); }
        foreach (var k in veils.Keys.Where(k => !ids.Contains(k)).ToList()) { veils[k].Dispose(); veils.Remove(k); }
        foreach (var k in gliding.Keys.Where(k => !ids.Contains(k)).ToList()) gliding.Remove(k);
    }
    void DropOwn()
    {
        if (drawn is null) return;
        drawn = null; DropLayers(); Forget(null); palettes.Clear(); sheetInk?.Dispose(); sheet?.Dispose(); sheetInk = null; sheet = null;
        foreach (var l in letters.Values) l.Dispose(); letters.Clear();
    }

    // ---- Readings ----
    double Glide(ScreenItem i, ScreenFacts f, float dt)
    {
        var to = f.Read(i.Source).Value; if (!double.IsFinite(to)) { gliding.Remove(i.Id); return to; }
        return gliding[i.Id] = gliding.TryGetValue(i.Id, out var was) && dt > 0 ? was + (to - was) * (1 - Math.Exp(-dt * 4)) : to;
    }
    static float Part(ScreenItem i, double v) => double.IsFinite(v) && i.High != i.Low ? (float)Math.Clamp((v - i.Low) / (i.High - i.Low), 0, 1) : 0;
    void Dial(ScreenItem i, Palette p, float k, float w, float h, float alpha)
    {
        float all = MathF.Min(w, h) / 2, thick = MathF.Max(1, (float)i.Thick * all), r = all - thick / 2, sweep = (float)i.Sweep * (i.Flip ? -1 : 1), from = i.Flip ? 180 - (float)i.Start : (float)i.Start; var caps = i.Round > .5 && sweep is > -360 and < 360;
        if (r <= 0) return;
        Vector3 At(float a) => p.Open(i.ByValue ? k : a);
        if (i.Style == "steps")
        {
            var n = Math.Clamp((int)(MathF.Abs(sweep) / 360 * MathF.Tau * r / (thick * .75f + 5)), 4, 90); var one = sweep / n; var back = i.Back == "" ? default : p1(i.Back);
            for (var s = 0; s < n; s++) { var on = s + .5f < k * n; if (on) Ring(At(s / (float)(n - 1)), alpha, r, thick, from + (s + .18f) * one, one * .64f); else if (i.Back != "") Ring(back, alpha, r, thick, from + (s + .18f) * one, one * .64f); }
            return;
        }
        if (i.Back != "") Turned(p1(i.Back), alpha, r, thick, from, sweep, caps);
        if (i.Style == "needle")
        {
            if (p.Colors > 1 && !i.ByValue) Rainbow(1, .9f);
            var a = (from + sweep * k) / 360 * Tau; float c = MathF.Cos(a), s = MathF.Sin(a); var color = i.ByValue ? At(k) : p.Open(p.Colors > 1 ? k : 0);
            using var needle = new SolidBrush(Of(color, alpha)); var broad = MathF.Max(2.5f, all * .045f); g.FillPolygon(needle, (PointF[])[new(-s * broad, c * broad), new(c * r, s * r), new(s * broad, -c * broad), new(-c * broad * 2, -s * broad * 2)]);
            Dot(color, alpha, 0, 0, broad * 2); Dot(Vector3.Zero, alpha * .7f, 0, 0, broad * .9f); return;
        }
        if (k <= 0) return;
        if (i.Glow > 0) for (var q = Soften; q > 0; q--) Ring(At(k), alpha * (float)i.Glow * .055f, r, thick * (1 + q * .3f), from, sweep * k, true);
        Rainbow(k, 1);
        void Rainbow(float upTo, float power)
        {
            if (p.Colors <= 1 || i.ByValue) { Turned(At(k), alpha * power, r, thick, from, sweep * upTo, caps); return; }
            var steps = Math.Max(2, (int)(MathF.Abs(sweep) / 4)); var lit = upTo * steps; // See-through pieces may not overlap, or every seam would show.
            for (var s = 0; s < lit; s++) { var part = MathF.Min(1, lit - s); Ring(At(s / (float)steps), alpha * power, r, thick, from + s * sweep / steps, sweep / steps * part + (alpha > .99f && s + 1 < lit ? MathF.Sign(sweep) * .6f : 0)); }
            if (caps) { Cap(from, At(0)); Cap(from + sweep * upTo, At(upTo)); }
        }
        void Cap(float degrees, Vector3 c) { var a = degrees / 360 * Tau; if (alpha > .99f) Dot(c, alpha, MathF.Cos(a) * r, MathF.Sin(a) * r, thick / 2); }
        static Vector3 p1(string hex) => new Palette([hex]).Open(0);
        void Turned(Vector3 c, float a, float radius, float broad, float start, float far, bool round) { if (MathF.Abs(far) >= 359.9f) Ring(c, a, radius, broad); else Ring(c, a, radius, broad, start, far, round); }
    }
    void Bar(ScreenItem i, Palette p, float k, float w, float h, float alpha)
    {
        // Lying down it fills to the right, standing up it fills to the top.
        var up = h > w; float length = up ? h : w, broad = up ? w : h; if (up) g.RotateTransform(-90); if (i.Flip) g.ScaleTransform(-1, 1);
        Vector3 At(float a) => p.Open(i.ByValue ? k : a); var back = i.Back == "" ? default(Color?) : Of(Colored([i.Back]).Open(0), alpha);
        if (i.Style == "steps")
        {
            var n = Math.Clamp((int)(length / (broad * .5f + 5)), 4, 80); var one = length / n;
            for (var s = 0; s < n; s++)
            {
                var on = s + .5f < k * n; if (!on && back is null) continue;
                using var b = new SolidBrush(on ? Of(At(s / (float)(n - 1)), alpha) : back!.Value); using var piece = Corners(-length / 2 + (s + .14f) * one, -broad / 2, one * .72f, broad, (float)i.Round); g.FillPath(b, piece);
            }
            return;
        }
        if (back is { } c) { using var b = new SolidBrush(c); using var whole = Corners(-length / 2, -broad / 2, length, broad, (float)i.Round); g.FillPath(b, whole); }
        if (k <= 0) return;
        var full = MathF.Max(length * k, MathF.Min(length, broad * (float)i.Round)); using var part = Corners(-length / 2, -broad / 2, full, broad, (float)i.Round);
        if (i.Glow > 0) for (var q = Soften; q > 0; q--) { using var pen = new Pen(Of(At(k), alpha * (float)i.Glow * .055f), broad * q * .19f) { LineJoin = LineJoin.Round }; g.DrawPath(pen, part); }
        if (p.Colors > 1 && !i.ByValue) { using var fade = Fade(p, new(-length / 2 - 1, -broad / 2 - 1, length + 2, broad + 2), 0, alpha); g.FillPath(fade, part); }
        else { using var one = new SolidBrush(Of(At(k), alpha)); g.FillPath(one, part); }
    }
    void Graph(ScreenItem i, Palette p, ScreenFacts f, float w, float h, float alpha)
    {
        if (i.Back != "") { using var b = new SolidBrush(Of(Colored([i.Back]).Open(0), alpha)); using var box = Corners(-w / 2, -h / 2, w, h, (float)i.Round); g.FillPath(b, box); }
        var past = f.Trail?.Invoke(i.Source, i.Span + 2) ?? []; if (past.Length == 0) return;
        // The newest reading slides in, so the line moves evenly.
        float one = w / i.Span, shift = f.Now.Millisecond / 1000f * one, thick = 1.5f + (float)i.Thick * 16; var last = double.IsFinite(past[^1]) ? Part(i, past[^1]) : 0;
        g.SetClip(new RectangleF(-w / 2, -h / 2, w, h), CombineMode.Intersect);
        float X(int n) => w / 2 + one - shift - (past.Length - 1 - n) * one; float Y(float v) => h / 2 - thick / 2 - Part(i, v) * (h - thick);
        var points = new List<PointF>(); for (var n = 0; n < past.Length; n++) if (float.IsFinite(past[n])) points.Add(new(X(n), Y(past[n]))); if (points.Count < 2) return;
        if (i.Style == "bars")
        {
            foreach (var q in points) { using var b = new SolidBrush(Of(p.Open(i.ByValue || p.Colors > 1 ? (h / 2 - q.Y) / h : 0), alpha)); g.FillRectangle(b, q.X - one * .4f, q.Y, one * .8f, h / 2 - q.Y); }
            return;
        }
        var line = i.ByValue ? p.Open(last) : p.Open(1);
        if (i.Style == "filled")
        {
            using var area = new GraphicsPath(); area.AddLines((PointF[])[new(points[0].X, h / 2), .. points, new(points[^1].X, h / 2)]);
            using var b = new LinearGradientBrush(new RectangleF(-w / 2, -h / 2 - 1, w, h + 2), Of(line, alpha * .55f), Of(p.Open(0), alpha * .06f), 90f); g.FillPath(b, area);
        }
        if (i.Glow > 0) for (var q = Soften; q > 0; q--) { using var wide = new Pen(Of(line, alpha * (float)i.Glow * .055f), thick * (1 + q * .6f)) { LineJoin = LineJoin.Round }; g.DrawLines(wide, [.. points]); }
        using var pen = p.Colors > 1 && !i.ByValue ? new Pen(Fade(p, new(-w / 2 - 1, -h / 2 - 1, w + 2, h + 2), -90, alpha), thick) : new Pen(Of(line, alpha), thick); pen.LineJoin = LineJoin.Round; g.DrawLines(pen, [.. points]);
    }

    // ---- Words and time ----
    static string Moment(ScreenItem i, ScreenFacts f) => i.Style switch
    {
        "hour" => f.Now.ToString(f.TwelveHours ? "%h" : "HH"), "minute" => f.Now.ToString("mm"), "second" => f.Now.ToString("ss"), "weekday" => f.Now.ToString("dddd"), "date" => f.Now.ToString(f.TwelveHours ? "MMMM d" : "d MMMM"),
        "short" => f.Now.ToString("ddd d"), "day" => f.Now.ToString("%d"), "year" => f.Now.ToString("yyyy"), _ => f.Now.ToString((f.TwelveHours ? "h:mm" : "HH:mm") + (i.Seconds ? ":ss" : "")),
    };
    static FontFamily Family(string name)
    {
        if (name == "") return face;
        lock (families)
        {
            if (families.TryGetValue(name, out var f)) return f;
            // A font from another PC may be missing here.
            try { f = new(name); } catch (ArgumentException) { f = face; }
            return families[name] = f;
        }
    }
    /// <summary>As large as the box allows, so making the box bigger makes the words bigger.</summary>
    /// <param name="unit">Stands small behind the number, the way displays show it.</param>
    void Words(string text, ScreenItem i, Palette p, float w, float h, float alpha, float? value = null, string unit = "")
    {
        if (text.Length == 0) return;
        var family = Family(i.Font); var style = (i.Bold ? FontStyle.Bold : 0) | (i.Italic ? FontStyle.Italic : 0);
        if (!family.IsStyleAvailable(style)) style = Enumerable.Range(0, 4).Select(s => (FontStyle)s).FirstOrDefault(family.IsStyleAvailable);
        Font Of2(float s) { if (letters.TryGetValue((family.Name, style, s), out var l)) return l; if (letters.Count > 60) { foreach (var o in letters.Values) o.Dispose(); letters.Clear(); } return letters[(family.Name, style, s)] = new(family, s, style, GraphicsUnit.Pixel); }
        var lines = text.Split('\n'); float size = MathF.Max(1, MathF.Round(h / lines.Length * .84f * 2) / 2); float Broad(string l, float s) => g.MeasureString(l, Of2(s), PointF.Empty, measured).Width; float Small() => MathF.Max(1, MathF.Round(size * (unit[0] == '°' ? .42f : .56f) * 2) / 2);
        // Degrees hang on to the digits, which stay close to the middle.
        unit = unit.Trim(); var hang = unit != "" && unit[0] == '°' && i.Align == "center" && lines.Length == 1; float All() => lines.Max(l => Broad(l, size)) + (unit == "" ? 0 : (Broad(unit, Small()) + size * .02f) * (hang ? 1.5f : 1)); var broad = All();
        if (broad > w) { size = MathF.Max(1, MathF.Floor(size * w / broad * 2) / 2); broad = All(); }
        var side = sides[i.Align]; var x = i.Align == "left" ? -w / 2 : i.Align == "right" ? w / 2 : 0; float step = size * 1.19f, y0 = -(lines.Length - 1) * step / 2 + size * .06f;
        List<(string Text, float Size, float X, float Y)> parts = [.. lines.Select((l, n) => (l, size, x, y0 + n * step))];
        if (unit != "")
        {
            // Degrees stand at the top of the digits, everything else on the same line as they do.
            float em = family.GetEmHeight(style), low = (family.GetCellAscent(style) - family.GetLineSpacing(style) / 2f) / em, small = Small(), last = Broad(lines[^1], size), left = i.Align == "left" ? -w / 2 : i.Align == "right" ? w / 2 - broad : hang ? -last / 2 - (broad - last) / 6 : -broad / 2;
            var y = parts[^1].Y; side = sides["left"]; if (lines.Length > 1) left = i.Align == "center" ? -(last + broad - lines.Max(l => Broad(l, size))) / 2 : left;
            parts = [.. parts.Select((q, n) => q with { X = n == parts.Count - 1 ? left : i.Align == "center" ? -Broad(q.Text, size) / 2 : i.Align == "right" ? w / 2 - Broad(q.Text, size) : left })];
            parts.Add((unit, small, left + last + size * .02f, y + (size - small) * low - (unit[0] == '°' ? (size - small) * .7f : 0)));
        }
        var solid = value is { } v ? p.Open(v) : p.Open(0); var plain = p.Colors <= 1 || value != null;
        if (plain && i.Outline <= 0 && i.Glow <= 0) { using var b = new SolidBrush(Of(solid, alpha)); foreach (var q in parts) g.DrawString(q.Text, Of2(q.Size), b, q.X, q.Y, side); return; }
        using var path = new GraphicsPath(FillMode.Winding); foreach (var q in parts) path.AddString(q.Text, family, (int)style, q.Size, new PointF(q.X, q.Y), side);
        if (path.PointCount == 0) return;
        if (i.Glow > 0) for (var q = Soften; q > 0; q--) { using var glow = new Pen(Of(plain ? solid : p.Open(.5f), alpha * (float)i.Glow * .06f), size * .05f * q) { LineJoin = LineJoin.Round }; g.DrawPath(glow, path); }
        if (i.Outline > 0) { using var edge = new Pen(Color.FromArgb((int)(alpha * 230), 0, 0, 0), size * .02f + size * .16f * (float)i.Outline) { LineJoin = LineJoin.Round }; g.DrawPath(edge, path); }
        if (plain) { using var b = new SolidBrush(Of(solid, alpha)); g.FillPath(b, path); }
        else { var r = path.GetBounds(); r.Inflate(1, 1); using var b = Fade(p, r, (float)i.Slant, alpha); g.FillPath(b, path); }
    }
    void Hands(ScreenItem i, Palette p, ScreenFacts f, float r, float alpha)
    {
        if (r < 2) return; g.ScaleTransform(r / 226, r / 226); Vector3 hand = p.Open(0), accent = p.Open(1); double s = f.Now.Second + (i.Seconds ? f.Now.Millisecond / 1000d : 0), m = f.Now.Minute + s / 60, h = f.Now.Hour % 12 + m / 60;
        if (i.Back != "") Dot(Colored([i.Back]).Open(0), alpha, 0, 0, 226);
        for (var n = 0; n < 60 && i.Style == "marks"; n++) { var big = n % 5 == 0; Line(hand, alpha * (big ? 1 : .4f), n * 6, big ? 196 : 210, 222, big ? 7 : 2.5f); }
        for (var n = 0; n < 12 && i.Style == "dots"; n++) { var a = n / 12f * Tau; Dot(n % 3 == 0 ? accent : hand, alpha, MathF.Sin(a) * 206, -MathF.Cos(a) * 206, n % 3 == 0 ? 10 : 6); }
        for (var n = 1; n <= 12 && i.Style == "numbers"; n++) { var a = n / 12f * Tau; using var b = new SolidBrush(Of(hand, alpha)); using var font = new Font(Family(i.Font), 42, Family(i.Font).IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold, GraphicsUnit.Pixel); g.DrawString(n.ToString(), font, b, MathF.Sin(a) * 194, -MathF.Cos(a) * 194 + 3, middle); }
        Line(hand, alpha, (float)h * 30, -24, 112, 15); Line(hand, alpha, (float)m * 6, -28, 172, 10); if (i.Seconds) Line(accent, alpha, (float)s * 6, -44, 200, 4.5f); Dot(accent, alpha, 0, 0, 13); Dot(Vector3.Zero, alpha, 0, 0, 5);
        void Line(Vector3 c, float a, float degrees, float from, float to, float thick) { var q = (degrees - 90) / 360 * Tau; using var pen = new Pen(Of(c, a), thick) { StartCap = LineCap.Round, EndCap = LineCap.Round }; g.DrawLine(pen, MathF.Cos(q) * from, MathF.Sin(q) * from, MathF.Cos(q) * to, MathF.Sin(q) * to); }
    }

    // ---- Forms and pictures ----
    static GraphicsPath Corners(float x, float y, float w, float h, float round)
    {
        var p = new GraphicsPath(); var r = MathF.Min(w, h) * Math.Clamp(round, 0, 1); if (r < .5f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        p.AddArc(x, y, r, r, 180, 90); p.AddArc(x + w - r, y, r, r, 270, 90); p.AddArc(x + w - r, y + h - r, r, r, 0, 90); p.AddArc(x, y + h - r, r, r, 90, 90); p.CloseFigure(); return p;
    }
    void Shape(ScreenItem i, Palette p, float w, float h, float alpha)
    {
        if (i.Style == "glow")
        {
            using var round = new GraphicsPath(); round.AddEllipse(-w / 2, -h / 2, w, h); var c = p.Open(0); var far = p.Open(1);
            using var soft = new PathGradientBrush(round) { InterpolationColors = new(4) { Colors = [Of(far, 0), Of(far, alpha * .22f), Of(Vector3.Lerp(far, c, .6f), alpha * .6f), Of(c, alpha)], Positions = [0, .35f, .7f, 1] } }; g.FillPath(soft, round); return;
        }
        var solid = p.Open(0); var plain = p.Colors <= 1; var edge = i.Style == "line" ? 0 : (float)i.Thick * MathF.Min(w, h) / 2;
        // The line stays inside the box.
        using var path = Form(i, w - edge, h - edge);
        if (i.Glow > 0) for (var q = Soften; q > 0; q--) { using var glow = new Pen(Of(solid, alpha * (float)i.Glow * .055f), 5f * q + edge) { LineJoin = LineJoin.Round }; g.DrawPath(glow, path); }
        using Brush fill = plain ? new SolidBrush(Of(solid, alpha)) : Fade(p, new(-w / 2 - 1, -h / 2 - 1, w + 2, h + 2), (float)i.Slant, alpha);
        if (edge <= 0) { g.FillPath(fill, path); return; }
        if (i.Back != "") { using var inside = new SolidBrush(Of(Colored([i.Back]).Open(0), alpha)); g.FillPath(inside, path); }
        using var pen = new Pen(fill, edge) { LineJoin = LineJoin.Round }; g.DrawPath(pen, path);
    }
    static GraphicsPath Form(ScreenItem i, float w, float h)
    {
        var path = new GraphicsPath();
        switch (i.Style)
        {
            case "circle": path.AddEllipse(-w / 2, -h / 2, w, h); break;
            case "triangle": path.AddPolygon((PointF[])[new(0, -h / 2), new(w / 2, h / 2), new(-w / 2, h / 2)]); break;
            case "hexagon": path.AddPolygon((PointF[])[.. Enumerable.Range(0, 6).Select(n => new PointF(MathF.Cos(n * Tau / 6) * w / 2, MathF.Sin(n * Tau / 6) * h / 2 / .866f))]); break;
            case "star": path.AddPolygon((PointF[])[.. Enumerable.Range(0, 10).Select(n => { var r = n % 2 == 0 ? .5f : .21f; return new PointF(MathF.Sin(n * Tau / 10) * w * r, -MathF.Cos(n * Tau / 10) * h * r); })]); break;
            case "heart":
                path.AddBezier(0, h * .5f, -w * .72f, h * .02f, -w * .5f, -h * .62f, 0, -h * .27f); path.AddBezier(0, -h * .27f, w * .5f, -h * .62f, w * .72f, h * .02f, 0, h * .5f); path.CloseFigure(); break;
            default: path.Dispose(); return Corners(-w / 2, -h / 2, w, h, i.Style == "line" ? 1 : (float)i.Round);
        }
        return path;
    }
    ScreenMedia? Media(string file, string? folder)
    {
        if (media.TryGetValue(file, out var m)) return m;
        try { m = folder is null || file == "" ? null : new(Path.Combine(folder, file)); }
        catch (Exception e) when (ScreenMedia.Unreadable(e)) { m = null; }
        return media[file] = m;
    }
    void Photo(ScreenItem i, ScreenMedia? m, double time, float w, float h, float alpha)
    {
        if (m is null)
        {
            // An empty frame shows where the picture will be.
            using var frame = new SolidBrush(Color.FromArgb((int)(alpha * 60), 255, 255, 255)); using var edge = Corners(-w / 2, -h / 2, w, h, (float)i.Round); g.FillPath(frame, edge);
            using var pen = new Pen(Color.FromArgb((int)(alpha * 190), 255, 255, 255), 4) { LineJoin = LineJoin.Round }; var s = MathF.Min(w, h) * .16f; g.DrawLines(pen, (PointF[])[new(-s * 1.5f, s), new(-s * .5f, -s * .4f), new(s * .2f, s * .4f), new(s * .7f, -s * .1f), new(s * 1.5f, s)]); g.DrawEllipse(pen, s * .5f, -s * 1.2f, s * .5f, s * .5f); return;
        }
        var picture = m.At(time); var zoom = (float)i.Zoom; float kx = w / m.Width, ky = h / m.Height; if (i.Style != "stretch") kx = ky = i.Style == "whole" ? MathF.Min(kx, ky) : MathF.Max(kx, ky); kx *= zoom; ky *= zoom;
        float bw = m.Width * kx, bh = m.Height * ky, px = -(float)i.PanX * MathF.Abs(bw - w) / 2, py = -(float)i.PanY * MathF.Abs(bh - h) / 2;
        if (i.Flip) { g.ScaleTransform(-1, 1); px = -px; }
        // The part of the picture that is inside the box.
        float l = MathF.Max(-w / 2, px - bw / 2), r = MathF.Min(w / 2, px + bw / 2), t = MathF.Max(-h / 2, py - bh / 2), b = MathF.Min(h / 2, py + bh / 2); if (r - l < .5f || b - t < .5f) return;
        Blit(picture, new((l - px + bw / 2) / kx, (t - py + bh / 2) / ky, (r - l) / kx, (b - t) / ky), l, t, r - l, b - t, (float)i.Round, alpha);
    }
    void Blit(Image picture, RectangleF from, float x, float y, float w, float h, float round, float alpha)
    {
        using var how = new ImageAttributes(); how.SetWrapMode(WrapMode.TileFlipXY); if (alpha < .995f) how.SetColorMatrix(new() { Matrix33 = alpha });
        var k = w * unit / from.Width; g.InterpolationMode = k is > .6f and < 1.7f ? InterpolationMode.Bilinear : InterpolationMode.HighQualityBilinear;
        if (round <= .005f) { g.DrawImage(picture, [new(x, y), new(x + w, y), new(x, y + h)], from, GraphicsUnit.Pixel, how); return; }
        // Cutting a picture out leaves rough edges, painting with it doesn't.
        from.Intersect(new(0, 0, picture.Width, picture.Height)); using var brush = new TextureBrush(picture, from, how); brush.TranslateTransform(x, y); brush.ScaleTransform(w / from.Width, h / from.Height);
        using var path = Corners(x, y, w, h, round); g.FillPath(brush, path);
    }
    void Inner(ScreenItem i, IReadOnlyList<string> colors, ScreenFacts f, double time, float w, float h, float alpha)
    {
        // In steps of a few points, so dragging a corner doesn't start over with every move.
        int pw = Math.Clamp((int)MathF.Ceiling(w * unit / 8) * 8, 16, Math.Max(16, width * 2)), ph = Math.Clamp((int)MathF.Ceiling(h * unit / 8) * 8, 16, Math.Max(16, height * 2)); if (i.Full) (pw, ph) = (width, height);
        if (!inner.TryGetValue(i.Id, out var p) || p.width != pw || p.height != ph) { p?.Dispose(); inner[i.Id] = p = new(pw, ph) { Sketch = Sketch }; }
        var picture = p.Draw(new() { Look = i.Look, Speed = i.Speed }, colors.Count > 0 || i.Match ? colors : ScreenLooks.Find(i.Look)?.Colors ?? [], f, time);
        if (i.Clear)
        {
            if (!veils.TryGetValue(i.Id, out var v) || v.Width != pw || v.Height != ph) { v?.Dispose(); veils[i.Id] = v = new(pw, ph, PixelFormat.Format32bppPArgb); }
            SeeThrough(picture, v); picture = v;
        }
        Blit(picture, new(0, 0, pw, ph), -w / 2, -h / 2, w, h, (float)i.Round, alpha);
    }
    int[] line = [];
    byte[] points = [];
    /// <summary>The darker a point, the more it lets through, like light on glass.</summary>
    void SeeThrough(Bitmap from, Bitmap to)
    {
        int w = from.Width, h = from.Height; if (line.Length < w) line = new int[w]; if (points.Length < w * 3) points = new byte[w * 3];
        var a = from.LockBits(new(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb); var b = to.LockBits(new(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (var y = 0; y < h; y++)
            {
                Marshal.Copy(a.Scan0 + y * a.Stride, points, 0, w * 3);
                for (var x = 0; x < w; x++) { int bl = points[x * 3], gr = points[x * 3 + 1], re = points[x * 3 + 2]; line[x] = Math.Max(bl, Math.Max(gr, re)) << 24 | re << 16 | gr << 8 | bl; }
                Marshal.Copy(line, 0, b.Scan0 + y * b.Stride, w);
            }
        }
        finally { from.UnlockBits(a); to.UnlockBits(b); }
    }
}
