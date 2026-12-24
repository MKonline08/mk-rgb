namespace MkRgb.Core;

/// <summary>A screen you made yourself: a background with things on it, from back to front.</summary>
public record ScreenDesign
{
    public string Id { get; set; } = Layer.NewId();
    public string Name { get; set; } = "My screen";
    /// <summary>One color, or more for a fade.</summary>
    public List<string> Colors { get; set; } = ["#000000"];
    /// <summary>The direction of that fade in degrees.</summary>
    public double Slant { get; set; } = 90;
    public List<ScreenItem> Items { get; set; } = [];
}
/// <summary>
/// One thing on such a screen. The shorter side of every screen measures 480 and 0,0 is its middle, so a design fits any cooler.
/// Each kind only uses the fields that mean something for it.
/// </summary>
public record ScreenItem
{
    public string Id { get; set; } = Layer.NewId();
    public string Kind { get; set; } = "text";
    /// <summary>Your own name for it in the list. Empty uses what it shows.</summary>
    public string Name { get; set; } = "";
    /// <summary>The middle of the item.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 240;
    public double H { get; set; } = 60;
    public double Angle { get; set; }
    /// <summary>Covers the whole screen, whatever its shape.</summary>
    public bool Full { get; set; }
    public bool Hidden { get; set; }
    public bool Locked { get; set; }
    public double Opacity { get; set; } = 1;
    public List<string> Colors { get; set; } = ["#FFFFFF"];
    /// <summary>Follows the colors of the lights instead.</summary>
    public bool Match { get; set; }
    /// <summary>The reading picks the color: the first when low, the last when high.</summary>
    public bool ByValue { get; set; }
    /// <summary>The color behind a ring, bar or graph. Empty is none.</summary>
    public string Back { get; set; } = "";
    public double Slant { get; set; }
    /// <summary>The words, or what stands in front of a reading.</summary>
    public string Text { get; set; } = "";
    /// <summary>A font of this PC. Empty uses the one of the app.</summary>
    public string Font { get; set; } = "";
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public string Align { get; set; } = "center";
    /// <summary>A dark edge, so words stay readable on a picture.</summary>
    public double Outline { get; set; }
    public double Glow { get; set; }
    /// <summary>A sensor, or "cpu", "gpu", "cpu-load" and "gpu-load", which work on every PC.</summary>
    public string Source { get; set; } = "cpu";
    public double Low { get; set; } = 20;
    public double High { get; set; } = 95;
    public bool Unit { get; set; } = true;
    public int Decimals { get; set; }
    /// <summary>The variant of its kind, such as the form of a shape or how a picture fits.</summary>
    public string Style { get; set; } = "";
    public double Thick { get; set; } = .16;
    public double Round { get; set; }
    /// <summary>Where a ring starts, in degrees from the right, and how far it goes.</summary>
    public double Start { get; set; } = 135;
    public double Sweep { get; set; } = 270;
    public bool Flip { get; set; }
    public bool Seconds { get; set; } = true;
    /// <summary>How much of the past a graph shows, in seconds.</summary>
    public int Span { get; set; } = 60;
    /// <summary>A picture, GIF or clip, as a file name in the app's own folder.</summary>
    public string File { get; set; } = "";
    public double Zoom { get; set; } = 1;
    public double PanX { get; set; }
    public double PanY { get; set; }
    /// <summary>One of the ready-made animations.</summary>
    public string Look { get; set; } = "";
    /// <summary>Black in the animation lets through what is behind it.</summary>
    public bool Clear { get; set; }
    public string Motion { get; set; } = "";
    /// <summary>Half is the normal speed.</summary>
    public double Speed { get; set; } = .5;
}
/// <summary>What a kind of item can be, shared by the drawing, the checks and the interface.</summary>
public static class ScreenDesigns
{
    public const int Most = 60, MostItems = 40;
    /// <summary>Every kind with its variants. The first variant is the usual one.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Kinds = new Dictionary<string, string[]>
    {
        ["text"] = [""], ["reading"] = [""],
        ["ring"] = ["smooth", "steps", "needle"], ["bar"] = ["smooth", "steps"], ["graph"] = ["filled", "line", "bars"],
        ["time"] = ["time", "hour", "minute", "second", "weekday", "date", "short", "day", "year"], ["clock"] = ["marks", "numbers", "dots", "bare"],
        ["picture"] = ["fill", "whole", "stretch"], ["look"] = [""],
        ["shape"] = ["box", "circle", "line", "triangle", "hexagon", "star", "heart", "glow"],
    };
    public static readonly string[] Motions = ["", "spin", "pulse", "float", "sway", "blink", "slide", "bounce"];
    public static bool Hears(ScreenDesign d) => d.Items.Any(i => !i.Hidden && i is { Kind: "look", Look: "music" });
    /// <summary>Pictures a second it needs. Only what moves costs anything.</summary>
    public static int Fps(ScreenDesign d)
    {
        var most = 1;
        foreach (var i in d.Items.Where(i => !i.Hidden))
            most = Math.Max(most, i.Motion != "" ? 24 : i.Kind switch
            {
                "picture" => Moves(i.File) ? 24 : 1,
                "look" => ScreenLooks.Find(i.Look)?.Fps ?? 1,
                "reading" => 5,
                "ring" or "bar" or "graph" => 10,
                "clock" => i.Seconds ? 10 : 1,
                "time" => i.Style == "second" || i.Style == "time" && i.Seconds ? 4 : 1,
                _ => 1,
            });
        return most;
    }
    public static bool Moves(string file) => file.EndsWith(".gif") || file.EndsWith(".clip");
    public static void Validate(ScreenDesign d)
    {
        if (string.IsNullOrWhiteSpace(d.Id) || d.Id.Length > 40) throw new InvalidDataException("This screen has no valid number.");
        if (string.IsNullOrWhiteSpace(d.Name) || d.Name.Length > 60) throw new InvalidDataException("Give the screen a name of up to 60 characters.");
        Check(d.Colors, 1); Range(d.Slant, -360, 360, "Direction");
        if (d.Items is null || d.Items.Contains(null!)) throw new InvalidDataException("The list of things on the screen is not valid.");
        if (d.Items.Count > MostItems) throw new InvalidDataException($"A screen holds up to {MostItems} things.");
        if (d.Items.Select(i => i.Id).Distinct().Count() != d.Items.Count) throw new InvalidDataException("Two things on the screen have the same number.");
        foreach (var i in d.Items) Validate(i);
    }
    static void Validate(ScreenItem i)
    {
        if (string.IsNullOrWhiteSpace(i.Id) || i.Id.Length > 40 || !Kinds.TryGetValue(i.Kind ?? "", out var styles)) throw new InvalidDataException("Unknown thing on the screen: " + i.Kind);
        if (i.Style is null or "") i.Style = styles[0];
        if (!styles.Contains(i.Style)) throw new InvalidDataException("Unknown variant: " + i.Style);
        if (!Motions.Contains(i.Motion)) throw new InvalidDataException("Unknown movement: " + i.Motion);
        if (i.Align is not ("left" or "center" or "right")) throw new InvalidDataException("Unknown side: " + i.Align);
        if (i.Name is null || i.Name.Length > 60 || i.Text is null || i.Text.Length > 400 || i.Font is null || i.Font.Length > 100 || i.Source is null || i.Source.Length > 300) throw new InvalidDataException("That text is too long.");
        if (i.Kind == "look" && (i.Look is "own" or "picture" or "off" || ScreenLooks.Find(i.Look) is null)) throw new InvalidDataException("Unknown screen animation.");
        CheckFile(i.File);
        Check(i.Colors, 0); if (i.Back != "") _ = Rgb.Parse(i.Back);
        Range(i.X, -4000, 4000, "Place"); Range(i.Y, -4000, 4000, "Place"); Range(i.W, 1, 4000, "Width"); Range(i.H, 1, 4000, "Height"); Range(i.Angle, -360, 360, "Angle");
        Range(i.Opacity, 0, 1, "Opacity"); Range(i.Slant, -360, 360, "Direction"); Range(i.Outline, 0, 1, "Edge"); Range(i.Glow, 0, 1, "Glow"); Range(i.Low, -1e9, 1e9, "Low"); Range(i.High, -1e9, 1e9, "High");
        Range(i.Decimals, 0, 3, "Decimals"); Range(i.Thick, 0, 1, "Thickness"); Range(i.Round, 0, 1, "Corners"); Range(i.Start, -360, 360, "Start"); Range(i.Sweep, 5, 360, "Length"); Range(i.Span, 10, 120, "Seconds");
        Range(i.Zoom, .1, 10, "Zoom"); Range(i.PanX, -1, 1, "Place"); Range(i.PanY, -1, 1, "Place"); Range(i.Speed, 0, 1, "Speed");
    }
    /// <summary>Only a name the app made itself, never a path.</summary>
    public static void CheckFile(string file)
    {
        if (file is null || file.Length > 80 || file.Length > 0 && (file != Path.GetFileName(file) || file.Contains(':'))) throw new InvalidDataException("That picture is not valid.");
    }
    static void Check(List<string> colors, int least)
    {
        if (colors is null || colors.Count < least || colors.Count > 6) throw new InvalidDataException("Use up to 6 colors.");
        foreach (var c in colors) _ = Rgb.Parse(c);
    }
    static void Range(double v, double low, double high, string what) { if (!double.IsFinite(v) || v < low || v > high) throw new InvalidDataException($"{what} is out of range."); }
}
/// <summary>A reading with what is needed to write it down.</summary>
public readonly record struct Reading(double Value, SensorKind Kind = SensorKind.Temperature, string Unit = "")
{
    public static readonly Reading None = new(double.NaN);
    /// <summary>The number the way people read it, and its unit.</summary>
    public (string Number, string Unit) Write(bool fahrenheit, int decimals)
    {
        var unit = Kind switch
        {
            SensorKind.Temperature => fahrenheit ? "°F" : "°C", SensorKind.Load or SensorKind.Control => "%", SensorKind.Clock => " MHz", SensorKind.Fan => " RPM", SensorKind.Power => " W", SensorKind.Voltage => " V",
            _ => Unit switch { "Data" => " GB", "SmallData" => " MB", "Throughput" => " MB/s", _ => "" },
        };
        if (!double.IsFinite(Value)) return ("–", unit);
        var v = Kind == SensorKind.Temperature && fahrenheit ? Value * 1.8 + 32 : Unit == "Throughput" ? Value / 1e6 : Value;
        return (v.ToString("F" + decimals, System.Globalization.CultureInfo.InvariantCulture), unit);
    }
}
