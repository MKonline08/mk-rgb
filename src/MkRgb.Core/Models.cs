using System.Text.Json;
using System.Text.Json.Serialization;

namespace MkRgb.Core;

// ---- Hardware contract. Shared with the hardware service over the named pipe, so names stay stable. ----
[Flags] public enum Capability { None = 0, Monitor = 1, Rgb = 2, Fan = 4, Virtual = 8 }
public enum SensorKind { Temperature, Load, Clock, Power, Voltage, Fan, Control, Other }
public enum MixMode { Maximum, Average }
public enum TriggerKind { Application, Schedule, Temperature, Battery, AcPower, Event }

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    public static Rgb Parse(string value)
    {
        var s = (value ?? "").Trim().TrimStart('#');
        return s.Length == 6 && int.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out var n)
            ? new((byte)(n >> 16), (byte)(n >> 8), (byte)n) : throw new FormatException("Use a six-digit color such as #FF7A00.");
    }
}
public record Zone(string Id, string Name, int Start, int Count, bool Resizable = false, int Minimum = 0, int Maximum = 10000);
/// <param name="Type">OpenRGB device type number (0 motherboard, 1 memory, 2 graphics card, 5 keyboard, 6 mouse…).</param>
public record Device(string Id, string Name, string Vendor, Capability Capabilities, int LedCount, List<Zone> Zones, string Status = "", bool Verified = false, int Type = -1);
public record SensorSample(string Id, string Name, SensorKind Kind, double? Value, string Unit, DateTimeOffset At, string DeviceId)
{
    public bool IsFresh(DateTimeOffset now) => Value is { } v && double.IsFinite(v) && now >= At && now - At < TimeSpan.FromSeconds(5);
}
public record FanChannel(string Id, string Name, string DeviceId, double Min, double Max, bool Writable, bool CanRestore, bool Pump, string Evidence, string? RpmSensorId = null);
public record HardwareSnapshot(List<Device> Devices, List<SensorSample> Sensors, List<FanChannel> Fans, List<string> Warnings, DateTimeOffset At);
/// <summary>Readings only, for clients that already know the sensor list identified by <paramref name="Catalog"/>.</summary>
public record SensorValues(string Catalog, float[] Values, List<string> Warnings, DateTimeOffset At);
public record CurvePoint(double Temperature, double Duty);
public record CurveSource
{
    public string SensorId { get; set; } = "";
    public List<CurvePoint> Points { get; set; } = [new(30, 30), new(50, 40), new(70, 70), new(85, 100)];
}
public record FanPolicy
{
    public string ChannelId { get; set; } = "";
    public bool Enabled { get; set; }
    public bool Manual { get; set; }
    public double ManualDuty { get; set; } = 60;
    public List<CurveSource> Sources { get; set; } = [new()];
    public MixMode Mix { get; set; }
    public bool MixTemperatures { get; set; }
    public double Minimum { get; set; } = 30;
    public double StartDuty { get; set; } = 40;
    public double RisePerSecond { get; set; } = 20;
    public double FallPerSecond { get; set; } = 5;
    public double Hysteresis { get; set; } = 2;
    public bool AllowStop { get; set; }
    public bool Calibrated { get; set; }
    public bool Pump { get; set; }
}
public record RpcRequest(string Method, string Payload = "", int Version = 1);
public record RpcResponse(bool Success, string Payload, string? Error = null, int Version = 1);
public record CalibrationRequest(string ChannelId, string RpmSensorId, string TemperatureSensorId, bool IsPump, bool Confirmed, bool TestStop = false);
public record CalibrationResult(string ChannelId, double Minimum, double StartDuty, bool CanStop, DateTimeOffset At, string RpmSensorId, string TemperatureSensorId, bool Pump);
public record ExtensionManifest(string Id, string Name, string Version, string Assembly, List<string> Capabilities, string Author, string License);
public interface ISensorProvider { HardwareSnapshot Read(); }
public interface IFanController { void SetDuty(string id, double duty); void Restore(string id); }
public interface IFanWatchdog { void ArmFallback(string id, TimeSpan timeout, double duty); }

// ---- Lighting ----
public enum BlendMode { Normal, Add, Multiply, Screen }
/// <summary>One effect. A scene stacks these from bottom to top.</summary>
public record Layer
{
    public string Id { get; set; } = NewId();
    public string Effect { get; set; } = "wave";
    public List<string> Colors { get; set; } = ["#FF2D1F", "#FF9A1F"];
    public double Speed { get; set; } = 0.4;
    public double Brightness { get; set; } = 1;
    /// <summary>How many times the pattern repeats.</summary>
    public double Scale { get; set; } = 1;
    public bool Reverse { get; set; }
    /// <summary>True runs the effect across the whole PC; false repeats it on every device.</summary>
    public bool Span { get; set; }
    public string Source { get; set; } = "";
    public double Low { get; set; } = 30;
    public double High { get; set; } = 80;
    public BlendMode Blend { get; set; }
    public double Opacity { get; set; } = 1;
    public double MaskStart { get; set; }
    public double MaskEnd { get; set; } = 1;
    public bool Hidden { get; set; }
    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}
public record Scene
{
    public string Id { get; set; } = Layer.NewId();
    public string Name { get; set; } = "My lights";
    public List<Layer> Layers { get; set; } = [new()];
    /// <summary>Devices with their own effect instead of the scene's.</summary>
    public Dictionary<string, Layer> Own { get; set; } = [];
    /// <summary>Hand painted LEDs: device, LED number, color.</summary>
    public Dictionary<string, Dictionary<int, string>> Paint { get; set; } = [];
}
public record DeviceSetup
{
    public string? Name { get; set; }
    public string ColorOrder { get; set; } = "RGB";
    public bool Off { get; set; }
    public int Position { get; set; } = 1000;
    /// <summary>LED counts for resizable headers. 0 means nothing is plugged in.</summary>
    public Dictionary<string, int> Zones { get; set; } = [];
    /// <summary>Fans plugged into a header, so the 3D view can draw them.</summary>
    public Dictionary<string, int> Fans { get; set; } = [];
}
/// <summary>What one cooler's screen shows.</summary>
public record ScreenSetup
{
    /// <summary>Empty leaves the screen to the cooler, so MK RGB sends it nothing.</summary>
    public string Look { get; set; } = "";
    /// <summary>Empty uses the colors the look comes with.</summary>
    public List<string> Colors { get; set; } = [];
    /// <summary>Follows the colors of the current scene instead.</summary>
    public bool Match { get; set; }
    public double Speed { get; set; } = .5;
    public double Brightness { get; set; } = 1;
    /// <summary>For a cooler that is mounted turned: 0, 90, 180 or 270 degrees.</summary>
    public int Turn { get; set; }
    /// <summary>Your own picture or GIF, as a file name in the app's own folder.</summary>
    public string Picture { get; set; } = "";
    /// <summary>The number of a screen you made yourself, for the look "own".</summary>
    public string Design { get; set; } = "";
}
public record AutomationRule
{
    public string Id { get; set; } = Layer.NewId();
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public TriggerKind Trigger { get; set; }
    public string Source { get; set; } = "";
    public double Threshold { get; set; } = 70;
    public string Start { get; set; } = "18:00";
    public string End { get; set; } = "23:00";
    /// <summary>Scene to switch to, or "off" to turn the lights off.</summary>
    public string SceneId { get; set; } = "";
}
public record AlertRule
{
    public string SensorId { get; set; } = "";
    public double? Above { get; set; } = 85;
    public double? Below { get; set; }
    public bool Enabled { get; set; } = true;
}
public record AppSettings
{
    public int Version { get; set; } = 2;
    public string SceneId { get; set; } = "";
    public List<Scene> Scenes { get; set; } = [];
    public Dictionary<string, DeviceSetup> Devices { get; set; } = [];
    /// <summary>Cooler screens by their USB number.</summary>
    public Dictionary<string, ScreenSetup> Screens { get; set; } = [];
    /// <summary>The screens you made yourself.</summary>
    public List<ScreenDesign> Designs { get; set; } = [];
    /// <summary>For the 3D view, when the cooler can't be recognized.</summary>
    public bool LiquidCooler { get; set; }
    public bool LightsOn { get; set; } = true;
    public double Brightness { get; set; } = 1;
    public int Fps { get; set; } = 60;
    public List<AutomationRule> Rules { get; set; } = [];
    public List<AlertRule> Alerts { get; set; } = [];
    public Dictionary<string, string> SensorNames { get; set; } = [];
    public List<string> Pinned { get; set; } = [];
    public List<string> RecentColors { get; set; } = [];
    public List<FanPolicy> Fans { get; set; } = [];
    public bool StartWithWindows { get; set; }
    public bool StartInTray { get; set; } = true;
    public bool LightsOffWhenLocked { get; set; }
    /// <summary>Turns the lights off after this many minutes without mouse or keyboard. 0 never does.</summary>
    public int AwayMinutes { get; set; }
    /// <summary>Keyboard shortcuts that work in every program. An empty text turns one off.</summary>
    public Dictionary<string, string> Shortcuts { get; set; } = new() { ["next"] = "Ctrl+Alt+M", ["toggle"] = "Ctrl+Alt+L", ["brighter"] = "", ["dimmer"] = "" };
    public bool CheckUpdates { get; set; }
    /// <summary>Closes other lighting apps when MK RGB starts, except the ones in KeepOpen.</summary>
    public bool CloseOthers { get; set; } = true;
    /// <summary>Ids of apps that are never closed. At first the ones that can also run fans or a pump.</summary>
    public List<string> KeepOpen { get; set; } = ["icue", "nzxt", "msi", "lianli", "thermaltake", "coolermaster"];
    /// <summary>The question what is plugged into the motherboard was shown once.</summary>
    public bool AskedForLights { get; set; }
    /// <summary>Where the window was: left, top, width, height, and 1 when it filled the screen.</summary>
    public int[] Window { get; set; } = [];
    public bool Fahrenheit { get; set; }
    public bool ReducedMotion { get; set; }
    public int RetentionDays { get; set; } = 7;
    public List<string> Playlist { get; set; } = [];
    public int PlaylistMinutes { get; set; } = 10;
    public bool PlaylistOn { get; set; }
    public bool ApiEnabled { get; set; }
    public int ApiPort { get; set; } = 19420;
    public string ApiToken { get; set; } = NewToken();
    public static string NewToken() => Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    public Scene Current => Scenes.FirstOrDefault(s => s.Id == SceneId) ?? Scenes[0];
}
public static class Json
{
    /// <summary>Pipe format, compatible with every service version.</summary>
    public static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, Converters = { new JsonStringEnumConverter() } };
    /// <summary>Reads settings files and what the interface sends. Nothing may be missing or of the wrong kind in those.</summary>
    public static readonly JsonSerializerOptions Ui = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, IgnoreReadOnlyProperties = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, RespectNullableAnnotations = true, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) } };
    /// <summary>Writes those files. Writing is never strict, because then one missing name would keep everything from being saved.</summary>
    public static readonly JsonSerializerOptions File = new(Ui) { WriteIndented = true, RespectNullableAnnotations = false };
    /// <summary>Messages to the interface. Anonymous types only have read-only properties, so those must be kept.</summary>
    public static readonly JsonSerializerOptions Reply = new(File) { WriteIndented = false, IgnoreReadOnlyProperties = false };
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);
    public static T Read<T>(string value) => JsonSerializer.Deserialize<T>(value, Options) ?? throw new InvalidDataException("Empty document.");
    public static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, File), Ui)!;
}
public static class SnapshotExtensions
{
    /// <summary>A short code that changes whenever the list of sensors or fans does.</summary>
    public static string Catalog(this HardwareSnapshot s)
    {
        var hash = new HashCode64();
        foreach (var x in s.Sensors) { hash.Add(x.Id); hash.Add(x.Name); }
        foreach (var x in s.Fans) hash.Add(x.Id);
        return hash.ToString();
    }
    struct HashCode64
    {
        ulong value;
        public void Add(string s) { if (value == 0) value = 14695981039346656037; foreach (var c in s) value = (value ^ c) * 1099511628211; value = (value ^ 0xFFFF) * 1099511628211; }
        public override readonly string ToString() => value.ToString("x16");
    }
}
