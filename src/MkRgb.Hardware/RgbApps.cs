using System.ComponentModel;
using System.Diagnostics;

namespace MkRgb.Hardware;

/// <summary>Another program that controls lights. Cools means it can also run fans or a pump.</summary>
public sealed record RgbApp(string Id, string Name, bool Cools, params string[] Processes);

/// <summary>
/// Finds and closes other lighting apps, because two of them can't control the same lights.
/// Only the apps themselves are closed. Windows services and pure fan tools are always left alone.
/// </summary>
public static class RgbApps
{
    public static IReadOnlyList<RgbApp> All { get; } =
    [
        new("signalrgb", "SignalRGB", false, "SignalRgb", "SignalRgbLauncher"),
        new("armoury", "ASUS Armoury Crate", false, "ArmouryCrate"),
        new("aura", "ASUS Aura", false, "Aura"),
        new("razer", "Razer Synapse", false, "Razer Synapse 3", "Razer Synapse", "RazerAppEngine"),
        new("logitech", "Logitech G HUB", false, "lghub", "lghub_agent", "lghub_system_tray"),
        new("steelseries", "SteelSeries GG", false, "SteelSeriesGG", "SteelSeriesGGClient", "SteelSeriesEngine"),
        new("hyperx", "HyperX NGENUITY", false, "NGENUITY2", "HyperX NGENUITY"),
        new("fusion", "Gigabyte RGB Fusion", false, "RGBFusion"),
        new("polychrome", "ASRock Polychrome", false, "AsrPolychromeRGB"),
        new("icue", "Corsair iCUE", true, "iCUE"),
        new("nzxt", "NZXT CAM", true, "NZXT CAM"),
        new("msi", "MSI Center", true, "MSI Center", "MysticLight", "DragonCenter"),
        new("lianli", "Lian Li L-Connect", true, "L-Connect 3", "L-Connect"),
        new("thermaltake", "Thermaltake TT RGB Plus", true, "TT RGB Plus"),
        new("coolermaster", "Cooler Master MasterPlus", true, "MasterPlus", "MasterPlusApp"),
    ];
    /// <summary>Closing these could stop a pump or fans from being controlled, so that has to be chosen.</summary>
    public static IEnumerable<string> KeptAtFirst => All.Where(a => a.Cools).Select(a => a.Id);

    /// <summary>The apps that are open now.</summary>
    public static List<RgbApp> Open(IEnumerable<RgbApp>? among = null)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses()) using (p) try { names.Add(p.ProcessName); } catch (InvalidOperationException) { }
        return [.. (among ?? All).Where(a => a.Processes.Any(names.Contains))];
    }
    /// <summary>Asks each app to close, and ends it when it doesn't within the patience. Returns what closed and what is still open.</summary>
    public static async Task<(List<string> Closed, List<string> Stuck)> CloseAsync(IEnumerable<RgbApp> apps, TimeSpan patience, CancellationToken token)
    {
        List<RgbApp> open = Open(apps);
        if (open.Count == 0) return ([], []);
        // Only this person's own programs, never those of someone else who is signed in.
        using var self = Process.GetCurrentProcess();
        var mine = Process.GetProcesses().Where(p => { try { return p.SessionId == self.SessionId && open.Any(a => a.Processes.Contains(p.ProcessName, StringComparer.OrdinalIgnoreCase)); } catch (InvalidOperationException) { return false; } }).ToList();
        try
        {
            var asked = false;
            foreach (var p in mine) try { asked |= p.CloseMainWindow(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
            // Most of these only hide next to the clock when their window closes, and some have no window at all.
            for (var until = Environment.TickCount64 + (asked ? patience.TotalMilliseconds : 0); Environment.TickCount64 < until && mine.Any(Running);) await Task.Delay(100, token);
            foreach (var p in mine.Where(Running)) try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
        }
        finally { foreach (var p in mine) p.Dispose(); }
        // On a busy PC, Windows still lists a program for a moment after it ended.
        var left = Open(open);
        for (var until = Environment.TickCount64 + 5000; Environment.TickCount64 < until && left.Count > 0; left = Open(open)) await Task.Delay(100, token);
        return ([.. open.Except(left).Select(a => a.Name)], [.. left.Select(a => a.Name)]);
    }
    static bool Running(Process p) { try { return !p.HasExited; } catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return Process.GetProcesses().Any(x => { using (x) return x.Id == p.Id; }); } }
}
