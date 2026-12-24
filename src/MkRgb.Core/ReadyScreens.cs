namespace MkRgb.Core;

/// <summary>
/// The ready-made screens with numbers and clocks. They are made of the same parts as a screen of your own,
/// so whatever one of them shows can be moved, changed or removed in the editor.
/// </summary>
public static class ReadyScreens
{
    /// <param name="wide">Half the width of the screen, when half of its shorter side is 240.</param>
    /// <param name="high">Half the height.</param>
    /// <param name="colors">The colors to use instead of its own.</param>
    public static ScreenDesign Make(ScreenLook look, double wide, double high, IReadOnlyList<string>? colors = null)
    {
        var c = colors is { Count: > 0 } ? colors : look.Colors; string first = c[0], second = c[1 % c.Count], words = c[2 % c.Count];
        List<ScreenItem> all = []; double W = wide, H = high; bool across = W > H * 1.3, upright = H > W * 1.3;
        ScreenItem Add(ScreenItem i) { all.Add(i); return i; }
        void Film(double light, double zoom = 1, double pan = 0) => Add(new() { Kind = "look", Look = look.Video, Full = true, Colors = [], Opacity = light, Zoom = zoom, PanX = pan, Name = "Video" });
        // A soft dark spot, so numbers stay readable whatever moves behind them.
        void Shade(double x, double y, double w, double h, double dark) => Add(new() { Kind = "shape", Style = "glow", X = x, Y = y, W = w, H = h, Colors = ["#000000"], Opacity = dark, Name = "Dark spot" });
        void Label(string text, double x, double y, double w, double h, string color) => Add(new() { Kind = "text", Text = text, X = x, Y = y, W = w, H = h, Colors = [color], Bold = true });
        void Number(string source, double x, double y, double w, double h, string color) => Add(new() { Kind = "reading", Source = source, X = x, Y = y, W = w, H = h, Colors = [color], Bold = true });
        void Dial(string source, double x, double y, double size, double thick, string from, string to, double start = 135, double sweep = 270, bool flip = false) => Add(new() { Kind = "ring", Source = source, X = x, Y = y, W = size, H = size, Thick = thick, Round = 1, Back = "#20242E", Colors = [from, to], Start = start, Sweep = sweep, Flip = flip, Glow = .55, Low = source.EndsWith("load") ? 0 : 20, High = source.EndsWith("load") ? 100 : 95 });
        void Time(string style, double x, double y, double w, double h, string color, bool bold = true) => Add(new() { Kind = "time", Style = style, Seconds = false, X = x, Y = y, W = w, H = h, Colors = [color], Bold = bold });
        List<string> back = ["#000000"];
        switch (look.Id)
        {
            case "heat":
                Film(.85); Shade(0, 0, 430, 430, .92); Dial("cpu", 0, 0, 462, .085, first, second);
                Label("CPU", 0, -112, 150, 38, first); Number("cpu", 0, -8, 320, 176, words); Number("cpu-load", 0, 104, 160, 50, second);
                break;
            case "duo":
                Film(.75);
                if (across || upright)
                {
                    // Room for two whole gauges.
                    double far = (across ? W : H) / 2, size = Math.Min(far * 2, Math.Min(W, H) * 2) - 26;
                    foreach (var (source, name, k, color) in new[] { ("cpu", "CPU", -1, first), ("gpu", "GPU", 1, second) })
                    {
                        double x = across ? far * k : 0, y = across ? 0 : far * k;
                        Shade(x, y, size * .98, size * .98, .92); Dial(source, x, y, size, .1, color, color); Label(name, x, y - size * .24, size * .4, size * .09, color);
                        Number(source, x, y - size * .02, size * .66, size * .36, words); Number(source + "-load", x, y + size * .22, size * .36, size * .11, color);
                    }
                    break;
                }
                Shade(0, 0, 450, 450, .92); Dial("cpu", 0, 0, 462, .085, first, first, 98, 164); Dial("gpu", 0, 0, 462, .085, second, second, 98, 164, true);
                foreach (var (source, name, x, color) in new[] { ("cpu", "CPU", -92, first), ("gpu", "GPU", 92, second) }) { Label(name, x, -84, 120, 34, color); Number(source, x, -6, 178, 112, words); Number(source + "-load", x, 74, 120, 40, color); }
                Add(new() { Kind = "shape", Style = "line", W = 3, H = 150, Colors = ["#FFFFFF"], Opacity = .28 });
                break;
            case "stats":
                {
                    Film(.6); double x = Math.Min(W * .5, 400) * (across ? 1 : .9) - (across ? 0 : 6), w = across ? Math.Min(W * .8, 320) : 190, top = upright ? -H * .3 : 0;
                    Shade(0, top - 30, W * 1.95, 420, .8);
                    foreach (var (source, name, k, color) in new[] { ("cpu", "CPU", -1, first), ("gpu", "GPU", 1, second) })
                    {
                        Label(name, x * k, top - 126, 130, 36, color); Number(source, x * k, top - 46, w, 116, words);
                        Add(new() { Kind = "bar", Source = source + "-load", Low = 0, High = 100, X = x * k, Y = top + 32, W = w * .84, H = 14, Round = 1, Back = "#20242E", Colors = [color], Glow = .5 }); Number(source + "-load", x * k, top + 74, 130, 44, color);
                    }
                    Add(new() { Kind = "graph", Style = "filled", Source = "gpu-load", Low = 0, High = 100, Y = H - 52, W = W * 2, H = 104, Thick = .1, Colors = [first, second], Opacity = .8, Span = 60 });
                    break;
                }
            case "sun":
                {
                    Film(1); double x = across ? W * .62 : 0, y = across ? -30 : upright ? -H * .55 : -112;
                    Shade(x, y + (across ? 30 : 0), 380, across ? 380 : 270, .8); Label("GPU", x, y - 64, 120, 34, first); Number("gpu", x, y + 10, 260, 128, words); Number("gpu-load", x, across ? y + 96 : H - 58, 150, 46, first);
                    break;
                }
            case "nighttime":
                Film(1); Shade(0, -84, Math.Min(W * 2, 600), 310, .8); Time("date", 0, -160, 250, 38, second); Time("time", 0, -66, Math.Min(W * 2 - 90, 480), 166, first);
                break;
            case "pulse":
                Film(.8); Shade(0, 0, 300, 300, .55);
                Add(new() { Kind = "clock", Style = "marks", W = 462, H = 462, Colors = [first, second], Outline = .2 });
                break;
            case "deep":
                {
                    // On a wide screen the jellyfish swims on the left and the time stands on the right.
                    if (across) Film(1, 1.35, 1); else Film(1); double x = across ? W * .58 : 0, y = across ? 0 : upright ? H * .62 : 118;
                    Shade(x, y + 10, 420, 260, .9); Time("time", x, y, Math.Min(across ? W * .8 : W * 1.5, 340), 104, first); Time("date", x, y + 68, 230, 34, second, false);
                    break;
                }
            case "trail":
                {
                    back = ["#111B33", "#05060B"]; double x = across ? W * .5 : 92, w = across ? Math.Min(W * .8, 330) : 180;
                    foreach (var (source, color) in new[] { ("gpu", second), ("cpu", first) }) Add(new() { Kind = "graph", Style = "filled", Source = source, Low = 20, High = 95, Y = H * .42, W = W * 2, H = H * 1.16, Thick = .035, Colors = [color], Opacity = .85, Span = 120 });
                    foreach (var (source, name, k, color) in new[] { ("cpu", "CPU", -1, first), ("gpu", "GPU", 1, second) }) { Label(name, x * k, -H + 92, 120, 34, color); Number(source, x * k, -H + 160, w, 96, words); }
                    break;
                }
            default: throw new ArgumentException("Not a ready-made screen: " + look.Id);
        }
        foreach (var i in all) if (i.Style == "") i.Style = ScreenDesigns.Kinds[i.Kind][0];
        return new() { Name = look.Name, Colors = back, Items = all };
    }
}
