using System.Text.Json;
using System.Text.Json.Nodes;

namespace MkRgb.Core;

public static class Paths
{
    public static string UserData { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MK RGB");
    public static string MachineData { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MK RGB");
}
public sealed class SettingsStore(string directory)
{
    public string FilePath => Path.Combine(directory, "studio.json");
    string OldPath => Path.Combine(directory, "settings.json");
    /// <summary>Set when a damaged file was put aside, so the interface can say so.</summary>
    public string? Problem { get; private set; }
    public AppSettings Load()
    {
        foreach (var path in new[] { FilePath, FilePath + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json.Ui) ?? throw new InvalidDataException("Empty file.");
                Validate(s);
                if (path != FilePath) Problem = "Your settings file was damaged, so MK RGB restored the previous copy.";
                return s;
            }
            catch (Exception e) when (e is JsonException or InvalidDataException or FormatException)
            {
                File.Copy(path, path + ".damaged", true);
                Problem = "Your settings file was damaged, so MK RGB started fresh. The old file was kept as studio.json.damaged.";
            }
        }
        var settings = new AppSettings { Scenes = Presets.Make() };
        if (File.Exists(OldPath))
            try { Import(settings, File.ReadAllText(OldPath)); }
            catch (Exception e) when (e is JsonException or InvalidDataException or FormatException or InvalidOperationException) { Problem = "Settings from the older version could not be read: " + e.Message; }
        settings.SceneId = settings.Scenes.Any(s => s.Id == settings.SceneId) ? settings.SceneId : settings.Scenes[0].Id;
        Validate(settings);
        return settings;
    }
    public void Save(AppSettings s) { Validate(s); AtomicWrite(FilePath, JsonSerializer.Serialize(s, Json.File)); }
    public static void AtomicWrite(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    /// <summary>Brings devices, colors and scenes over from version 0.1. The old file is only read.</summary>
    static void Import(AppSettings s, string json)
    {
        var old = JsonNode.Parse(json)!.AsObject();
        T? Get<T>(JsonNode? n, string name) => n?[name] is { } v ? v.Deserialize<T>(Json.Options) : default;
        s.StartWithWindows = Get<bool>(old, "StartWithWindows");
        s.StartInTray = Get<bool>(old, "StartInTray");
        s.Fahrenheit = Get<bool>(old, "Fahrenheit");
        s.ReducedMotion = Get<bool>(old, "ReducedMotion");
        s.RetentionDays = Math.Clamp(Get<int?>(old, "RetentionDays") ?? 7, 1, 90);
        s.SensorNames = Get<Dictionary<string, string>>(old, "SensorNames") ?? [];
        s.Pinned = Get<List<string>>(old, "PinnedSensors") ?? [];
        s.RecentColors = Get<List<string>>(old, "RecentColors") ?? [];
        s.Alerts = Get<List<AlertRule>>(old, "Alerts") ?? [];
        foreach (var (id, zones) in Get<Dictionary<string, Dictionary<string, int>>>(old, "RgbZoneCounts") ?? [])
            s.Devices[id] = new() { Zones = zones };
        if (old["Profiles"] is not JsonArray profiles) return;
        var active = Get<string>(old, "ActiveProfileId");
        var kinds = new Dictionary<string, string> { ["Static"] = "solid", ["Breathing"] = "breathe", ["Pulse"] = "heartbeat", ["Rainbow"] = "rainbow", ["Wave"] = "wave", ["Chase"] = "comet", ["Gradient"] = "gradient", ["Sparkle"] = "sparkle", ["Ripple"] = "ripple", ["Audio"] = "music", ["Screen"] = "screen", ["Temperature"] = "sensor", ["FanSpeed"] = "sensor", ["Game"] = "game", ["Timeline"] = "fade" };
        Layer Convert(JsonNode l)
        {
            var kind = kinds.GetValueOrDefault(Get<string>(l, "Kind") ?? "", "solid");
            var layer = new Layer { Effect = kind, Speed = Math.Clamp(Get<double?>(l, "Speed") ?? .4, 0, 3), Brightness = Math.Clamp(Get<double?>(l, "Brightness") ?? 1, 0, 1), Source = Get<string>(l, "SensorId") ?? "" };
            layer.Colors = kind == "solid" ? [Get<string>(l, "Color") ?? "#FF5A1F"] : [Get<string>(l, "Color") ?? "#FF5A1F", Get<string>(l, "Color2") ?? "#FFB01F"];
            return layer;
        }
        // Only the profile in use has the user's current look; the presets cover the bundled ones.
        var current = profiles.FirstOrDefault(p => Get<string>(p, "Id") == active) ?? profiles.FirstOrDefault();
        if (current is null) return;
        var scene = new Scene { Name = "My lights", Layers = [.. (current["Layers"] as JsonArray ?? []).Where(l => l != null).Select(l => Convert(l!)).Take(16)] };
        if (scene.Layers.Count == 0) scene.Layers.Add(new());
        foreach (var d in (current["Layout"] as JsonArray ?? []).Where(d => d != null))
        {
            var id = Get<string>(d, "DeviceId") ?? "";
            if (!id.StartsWith("openrgb:")) continue;
            if (!s.Devices.TryGetValue(id, out var setup)) s.Devices[id] = setup = new();
            setup.ColorOrder = Get<string>(d, "ColorOrder") ?? "RGB";
            if (d!["Lighting"] is { } own) scene.Own[id] = Convert(own);
            foreach (var (led, hex) in Get<Dictionary<int, string>>(d, "LedOverrides") ?? [])
            {
                if (!scene.Paint.TryGetValue(id, out var paint)) scene.Paint[id] = paint = [];
                paint[led] = hex;
            }
        }
        // When every device had the same look, make it the scene's look so one change updates everything.
        static string Look(Layer l) => JsonSerializer.Serialize(l with { Id = "" }, Json.Ui);
        if (scene.Own.Count > 0 && scene.Own.Values.Select(Look).Distinct().Count() == 1)
        {
            scene.Layers = [scene.Own.Values.First()];
            scene.Own.Clear();
        }
        s.Scenes.Insert(0, scene);
        s.SceneId = scene.Id;
    }

    static void Range(double v, double low, double high, string what)
    {
        if (!double.IsFinite(v) || v < low || v > high) throw new InvalidDataException($"{what} must be between {low} and {high}.");
    }
    public static void Validate(AppSettings s)
    {
        if (s.Version != 2) throw new InvalidDataException("These settings are from a different MK RGB version.");
        if (s.Scenes.Count is 0 or > 500 || s.Scenes.Select(x => x.Id).Distinct().Count() != s.Scenes.Count) throw new InvalidDataException("Scenes need unique IDs.");
        foreach (var x in s.Scenes) Validate(x);
        Range(s.Brightness, 0, 1, "Brightness"); Range(s.Fps, 10, 120, "Frame rate"); Range(s.RetentionDays, 1, 90, "History days");
        Range(s.PlaylistMinutes, 1, 1440, "Playlist minutes"); Range(s.ApiPort, 1024, 65535, "Port"); Range(s.AwayMinutes, 0, 1440, "Minutes away");
        if (s.Shortcuts.Any(x => x.Key.Length > 20 || x.Value is null || x.Value.Length > 40)) throw new InvalidDataException("That shortcut is not valid.");
        if (s.KeepOpen is null || s.KeepOpen.Count > 100 || s.KeepOpen.Any(x => x is null || x.Length > 40)) throw new InvalidDataException("The list of other RGB apps is not valid.");
        if (s.Window is null || s.Window.Length is not (0 or 5)) s.Window = [];
        foreach (var c in s.RecentColors) _ = Rgb.Parse(c);
        foreach (var d in s.Devices.Values)
        {
            if (d.ColorOrder is not ("RGB" or "RBG" or "GRB" or "GBR" or "BRG" or "BGR")) throw new InvalidDataException("Unknown color order.");
            foreach (var n in d.Zones.Values) Range(n, 0, 10000, "LED count");
        }
        foreach (var f in s.Fans) Validate(f);
    }
    public static void Validate(Scene s)
    {
        if (string.IsNullOrWhiteSpace(s.Id) || string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > 80) throw new InvalidDataException("Give the scene a name of up to 80 characters.");
        if (s.Layers.Count is 0 or > 16) throw new InvalidDataException("A scene needs 1 to 16 layers.");
        foreach (var l in s.Layers.Concat(s.Own.Values)) Validate(l);
        foreach (var led in s.Paint.Values.SelectMany(p => p)) { Range(led.Key, 0, 10000, "LED number"); _ = Rgb.Parse(led.Value); }
    }
    public static void Validate(Layer l)
    {
        if (string.IsNullOrWhiteSpace(l.Id) || Effects.IndexOf(l.Effect) < 0) throw new InvalidDataException("Unknown effect: " + l.Effect);
        // Game health and Temperature share this field. A temperature needs a sensor.
        if (l.Effect == "sensor" && (l.Source is "" or "health")) l.Source = "cpu";
        // An effect that needs colors but has none would be black.
        if (l.Colors.Count == 0) l.Colors = [.. Effects.All[Effects.IndexOf(l.Effect)].Colors];
        if (l.Colors.Count > 12) throw new InvalidDataException("Use up to 12 colors.");
        foreach (var c in l.Colors) _ = Rgb.Parse(c);
        Range(l.Speed, 0, 3, "Speed"); Range(l.Brightness, 0, 1, "Brightness"); Range(l.Scale, .1, 10, "Size"); Range(l.Opacity, 0, 1, "Opacity");
        Range(l.MaskStart, 0, 1, "Start"); Range(l.MaskEnd, 0, 1, "End"); Range(l.Low, -1e9, 1e9, "Low"); Range(l.High, -1e9, 1e9, "High");
    }
    public static void Validate(FanPolicy f)
    {
        Range(f.ManualDuty, 0, 100, "Fan speed"); Range(f.Minimum, 0, 100, "Minimum"); Range(f.StartDuty, 0, 100, "Start speed");
        Range(f.Hysteresis, 0, 50, "Hysteresis"); Range(f.RisePerSecond, .1, 100, "Rise"); Range(f.FallPerSecond, .1, 100, "Fall");
        foreach (var source in f.Sources) _ = CoolingEngine.Interpolate(source.Points, 50);
    }
    public static Scene ImportScene(string json)
    {
        if (json.Length > 4_000_000) throw new InvalidDataException("That file is too large to be a scene.");
        var s = JsonSerializer.Deserialize<Scene>(json, Json.Ui) ?? throw new InvalidDataException("That file is empty.");
        Validate(s);
        s.Id = Layer.NewId();
        foreach (var l in s.Layers.Concat(s.Own.Values)) l.Id = Layer.NewId();
        return s;
    }
}
public static class Presets
{
    static Scene Of(string name, params Layer[] layers) => new() { Name = name, Layers = [.. layers] };
    static Layer L(string effect, double speed, params string[] colors) => new() { Effect = effect, Speed = speed, Colors = [.. colors], Span = Effects.All[Effects.IndexOf(effect)].Uses.Contains("span") };
    public static List<Scene> Make() =>
    [
        Of("Ember", L("fire", .6, "#3A0500", "#FF3B00", "#FFB01F", "#FFF1C2")),
        Of("Northern lights", L("aurora", .35, "#1BFFA1", "#19A7FF", "#8B3DFF")),
        Of("Deep sea", L("ripple", .3, "#1FE0FF", "#0B2A66")),
        Of("Sunset drive", L("wave", .25, "#FF2D55", "#FF7A1F", "#FFC21F", "#7A1FFF")),
        Of("Stargazer", L("solid", 0, "#050A1E"), new Layer { Effect = "sparkle", Speed = .4, Colors = ["#FFFFFF", "#8FC7FF"], Blend = BlendMode.Screen, Span = true }),
        Of("Full rainbow", L("rainbow", .35)),
        Of("Storm", L("lightning", .5, "#DCE9FF", "#0A1230")),
        Of("Cool or hot", new Layer { Effect = "sensor", Colors = ["#1F8BFF", "#2BE58A", "#FFC21F", "#FF2D1F"], Source = "cpu" }),
        Of("Party", L("music", 0, "#FF2D55", "#FFB01F", "#1FFFA1")),
        Of("Reading light", L("solid", 0, "#FFB46B")),
    ];
}
