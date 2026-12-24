using MkRgb.Core;

namespace MkRgb.Hardware;

/// <summary>Anything that can list RGB devices and accept frames: OpenRGB, or the simulator used by tests.</summary>
public interface IRgbHub : IAsyncDisposable
{
    bool NeedsDiscovery { get; }
    Task<List<Device>> DiscoverAsync(CancellationToken token);
    /// <summary>Looks at the hardware again, for something that was plugged in just now. False when that is not needed.</summary>
    Task<bool> SearchAsync(CancellationToken token);
    Task ResizeAsync(string id, int zone, int count, CancellationToken token);
    void Write(string id, ReadOnlySpan<byte> rgb);
}
/// <summary>Devices that exist only in memory. Never used unless asked for.</summary>
public sealed class SimulatedRgb(List<Device> devices) : IRgbHub
{
    public Dictionary<string, byte[]> Last { get; } = [];
    public int Writes;
    public Action<string>? Written { get; init; }
    public bool NeedsDiscovery { get; set; } = true;
    public Task<List<Device>> DiscoverAsync(CancellationToken token) { NeedsDiscovery = false; return Task.FromResult(devices.ToList()); }
    public Task<bool> SearchAsync(CancellationToken token) => Task.FromResult(false);
    public Task ResizeAsync(string id, int zone, int count, CancellationToken token)
    {
        var i = devices.FindIndex(d => d.Id == id);
        var start = 0;
        var zones = devices[i].Zones.Select(z => { var n = z.Id == zone.ToString() ? count : z.Count; var made = z with { Start = start, Count = n }; start += n; return made; }).ToList();
        devices[i] = devices[i] with { Zones = zones, LedCount = start };
        return Task.CompletedTask;
    }
    public void Write(string id, ReadOnlySpan<byte> rgb)
    {
        if (devices.First(d => d.Id == id).LedCount * 3 != rgb.Length) throw new InvalidDataException("LED frame size does not match the device.");
        lock (Last) Last[id] = rgb.ToArray();
        Interlocked.Increment(ref Writes);
        Written?.Invoke(id);
    }
    public ValueTask DisposeAsync() => default;
}

public static class RgbSetup
{
    public static bool NeedsSetup(string device, Zone zone, Dictionary<string, Dictionary<string, int>> saved) =>
        zone.Resizable && zone.Count == 0 && !(saved.TryGetValue(device, out var counts) && counts.TryGetValue(zone.Id, out var count) && count == 0);
    /// <summary>Re-applies saved header sizes. A header that fails is reported in <paramref name="problems"/> instead of aborting discovery.</summary>
    public static async Task<List<Device>> RestoreAsync(IRgbHub controller, Dictionary<string, Dictionary<string, int>> saved, CancellationToken token, List<string>? problems = null)
    {
        var devices = await controller.DiscoverAsync(token);
        foreach (var device in saved)
            foreach (var setting in device.Value)
            {
                var zone = devices.FirstOrDefault(d => d.Id == device.Key)?.Zones.FirstOrDefault(z => z.Id == setting.Key);
                // Keep saved disconnected hardware; never apply old values to a different controller or fixed zone.
                if (zone is null || !zone.Resizable || zone.Count == setting.Value || setting.Value < zone.Minimum || setting.Value > Math.Min(10000, zone.Maximum)) continue;
                var name = devices.First(d => d.Id == device.Key).Name + " / " + zone.Name;
                try
                {
                    await controller.ResizeAsync(device.Key, int.Parse(setting.Key), setting.Value, token);
                }
                catch (Exception e) when (e is InvalidDataException or IOException)
                {
                    problems?.Add($"{name}: saved LED count could not be restored ({e.Message}).");
                }
                devices = await controller.DiscoverAsync(token);
                if (devices.FirstOrDefault(d => d.Id == device.Key)?.Zones.FirstOrDefault(z => z.Id == setting.Key)?.Count != setting.Value)
                    problems?.Add($"{name}: the controller did not keep the saved LED count. Set it up again in Devices.");
            }
        return devices;
    }
}
