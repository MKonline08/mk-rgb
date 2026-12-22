using System.Reflection;
using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;

namespace MkRgb.Hardware;

/// <summary>
/// Reads a graphics card cheaply. A few readings make the driver work for 15 ms or wait for 31 ms each: the share of
/// the power limit, the PCIe speed and the load of every single engine. Those are read every few seconds;
/// temperatures, clocks, fans, load, memory and power are still read every time.
/// LibreHardwareMonitor has no switch for this, so its private fields are hidden during a quick read.
/// If a later version names them differently, every read is simply a full one.
/// </summary>
public sealed class GpuReader
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly IHardware card;
    readonly List<(FieldInfo Field, object? Real, object? Nothing)> costly = [];
    readonly ISensor? power;
    readonly nint device;
    long fullAt = long.MinValue / 2;
    public bool CanSkip => costly.Count > 0;

    GpuReader(IHardware card)
    {
        this.card = card;
        var type = card.GetType();
        void Hide(string name, Func<FieldInfo, object?> nothing)
        {
            if (type.GetField(name, Hidden) is { } f && f.GetValue(card) is { } real) costly.Add((f, real, nothing(f)));
        }
        Hide("_d3dDeviceId", _ => null);
        if (card.HardwareType != HardwareType.GpuNvidia) return;
        Hide("_powers", f => Array.CreateInstance(f.FieldType.GetElementType()!, 0));
        // Without this handle the PCIe readings are skipped, and the power reading too, so that one is read here.
        power = card.Sensors.FirstOrDefault(s => s is { SensorType: SensorType.Power, Name: "GPU Package" });
        if (power != null && type.GetField("_nvmlDevice", Hidden)?.GetValue(card) is { } handle && Find(handle) is { } found && Watts(found) != null)
        {
            device = found;
            Hide("_nvmlDevice", _ => null);
        }
    }
    public static GpuReader? For(IHardware h) => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel ? new(h) : null;

    public void Update(TimeSpan full)
    {
        var now = Environment.TickCount64;
        if (costly.Count == 0 || now - fullAt >= full.TotalMilliseconds - 100) { fullAt = now; card.Update(); return; }
        try
        {
            foreach (var (field, _, nothing) in costly) field.SetValue(card, nothing);
            card.Update();
        }
        finally { foreach (var (field, real, _) in costly) field.SetValue(card, real); }
    }
    /// <summary>The newest value of a sensor. Only the power reading differs from what the library holds.</summary>
    public float? Value(ISensor s) => device != 0 && ReferenceEquals(s, power) ? Watts(device) ?? s.Value : s.Value;

    static nint? Find(object handle) => handle.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is [var only] && only.GetValue(handle) is nint p && p != 0 ? p : null;
    static float? Watts(nint device)
    {
        try { return nvmlDeviceGetPowerUsage(device, out var milliwatts) == 0 ? milliwatts / 1000f : null; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }
    [DllImport("nvml"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int nvmlDeviceGetPowerUsage(nint device, out uint milliwatts);
}
