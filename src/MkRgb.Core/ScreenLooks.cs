namespace MkRgb.Core;

/// <param name="Uses">Controls that matter for the look, so the interface only shows those.</param>
/// <param name="Fps">Pictures a second it needs. Fewer is lighter, and a clock doesn't need many.</param>
public record ScreenLook(string Id, string Name, string Group, string[] Uses, string[] Colors, int Fps = 24)
{
    /// <summary>The video that comes with the app and that this look shows, on its own or behind readings.</summary>
    public string Video { get; init; } = "";
    /// <summary>Who made that video and what allows sharing it.</summary>
    public string Credit { get; init; } = "";
    /// <summary>Made of the same parts as a screen of your own, so it can be taken apart in the editor.</summary>
    public bool Ready { get; init; }
}

/// <summary>Everything a cooler's screen can show.</summary>
public static class ScreenLooks
{
    static readonly string[] Heat = ["#1F8BFF", "#2BE58A", "#FFC21F", "#FF2D1F"];
    const string Beeple = "Video by Beeple, CC BY 3.0, cut to a loop.", Nasa = "Video by NASA's Goddard Space Flight Center";
    static readonly (string Id, string Name, string Credit)[] videos =
    [
        ("core", "Burning core", Beeple), ("rings", "Neon rings", Beeple), ("hills", "Neon hills", Beeple), ("tunnel", "Neon tunnel", Beeple), ("blackhole", "Black hole", Nasa + " / Jeremy Schnittman."),
        ("ship", "Spaceship", Beeple), ("lightspeed", "Light speed", Beeple), ("supernova", "Supernova", Nasa + " Conceptual Image Lab."), ("city", "Neon city", Beeple), ("orbs", "Orbs", Beeple),
        ("dance", "Two black holes", Nasa + " / Jeremy Schnittman and Brian P. Powell."), ("hexagons", "Hexagon shaft", Beeple), ("liquid", "Liquid neon", Beeple), ("sunrain", "Fire rain on the Sun", Nasa + " / SDO."),
        ("pulsar", "Pulsar", Nasa + " / Dana Berry."), ("jupiter", "Jupiter", Nasa + " / Hubble."), ("jellyfish", "Deep sea jellyfish", "Video by NOAA Ocean Exploration."),
    ];
    static ScreenLook Ready(string id, string name, string video, params string[] colors) => new(id, name, "Numbers and time", ["colors"], colors, video == "" ? 10 : 24) { Ready = true, Video = video, Credit = Array.Find(videos, v => v.Id == video).Credit ?? "" };
    public static readonly ScreenLook[] All =
    [
        .. videos.Select(v => new ScreenLook(v.Id, v.Name, "Videos", ["speed"], []) { Video = v.Id, Credit = v.Credit }),
        Ready("heat", "Processor heat", "core", "#22D3EE", "#A66BFF", "#FFFFFF"),
        Ready("duo", "Processor and graphics", "tunnel", "#22D3EE", "#FF7A2E", "#FFFFFF"),
        Ready("stats", "Heat and load", "city", "#22D3EE", "#D946EF", "#FFFFFF"),
        Ready("sun", "Graphics card heat", "sunrain", "#FFD089", "#FF7A2E", "#FFFFFF"),
        Ready("nighttime", "Neon hills clock", "hills", "#FFFFFF", "#7DF3FF"),
        Ready("pulse", "Pulsar clock", "pulsar", "#FFFFFF", "#7DB4FF"),
        Ready("deep", "Deep sea clock", "jellyfish", "#FFFFFF", "#FFC861"),
        Ready("trail", "Heat over time", "", "#22D3EE", "#A855F7", "#FFFFFF"),
        new("gauge", "Simple gauge", "In your own colors", ["colors"], Heat, 10),
        new("reactor", "Reactor", "In your own colors", ["colors", "speed"], ["#22B8FF", "#9FF3FF"]),
        new("warp", "Warp speed", "In your own colors", ["colors", "speed"], ["#8FC7FF", "#FFFFFF"]),
        new("music", "Music", "In your own colors", ["colors", "speed"], ["#FF2D55", "#FFB01F", "#1FFFA1"]),
        new("code", "Falling code", "In your own colors", ["colors", "speed"], ["#2BFF77", "#063D1C"]),
        new("picture", "Picture, GIF or video", "Yours", ["picture", "speed"], []),
        new("off", "Black", "Yours", [], [], 1),
    ];
    /// <summary>A screen you made yourself. Those are listed one by one, so this is not in the list.</summary>
    public static readonly ScreenLook Own = new("own", "Your own screen", "Yours", [], [], 24);
    public static ScreenLook? Find(string id) => id == Own.Id ? Own : Array.Find(All, l => l.Id == id);
    /// <summary>The colors a screen uses: your own, those of the lights, or the ones the look comes with.</summary>
    public static IReadOnlyList<string> Colors(ScreenSetup s, Scene scene)
    {
        if ((s.Match || s.Look == Own.Id) && scene.Layers.LastOrDefault(l => !l.Hidden) is { } top) return top.Colors is { Count: > 0 } c && Effects.All[Math.Max(0, Effects.IndexOf(top.Effect))].Uses.Any(u => u.StartsWith("colors", StringComparison.Ordinal)) ? c : [];
        return s.Colors.Count > 0 ? s.Colors : Find(s.Look)?.Colors ?? [];
    }
}
