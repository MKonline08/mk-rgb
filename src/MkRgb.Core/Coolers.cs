using System.Text.RegularExpressions;

namespace MkRgb.Core;

/// <summary>
/// The coolers MK RGB can recognize, by USB number first and by the name in OpenRGB second.
/// A cooler on an ordinary fan or light header says nothing about itself, so the 3D view draws a plain one.
/// </summary>
public static partial class Coolers
{
    static readonly CoolerScreen Lcd480 = new(480, 480, true), Lcd640 = new(640, 640, true), Panel = new(320, 240, false), Curved = new(2240, 1080, false);
    static Cooler Liquid(string id, string name, CoolerScreen? screen = null, string? driver = null) => new(id, name, true, driver is null ? screen : screen! with { Driver = driver });
    static Cooler Air(string id, string name, CoolerScreen? screen = null) => new(id, name, false, screen);

    /// <summary>A driver is only named where working code or notes about the screen exist, and where showing pictures stores nothing in the cooler.</summary>
    public static readonly Cooler[] All =
    [
        // The screen of a Corsair cooler is a device of its own, apart from the pump.
        Liquid("1B1C:0C39", "Corsair iCUE Elite LCD", Lcd480, "corsair"),
        Liquid("1B1C:0C33", "Corsair Elite LCD", Lcd480, "corsair"),
        Liquid("1B1C:0C4E", "Corsair iCUE Link LCD", Lcd480, "corsair-link"),
        Liquid("1B1C:0C43", "Corsair XD5 Elite LCD", Lcd480, "corsair-link"),
        Liquid("1B1C:0C42", "Corsair XC7 Elite LCD", Lcd480, "corsair"),
        Liquid("1B1C:0C57", "Corsair Nautilus RS LCD", Lcd480, "corsair"),
        Liquid("1B1C:0C55", "Corsair Nautilus RS LCD", Lcd480, "corsair"),

        Liquid("0B05:1AA2", "ASUS ROG Ryujin III", Panel, "ryujin3"),
        Liquid("0B05:1ADA", "ASUS ROG Ryujin III", Panel, "ryujin3"),
        Liquid("0B05:1ADE", "ASUS ROG Ryujin III EVA", Panel, "ryujin3"),
        Liquid("0B05:1988", "ASUS ROG Ryujin II", Panel, "ryujin2"),
        Liquid("0B05:1BCB", "ASUS ROG Ryujin III Extreme", new(640, 480, false)),
        Liquid("0B05:18AE", "ASUS ROG Ryujin", new(160, 128, false)),
        Liquid("0B05:1887", "ASUS ROG Ryuo", new(160, 128, false)),
        Liquid("0B05:1C76", "ASUS ROG Ryuo IV", Curved),
        Liquid("0B05:1C75", "ASUS ROG Ryuo IV", Curved),
        Liquid("0B05:1E2C", "ASUS ROG Ryujin Edition 20", Curved),
        Liquid("0B05:1B29", "ASUS ROG Strix LC III"),

        Liquid("1E71:3012", "NZXT Kraken Elite", Lcd640, "kraken-elite-2024"),
        Liquid("1E71:300C", "NZXT Kraken Elite", Lcd640, "kraken-elite-2023"),
        Liquid("1E71:3014", "NZXT Kraken Plus", new(240, 240, false), "kraken-plus"),
        Liquid("1E71:300E", "NZXT Kraken", new(240, 240, false), "kraken-2023"),
        Liquid("1E71:3008", "NZXT Kraken Z", new(320, 320, true)),
        Liquid("1E71:2007", "NZXT Kraken X"),
        Liquid("1E71:2014", "NZXT Kraken X"),
        Liquid("1E71:170E", "NZXT Kraken X"),
        Liquid("1E71:1715", "NZXT Kraken M22"),

        // One number for many models. The screen tells its size once it is asked.
        Liquid("0416:5302", "Thermalright", Lcd480 with { Round = false }, "thermalright-hid"),
        Liquid("87AD:70DB", "Thermalright", Lcd480 with { Round = false }, "thermalright-usb"),
        Liquid("0416:5408", "Thermalright Trofeo", new(1920, 462, false)),
        Liquid("0416:5409", "Thermalright Trofeo", new(1920, 462, false)),

        Liquid("0416:7391", "Lian Li Galahad II LCD", Lcd480),
        Liquid("0416:7395", "Lian Li Galahad II Vision", Lcd480),
        Liquid("0416:7398", "Lian Li HydroShift LCD", Lcd480),
        Liquid("0416:7399", "Lian Li HydroShift LCD", Lcd480),
        Liquid("0416:739A", "Lian Li HydroShift LCD", Lcd480),
        Liquid("1CBE:A021", "Lian Li HydroShift II", Lcd480),
        Liquid("1CBE:A034", "Lian Li HydroShift II", Lcd480 with { Round = false }),
        Liquid("1CBE:A068", "Lian Li HydroShift II"),
        Liquid("0416:7371", "Lian Li Galahad II"),
        Liquid("0416:7373", "Lian Li Galahad II"),

        Liquid("0DB0:B130", "MSI MPG CoreLiquid K360", Panel),
        Liquid("0DB0:9BA6", "MSI MEG CoreLiquid S360", Panel),
        Liquid("0DB0:75B6", "MSI MEG CoreLiquid S280", Panel),
        Liquid("33C3:0E02", "MSI MPG CoreLiquid P13", Lcd480),
        Liquid("1044:7A4D", "Gigabyte Waterforce X", new(320, 320, true)),
        Liquid("0414:7A5E", "Gigabyte Waterforce X II", new(320, 320, false)),
        Liquid("391A:1021", "TRYX Panorama", Curved),
        Liquid("0C70:F00E", "Aquacomputer D5 Next"),

        // These show numbers instead of pictures.
        Liquid("3633:0006", "DeepCool LS Digital"),
        Liquid("3633:0009", "DeepCool Mystique", new(640, 480, false)),
        Liquid("3633:000A", "DeepCool LD"),
        Liquid("3633:000C", "DeepCool LP"),
        Liquid("3633:000D", "DeepCool LQ"),
        .. new[] { 0x01, 0x02, 0x03, 0x04, 0x08, 0x0F, 0x10, 0x11, 0x12, 0x1F, 0x29, 0x2A, 0x2B, 0x2C }.Select(n => Air($"3633:{n:X4}", "DeepCool Digital")),
        Air("2516:0051", "AMD Wraith Prism"),
        Air("1044:7A42", "Gigabyte Aorus ATC800"),
    ];
    static readonly Dictionary<string, Cooler> byId = All.ToDictionary(c => c.Id);

    /// <summary>Devices from makers of coolers that are not in the list. In a bug report they tell what is missing here. The numbers are the same for everybody who has that model.</summary>
    public static string[] Unknown(IEnumerable<string> usb) { var makers = All.Select(c => c.Id[..4]).ToHashSet(); return [.. usb.Where(x => x.Length == 9 && makers.Contains(x[..4]) && !byId.ContainsKey(x)).Take(12)]; }
    /// <summary>Finds the cooler, or null. One whose screen can be controlled goes before the others.</summary>
    public static Cooler? Find(IEnumerable<string> usb, IEnumerable<Device> lights)
    {
        var found = usb.Select(byId.GetValueOrDefault).OfType<Cooler>().ToList();
        if (found.Count > 0) return found.OrderBy(c => c.Screen?.Driver != null ? 0 : c.Screen != null ? 1 : 2).First();
        // A headset is called Kraken too, and a graphics card Waterforce.
        foreach (var d in lights.Where(d => d.Type is not (2 or 5 or 6 or 7 or 8)))
        {
            if (LiquidName().IsMatch(d.Name)) return new("", Short(d.Name), true);
            if (AirName().IsMatch(d.Name)) return new("", Short(d.Name), false);
            // This box only comes with their liquid coolers. The XT one is sold by itself.
            if (d.Name.EndsWith("Commander Core", StringComparison.OrdinalIgnoreCase)) return new("", "Corsair", true);
            if (d.Type == 3 && d.Zones.Any(z => z.Name.Contains("pump", StringComparison.OrdinalIgnoreCase))) return new("", Short(d.Name), true);
        }
        return null;
    }
    /// <summary>A name that fits on the radiator.</summary>
    static string Short(string name) => Extra().Replace(name, "").Trim() is { Length: > 0 } s ? s : name;

    [GeneratedRegex(@"ROG (Ryujin|Ryuo|Strix LC)|NZXT Kraken|Corsair Hydro|\bH(60|80|100|110|115|150|170)i\b|iCUE LINK (Cooler Pump|TITAN|X[CD]\d)|\bGA II\b|Galahad|HydroShift|Aorus Waterforce X|CoreLiquid|EK Loop|D5 Next|(liquid|water) ?cool(er|ing)|\bAIO\b", RegexOptions.IgnoreCase)] private static partial Regex LiquidName();
    [GeneratedRegex(@"Wraith|ATC800|H7 Quad Lumi", RegexOptions.IgnoreCase)] private static partial Regex AirName();
    [GeneratedRegex(@"\s*\b(AIO|Series|A?RGB|Hydro)\b", RegexOptions.IgnoreCase)] private static partial Regex Extra();
}
