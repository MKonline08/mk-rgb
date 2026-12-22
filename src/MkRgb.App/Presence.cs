using System.Runtime.InteropServices;

namespace MkRgb.App;

/// <summary>Tells whether someone is using the PC. Only the time of the last input is read, never what was typed.</summary>
static class Presence
{
    public static double IdleSeconds()
    {
        var info = new Info { Size = 8 };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.Time) / 1000d : 0;
    }
    /// <summary>A game or a full screen video: you may be watching or using a controller.</summary>
    public static bool FullScreen() => SHQueryUserNotificationState(out var state) == 0 && state is 2 or 3 or 4;
    struct Info { public uint Size, Time; }
    [DllImport("user32")] static extern bool GetLastInputInfo(ref Info info);
    [DllImport("shell32")] static extern int SHQueryUserNotificationState(out int state);
}
