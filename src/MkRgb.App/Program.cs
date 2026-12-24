using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.App;

static class Program
{
    public static string Version { get; } = typeof(Program).Assembly.GetName().Version!.ToString(3);
    /// <summary>The project page. Updates are looked up here and nowhere else.</summary>
    public const string Repository = "MKonline08/mk-rgb";
    public static Icon Icon { get; } = new(typeof(Program).Assembly.GetManifestResourceStream("mk-rgb.ico")!, 32, 32);

    /// <summary>
    /// --background starts in the tray. For development: --data folder, --simulate (made-up lights, no hardware writes),
    /// --new (its motherboard is not set up yet), --dev port (interface in a browser instead of a window).
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        string? After(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (After("--data") is { } data) Paths.UserData = Path.GetFullPath(data);
        // A copy with its own data folder is separate from the installed app.
        var own = After("--data") is null ? "" : "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Paths.UserData.ToLowerInvariant())))[..12];
        using var open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\MkRgb.Open.v2" + own);
        using var single = new Mutex(false, @"Local\MkRgb.Desktop.v1" + own);
        bool first;
        try { first = single.WaitOne(0); } catch (AbandonedMutexException) { first = true; }
        if (!first) { open.Set(); return 0; }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject as Exception);

        Studio made;
        try
        {
            made = new Studio(args.Contains("--simulate") ? new SimulatedRgb(Simulated(args.Contains("--new") ? 0 : 1, args.Contains("--everything"))) : null, After("--cooler")) { StartupCommand = own.Length > 0 ? null : $"\"{Environment.ProcessPath}\"" };
            made.Start();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Better not to start than to start fresh and write over everything.
            Log(e);
            MessageBox.Show($"MK RGB can't open its own files, so it did not start. Nothing was changed.\n\n{e.Message}", "MK RGB");
            return 1;
        }
        using var studio = made;
        if (After("--dev") is { } port) { using var dev = new DevHost(studio, int.Parse(port)); Application.Run(); }
        else Application.Run(new Tray(studio, open, !args.Contains("--background")));
        single.ReleaseMutex();
        return 0;
    }
    static string? logged;
    public static void Log(Exception? e)
    {
        // The same error can come back with every picture.
        if (e?.ToString() is not { } text || Interlocked.Exchange(ref logged, text) == text) return;
        try { Directory.CreateDirectory(Paths.UserData); File.WriteAllText(Path.Combine(Paths.UserData, "last-error.txt"), $"MK RGB {Version}, {DateTime.Now}\n{text}"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
    static List<Device> Simulated(int set, bool everything = false)
    {
        static Device Make(int type, string name, params (string Name, int Count, bool Resizable)[] zones)
        {
            var start = 0;
            var list = zones.Select((z, i) => { var made = new Zone(i.ToString(), z.Name, start, z.Count, z.Resizable, 0, z.Resizable ? 120 : z.Count); start += z.Count; return made; }).ToList();
            return new("simulated:" + name, name, "Simulated", Capability.Rgb | Capability.Virtual, start, list, "", false, type);
        }
        List<Device> more = everything ? [Make(3, "Cooler", ("Pump Ring", 24, false), ("Fan 1", 8, false), ("Fan 2", 8, false), ("Fan 3", 8, false)), Make(5, "Keyboard", ("Keys", 104, false)), Make(7, "Mouse pad", ("Edge", 15, false)), Make(8, "Headset", ("Cups", 2, false)), Make(12, "Speakers", ("Ring", 12, false)), Make(16, "Microphone", ("Ring", 6, false)), Make(18, "Keypad", ("Keys", 16, false)), Make(4, "Light strip", ("Strip", 30, false))] : [];
        return [Make(2, "Graphics card", ("Logo", 4, false)), Make(0, "Motherboard", ("Aura", 1, false), ("Header 1", 16 * set, true), ("Header 2", 12 * set, true), ("Header 3", 8 * set, true)), Make(6, "Mouse", ("Mouse", 10, false)), Make(1, "Memory 1", ("DRAM", 8, false)), Make(1, "Memory 2", ("DRAM", 8, false)), .. more];
    }
}
