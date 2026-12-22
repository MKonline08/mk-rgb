using System.Runtime.InteropServices;

namespace MkRgb.App;

/// <summary>Keyboard shortcuts that work in every program.</summary>
public sealed class Shortcuts : NativeWindow, IDisposable
{
    public static readonly string[] Names = ["next", "toggle", "brighter", "dimmer"];
    readonly Action<string> pressed;
    public Shortcuts(Action<string> pressed) { this.pressed = pressed; CreateHandle(new() { Parent = -3 }); }

    /// <summary>Reads "Ctrl+Alt+M". Null when it isn't a usable shortcut: a normal key needs Ctrl, Alt or Win.</summary>
    public static (uint Modifiers, uint Key)? Parse(string text)
    {
        uint modifiers = 0, key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var m = part.ToUpperInvariant() switch { "ALT" => 1u, "CTRL" => 2u, "SHIFT" => 4u, "WIN" => 8u, _ => 0u };
            if (m != 0) { modifiers |= m; continue; }
            if (key != 0) return null;
            if (part.Length == 1 && char.ToUpperInvariant(part[0]) is >= 'A' and <= 'Z' or >= '0' and <= '9') key = char.ToUpperInvariant(part[0]);
            else if (part.Length is 2 or 3 && part[0] is 'F' or 'f' && uint.TryParse(part.AsSpan(1), out var n) && n is >= 1 and <= 24) key = 0x6F + n;
            else key = part.ToUpperInvariant() switch { "LEFT" => 0x25, "UP" => 0x26, "RIGHT" => 0x27, "DOWN" => 0x28, "PAGEUP" => 0x21, "PAGEDOWN" => 0x22, "HOME" => 0x24, "END" => 0x23, "INSERT" => 0x2D, "DELETE" => 0x2E, _ => 0 };
            if (key == 0) return null;
        }
        return key != 0 && (modifiers & 0xB) != 0 || key is >= 0x70 and <= 0x87 ? (modifiers, key) : null;
    }
    /// <summary>Uses these shortcuts and returns the names of those another program already has.</summary>
    public List<string> Use(IReadOnlyDictionary<string, string> wanted)
    {
        List<string> taken = [];
        for (var i = 0; i < Names.Length; i++)
        {
            UnregisterHotKey(Handle, i + 1);
            if (Parse(wanted.GetValueOrDefault(Names[i], "")) is not { } s) continue;
            var repeats = Names[i] is "brighter" or "dimmer";
            if (!RegisterHotKey(Handle, i + 1, s.Modifiers | (repeats ? 0 : 0x4000u), s.Key)) taken.Add(Names[i]);
        }
        return taken;
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && (int)m.WParam is >= 1 and var id && id <= Names.Length) pressed(Names[id - 1]);
        base.WndProc(ref m);
    }
    public void Dispose() { Use(new Dictionary<string, string>()); DestroyHandle(); }
    [DllImport("user32")] static extern bool RegisterHotKey(nint w, int id, uint modifiers, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(nint w, int id);
}
