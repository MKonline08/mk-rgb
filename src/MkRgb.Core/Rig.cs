using System.Text.RegularExpressions;

namespace MkRgb.Core;

/// <summary>The screen on a cooler, as it is mounted.</summary>
/// <param name="Driver">Which code can draw on it. Null when MK RGB knows the cooler but can't control its screen.</param>
public record CoolerScreen(int Width, int Height, bool Round, string? Driver = null);
/// <param name="Id">USB vendor and product number, or empty when the cooler was not found by USB.</param>
public record Cooler(string Id, string Name, bool Liquid, CoolerScreen? Screen = null);
/// <summary>What the 3D view shows besides the devices with lights. Null means unknown, so it draws a plain part.</summary>
public record Rig(string? Board, string? Card, bool NoCard, int Sticks, Cooler? Cooler)
{
    /// <summary>Reads the parts out of everything the app already knows. <paramref name="usb"/> holds plugged-in devices like "1E71:3012".</summary>
    public static Rig Read(HardwareSnapshot pc, IEnumerable<Device> lights, IEnumerable<string> usb)
    {
        var parts = pc.Devices;
        var cards = parts.Where(d => d.Id.StartsWith("/gpu", StringComparison.Ordinal)).ToList();
        var real = cards.FirstOrDefault(d => !BuiltIn(d));
        // One "dimm" for each stick. Older sensors only know the total.
        var sticks = parts.Count(d => d.Id.StartsWith("/memory/dimm/", StringComparison.Ordinal));
        return new(parts.FirstOrDefault(d => d.Id == "/motherboard")?.Name, real?.Name, cards.Count > 0 && real is null, sticks, Coolers.Find(usb, lights));
    }
    /// <summary>Graphics inside the processor. When in doubt it counts as a card.</summary>
    static bool BuiltIn(Device d) => d.Id.StartsWith("/gpu-intel-integrated", StringComparison.Ordinal)
        || d.Id.StartsWith("/gpu-amd", StringComparison.Ordinal) && Regex.IsMatch(d.Name, @"Radeon ?(\(TM\))? ?(Vega \d+ |\d{3}M )?Graphics$", RegexOptions.IgnoreCase);
}
