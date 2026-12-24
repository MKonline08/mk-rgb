using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.App;

/// <summary>What the engine needs from whoever shows the interface.</summary>
public interface IHost
{
    string? PickSave(string name, string filter);
    void Window(string command);
    void OpenUrl(string url);
}

/// <summary>Everything MK RGB does, without any interface. The window is only a view onto this.</summary>
public sealed class Studio : IDisposable
{
    readonly object sync = new();
    readonly SettingsStore store = new(Paths.UserData);
    readonly CancellationTokenSource life = new();
    readonly IRgbHub hub;
    readonly bool simulated;
    readonly Signals live = new();
    readonly Inputs inputs;
    readonly Lights lights;
    readonly CoolerScreens screens;
    readonly string? pretend;
    Rig rig = new(null, null, false, 0, null);
    string[] usb = [];
    long looked;
    bool wantCooler, wantLooks, wantEditor;
    /// <summary>The last two minutes of every sensor, for graphs on the cooler.</summary>
    readonly Queue<float[]> past = [];
    readonly MediaInbox inbox = new(Pictures);
    readonly History history;
    readonly SemaphoreSlim scanning = new(1);
    readonly List<Task> loops = [];
    readonly System.Threading.Timer saver, pusher;
    AppSettings settings;
    string active;
    string? rule;
    bool ruleOff, locked, away;
    List<Device> devices = [];
    HardwareSnapshot hardware = new([], [], [], [], DateTimeOffset.MinValue);
    string[] sensorIds = [];
    float[] values = [];
    Dictionary<string, int> sensorIndex = [];
    readonly Dictionary<string, double> smooth = [];
    Dictionary<string, CalibrationResult> calibrations = [];
    readonly Dictionary<string, (double Value, long At)> events = [];
    readonly Dictionary<string, long> alerted = [];
    string phase = "starting", message = "Starting…";
    List<string> notes = [];
    bool service, dirty;
    volatile bool watching;
    long watchAt;
    long nextTry, playlistAt = Environment.TickCount64;
    MiniServer? api;
    public IHost? Host { get; set; }
    public event Action<string>? Push;
    public event Action<string>? Notify;
    /// <summary>Raised after scenes, the current scene or the lights switch change.</summary>
    public event Action? Changed;
    public string? StartupCommand { get; init; }

    /// <param name="cooler">With a simulator: the USB number of a cooler to pretend, such as "1E71:3012".</param>
    public Studio(IRgbHub? simulator = null, string? cooler = null)
    {
        pretend = cooler;
        simulated = simulator != null;
        hub = simulator ?? new OpenRgb();
        settings = store.Load();
        active = settings.SceneId;
        history = new(Path.Combine(Paths.UserData, "history"));
        inputs = new(live);
        live.Sensor = Smoothed;
        live.Event = name => { lock (events) return events.TryGetValue(name, out var e) && Environment.TickCount64 - e.At < 15_000 ? e.Value : double.NaN; };
        lights = new(hub, live, inputs) { Fps = settings.Fps };
        screens = new(live, inputs, Facts, simulated ? c => new PretendScreen(c.Screen!) : null);
        screens.Picture += p => { if (Push is { } push) push("C" + Convert.ToBase64String(p)); };
        screens.Gallery += p => { if (Push is { } push) push("L" + Convert.ToBase64String(p)); };
        screens.Changed += () => { LookAtPc(true); Changes(false); };
        lights.Picture += p => { if (Push is { } push) push("F" + Convert.ToBase64String(p)); };
        lights.ScenePicture += p => { if (Push is { } push) push("N" + Convert.ToBase64String(p)); };
        lights.PreviewPicture += p => { if (Push is { } push) push("P" + Convert.ToBase64String(p)); };
        lights.Lost += () => nextTry = Math.Min(nextTry, Environment.TickCount64 + 500);
        lights.Trouble += Program.Log; screens.Trouble += Program.Log;
        saver = new(_ => SaveNow());
        pusher = new(_ => { Push?.Invoke(State()); Changed?.Invoke(); });
        ApplyMaster();
        SystemEvents.PowerModeChanged += OnPower;
        SystemEvents.SessionSwitch += OnSession;
    }
    public void Start()
    {
        loops.Add(Task.Run(Poll));
        loops.Add(Task.Run(Connect));
        loops.Add(Task.Run(Automate));
        loops.Add(Task.Run(ImportOldHistory));
        loops.Add(Task.Run(LookForUpdates));
        loops.Add(Task.Run(TidyPictures));
        StartApi();
        ReadStartup();
    }
    void OnPower(object? s, PowerModeChangedEventArgs e)
    {
        // Controllers lose their colors during sleep.
        if (e.Mode == PowerModes.Resume) { nextTry = Environment.TickCount64 + 2000; phase = "waking"; lights.Resend(); screens.Reopen(); }
    }
    void OnSession(object? s, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock) { locked = false; lights.Resend(); }
        ApplyMaster();
    }
    public bool Locked => locked;
    public bool LightsOn => settings.LightsOn;
    public double Brightness => settings.Brightness;
    public void SetBrightness(double v) { lock (sync) settings.Brightness = Math.Clamp(Math.Round(v, 2), .05, 1); ApplyMaster(); Changes(); }
    public int[] WindowPlace { get => settings.Window; set { lock (sync) { if (settings.Window.SequenceEqual(value)) return; settings.Window = value; } Changes(); } }
    public IReadOnlyDictionary<string, string> Shortcuts => settings.Shortcuts;
    public event Action? ShortcutsChanged;
    /// <summary>Shortcuts that don't work because another program uses them.</summary>
    public List<string> ShortcutsTaken { get; set { field = value; Changes(false); } } = [];
    public void Shortcut(string name)
    {
        switch (name)
        {
            case "next": NextScene(); break;
            case "toggle": Toggle(); break;
            case "brighter": SetBrightness(settings.Brightness + .1); break;
            case "dimmer": SetBrightness(settings.Brightness - .1); break;
        }
    }
    /// <summary>One line for the tray icon.</summary>
    public string Summary
    {
        get
        {
            string Heat(string label, string id) => Read(id) is var v && double.IsFinite(v) ? $"\n{label} {(settings.Fahrenheit ? v * 1.8 + 32 : v):0} °{(settings.Fahrenheit ? "F" : "C")}" : "";
            string name;
            lock (sync) name = settings.Scenes.FirstOrDefault(s => s.Id == active)?.Name ?? "";
            if (name.Length > 40) name = name[..39] + "…";
            return $"MK RGB: {(!settings.LightsOn || ruleOff ? "lights off" : away ? "lights off while you are away" : name)}{Heat("CPU", "cpu")}{Heat("GPU", "gpu")}";
        }
    }
    public IEnumerable<(string Id, string Name, bool Active)> Scenes { get { lock (sync) return [.. settings.Scenes.Select(s => (s.Id, s.Name, s.Id == active))]; } }
    bool Dark => !settings.LightsOn || ruleOff || locked && settings.LightsOffWhenLocked || away;
    void ApplyMaster() { lights.SetMaster(Dark ? 0 : (float)settings.Brightness); ShowScreen(); }
    void Changes(bool save = true) { if (save) { dirty = true; saver.Change(400, Timeout.Infinite); } pusher.Change(30, Timeout.Infinite); }
    public void Save() => SaveNow();
    readonly object saving = new();
    bool complained;
    /// <summary>Runs on a timer, where an error that nobody catches would end the app.</summary>
    void SaveNow()
    {
        lock (saving)
            try
            {
                string text;
                lock (sync) { if (!dirty) return; dirty = false; text = SettingsStore.Text(settings); }
                store.Write(text);
                complained = false;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                dirty = true;
                if (!complained) Notify?.Invoke("Your settings could not be saved. MK RGB keeps trying. " + e.Message);
                complained = true;
                saver.Change(10_000, Timeout.Infinite);
            }
    }
    void Render(bool smoothly)
    {
        lock (sync)
        {
            var scene = settings.Scenes.FirstOrDefault(s => s.Id == active) ?? settings.Current;
            lights.Show(new Renderer(scene, devices, settings.Devices, lights.Now), smoothly);
        }
        ShowScreen();
    }

    // ---- The PC itself ----
    volatile bool twelveHours;
    /// <summary>Looks which parts this PC has, so the 3D view can show them. Only names are read; nothing is opened.</summary>
    void LookAtPc(bool now = false)
    {
        if (!now && Environment.TickCount64 - looked < 4000) return;
        looked = Environment.TickCount64;
        // The app itself runs without regional settings, so the clock on a cooler asks Windows.
        twelveHours = (Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\International", "sShortTime", null) as string)?.Contains('h') == true;
        var found = simulated ? pretend is null ? [] : [pretend] : UsbDevices.Present();
        Rig next;
        lock (sync)
        {
            next = Rig.Read(hardware, devices, found);
            // Some coolers only tell how big their screen is once they are asked.
            if (next.Cooler is null && settings.LiquidCooler) next = next with { Cooler = new("", "", true) };
            if (next.Cooler is { Screen: { } screen } c && screens.Real is { } real && real.Id == c.Id) next = next with { Cooler = c with { Screen = screen with { Width = real.Width, Height = real.Height } } };
            // A cooler that was plugged in again has to be greeted again.
            if (rig.Cooler is { Id.Length: > 0 } old && found.Contains(old.Id) && !usb.Contains(old.Id)) screens.Reopen();
            usb = found;
            if (next == rig) return;
            rig = next;
        }
        ShowScreen();
        Changes(false);
    }
    static string Pictures => Path.Combine(Paths.UserData, "screens");
    /// <summary>Tells the cooler's screen what to show. It does nothing when there is no such cooler.</summary>
    void ShowScreen()
    {
        if (screens is null) return;
        lock (sync)
        {
            var setup = rig.Cooler is { } c ? settings.Screens.GetValueOrDefault(c.Id) ?? new() : new();
            var scene = settings.Scenes.FirstOrDefault(s => s.Id == active) ?? settings.Current;
            var design = setup.Look == ScreenLooks.Own.Id ? settings.Designs.Find(d => d.Id == setup.Design) : null;
            screens.Show(new(rig.Cooler, setup with { }, [.. ScreenLooks.Colors(setup, scene)], setup.Picture.Length > 0 ? Path.Combine(Pictures, setup.Picture) : null, Dark, design, Pictures) { Designs = [.. settings.Designs] });
        }
    }
    void WatchScreen() => screens.Watch(lights.Watching && wantCooler, lights.Watching && wantLooks, lights.Watching && wantEditor);
    /// <summary>Only the app's own copies, and only those no screen uses any more.</summary>
    void TidyPictures()
    {
        HashSet<string> used;
        lock (sync) used = [.. settings.Screens.Values.Select(s => s.Picture), .. settings.Designs.SelectMany(MediaInbox.Files)];
        MediaInbox.Tidy(Pictures, used, TimeSpan.FromDays(1));
    }
    string? loadCpu, loadGpu;
    ScreenFacts Facts()
    {
        double Value(string? id) { var v = values; return id != null && sensorIndex.TryGetValue(id, out var i) && i < v.Length ? v[i] : double.NaN; }
        return new(Read("cpu"), Read("gpu"), Value(loadCpu), Value(loadGpu), DateTime.Now, settings.Fahrenheit, live.Spectrum, live.Bass, twelveHours) { Sensor = One, Trail = Trail };
    }
    Reading One(string id)
    {
        var (v, all) = (values, hardware.Sensors);
        return sensorIndex.TryGetValue(id, out var i) && i < v.Length && i < all.Count && all[i].Id == id ? new(v[i], all[i].Kind, all[i].Unit) : Reading.None;
    }
    float[] Trail(string id, int most)
    {
        if ((id switch { "cpu-load" => loadCpu, "gpu-load" => loadGpu, _ => Resolve(id) }) is not { } real || !sensorIndex.TryGetValue(real, out var i)) return [];
        lock (past) return [.. past.Skip(Math.Max(0, past.Count - most)).Select(v => i < v.Length ? v[i] : float.NaN)];
    }

    // ---- Sensors ----
    async Task Poll()
    {
        string catalog = "";
        var compact = true;
        Sensors? local = null;
        var next = Environment.TickCount64;
        var ticks = 0;
        while (!life.IsCancellationRequested)
        {
            try
            {
                HardwareSnapshot? full = null;
                float[]? readings = null;
                var at = DateTimeOffset.UtcNow;
                try
                {
                    if (compact && catalog.Length > 0)
                        try
                        {
                            var v = await PipeClient.Call<SensorValues>("values", catalog, 1500, life.Token);
                            if (v.Catalog == catalog) { readings = v.Values; at = v.At; if (!v.Warnings.SequenceEqual(hardware.Warnings)) { hardware = hardware with { Warnings = v.Warnings }; Changes(false); } }
                        }
                        catch (InvalidOperationException) { compact = false; } // An older service: use full snapshots.
                    if (readings is null) { full = await PipeClient.Call<HardwareSnapshot>("snapshot", timeout: 2000, token: life.Token); at = full.At; }
                    if (!service) { service = true; local?.Dispose(); local = null; calibrations = await PipeClient.Call<Dictionary<string, CalibrationResult>>("calibrations", token: life.Token); Changes(false); }
                }
                catch (Exception e) when (e is OperationCanceledException or IOException or TimeoutException or UnauthorizedAccessException && !life.IsCancellationRequested)
                {
                    // Without the service, read what an ordinary program is allowed to.
                    if (service) { service = false; Changes(false); }
                    local ??= new();
                    full = local.Read();
                    full.Fans.Clear();
                    at = full.At;
                }
                if (full != null)
                {
                    var code = full.Catalog();
                    readings = [.. full.Sensors.Select(s => (float)(s.Value ?? double.NaN))];
                    if (code != catalog)
                    {
                        catalog = code;
                        lock (past) past.Clear();
                        lock (sync)
                        {
                            hardware = full;
                            sensorIds = [.. full.Sensors.Select(s => s.Id)];
                            sensorIndex = [];
                            for (var i = 0; i < sensorIds.Length; i++) sensorIndex.TryAdd(sensorIds[i], i);
                            var load = full.Sensors.Where(s => s.Kind == SensorKind.Load).ToList();
                            loadCpu = load.FirstOrDefault(s => s.Name == "CPU Total")?.Id;
                            loadGpu = load.Where(s => s.Name == "GPU Core").OrderByDescending(s => s.DeviceId.Contains("nvidia")).FirstOrDefault()?.Id;
                        }
                        LookAtPc(true);
                        Changes(false);
                    }
                    else hardware = hardware with { Warnings = full.Warnings };
                }
                // Someone looks at the sensors: ask for the slow graphics card readings every second too.
                if (local != null) local.SlowEvery = local.DrivesEvery = TimeSpan.FromSeconds(watching && lights.Watching ? 1 : 10);
                else if (watching && lights.Watching && Environment.TickCount64 - watchAt > 3000)
                {
                    watchAt = Environment.TickCount64;
                    try { await PipeClient.Call<bool>("watch", timeout: 1500, token: life.Token); } catch (InvalidOperationException) { watchAt = long.MaxValue / 2; } // An older service.
                }
                values = readings!;
                lock (past) { past.Enqueue(values); while (past.Count > 122) past.Dequeue(); }
                history.Add(at.ToUnixTimeMilliseconds(), sensorIds, values);
                if (lights.Watching && Push is { } push)
                    push("S" + JsonSerializer.Serialize(new { v = values.Select(v => float.IsFinite(v) ? Math.Round(v, 3) : (double?)null) }, Json.Reply));
                CheckAlerts();
                if (ticks++ % 3600 == 0) history.Prune(settings.RetentionDays);
            }
            catch (OperationCanceledException) when (life.IsCancellationRequested) { break; }
            catch (Exception e) { Report("Sensors: " + e.Message); }
            next = Math.Max(next + 1000, Environment.TickCount64 + 100);
            try { await Task.Delay((int)(next - Environment.TickCount64), life.Token); } catch (OperationCanceledException) { break; }
        }
        local?.Dispose();
    }
    /// <summary>Finds "cpu" and "gpu", so scenes work on any PC without picking a sensor.</summary>
    string Resolve(string id)
    {
        if (id is not ("" or "cpu" or "gpu")) return id;
        var temps = hardware.Sensors.Where(s => s.Kind == SensorKind.Temperature);
        return id == "gpu"
            ? temps.Where(s => s.DeviceId.Contains("gpu") && !s.Name.Contains("Hot")).OrderByDescending(s => s.DeviceId.Contains("nvidia")).ThenByDescending(s => s.Name == "GPU Core").FirstOrDefault()?.Id ?? ""
            : temps.Where(s => s.DeviceId.Contains("cpu")).OrderByDescending(s => s.Name.Contains("Tctl") || s.Name.Contains("Package")).FirstOrDefault()?.Id ?? "";
    }
    double Read(string id) { var v = values; return sensorIndex.TryGetValue(Resolve(id), out var i) && i < v.Length ? v[i] : double.NaN; }
    double Smoothed(string id)
    {
        var v = Read(id);
        // Called every frame: glide between the one-second readings instead of jumping.
        return smooth[id] = double.IsFinite(v) && smooth.TryGetValue(id, out var s) && double.IsFinite(s) ? s + (v - s) * .03 : v;
    }
    void CheckAlerts()
    {
        AlertRule[] rules;
        lock (sync) rules = [.. settings.Alerts.Where(a => a.Enabled)];
        foreach (var a in rules)
        {
            var v = Read(a.SensorId);
            if (!double.IsFinite(v) || !(v > a.Above || v < a.Below)) continue;
            if (alerted.TryGetValue(a.SensorId, out var when) && Environment.TickCount64 - when < 300_000) continue;
            alerted[a.SensorId] = Environment.TickCount64;
            var s = hardware.Sensors.First(s => s.Id == Resolve(a.SensorId));
            Notify?.Invoke($"{settings.SensorNames.GetValueOrDefault(s.Id, s.Name)} is {v:0.#} {s.Unit}");
        }
    }
    async Task ImportOldHistory()
    {
        var old = Path.Combine(Paths.UserData, "telemetry.db");
        var done = Path.Combine(Paths.UserData, "history", "imported");
        if (!File.Exists(old) || File.Exists(done)) return;
        try
        {
            var made = await Task.Run(() => OldHistory.Import(old, Path.Combine(Paths.UserData, "history"), history, life.Token));
            File.WriteAllText(done, made.ToString());
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidDataException) { Report("Older sensor history could not be brought over: " + e.Message); }
    }

    /// <summary>Once a day, and only when you turned it on.</summary>
    async Task LookForUpdates()
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), life.Token);
            for (; ; await Task.Delay(TimeSpan.FromHours(24), life.Token))
                if (settings.CheckUpdates)
                    try { if (await Updates.Look(life.Token) is { Newer: true } u) Notify?.Invoke($"MK RGB {u.Version} is available. Open Settings to get it."); }
                    catch (InvalidOperationException) { } // No internet right now. Tomorrow is another day.
        }
        catch (OperationCanceledException) { }
    }

    // ---- Devices ----
    async Task Connect()
    {
        var failures = 0;
        while (!life.IsCancellationRequested)
        {
            if (phase != "ready" || hub.NeedsDiscovery)
                if (Environment.TickCount64 >= nextTry)
                {
                    try { await Scan(); failures = 0; }
                    catch (OperationCanceledException) when (life.IsCancellationRequested) { return; }
                    catch (Exception e)
                    {
                        phase = "problem";
                        message = e is System.Net.Sockets.SocketException ? "The lighting engine isn't running. Install MK RGB with the setup file to add it." : e.Message;
                        nextTry = Environment.TickCount64 + Math.Min(60_000, 4000 << Math.Min(4, failures++));
                        Changes(false);
                    }
                }
            LookAtPc();
            try { await Task.Delay(400, life.Token); } catch (OperationCanceledException) { return; }
        }
    }
    /// <summary>Only at the start and when you ask for it. An app you open later is yours to use.</summary>
    volatile bool clearOthers = true;
    /// <summary>The lighting engine only looks at the hardware when it starts, so "Look again" has to ask for it.</summary>
    volatile bool searchAgain;
    async Task<List<string>> CloseOthers()
    {
        if (!clearOthers) return [];
        clearOthers = false;
        if (simulated || !settings.CloseOthers) return [];
        var keep = settings.KeepOpen;
        var (closed, stuck) = await RgbApps.CloseAsync(RgbApps.All.Where(a => !keep.Contains(a.Id)), TimeSpan.FromSeconds(3), life.Token);
        if (closed.Count > 0)
        {
            Notify?.Invoke($"Closed {string.Join(", ", closed)}, because two apps can't control the same lights. You can change this in Settings.");
            await Task.Delay(1500, life.Token); // Windows needs a moment to let go of the devices.
        }
        return stuck.Count == 0 ? [] : [$"MK RGB could not close {string.Join(", ", stuck)}. Close it yourself, then press Look again."];
    }
    void Say(string p, string m) { phase = p; message = m; Changes(false); }
    async Task Scan()
    {
        await scanning.WaitAsync(life.Token);
        try
        {
            Say("scanning", "Looking for your lights…");
            var found = await CloseOthers();
            if (!simulated)
                try { found.AddRange(await PipeClient.Call<List<string>>("startRgb", timeout: 130_000, token: life.Token)); }
                catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException && !life.IsCancellationRequested) { found.Add("The hardware service isn't answering, so memory and motherboard lights may be missing."); }
            if (searchAgain)
            {
                searchAgain = false;
                // It begins with an empty list, so give it a moment before counting.
                if (await hub.SearchAsync(life.Token)) await Task.Delay(1500, life.Token);
            }
            Dictionary<string, Dictionary<string, int>> saved;
            lock (sync) saved = settings.Devices.Where(d => d.Value.Zones.Count > 0).ToDictionary(d => d.Key, d => new Dictionary<string, int>(d.Value.Zones));
            var started = Environment.TickCount64;
            List<Device> list = [];
            for (var previous = -1; ;)
            {
                List<string> problems = [];
                try { list = await RgbSetup.RestoreAsync(hub, saved, life.Token, problems); }
                catch (IOException) when (Environment.TickCount64 - started < 45_000) { await Task.Delay(1000, life.Token); continue; }
                // OpenRGB answers before it has finished looking, so wait until the count stops changing.
                var waited = Environment.TickCount64 - started;
                if (simulated || (list.Count == previous && list.Count > 0) || waited > (list.Count == 0 ? 12_000 : 30_000)) { found.AddRange(problems); break; }
                previous = list.Count;
                if (list.Count > 0) { Use(list); message = $"Found {list.Count} so far…"; Changes(false); }
                await Task.Delay(1200, life.Token);
            }
            Use(list);
            notes = found;
            Say("ready", list.Count == 0 ? "No lights found" : $"{list.Count} device{(list.Count == 1 ? "" : "s")} connected");
        }
        finally { scanning.Release(); }
    }
    void Use(List<Device> list)
    {
        lock (sync)
        {
            devices = list;
            foreach (var d in list) if (!settings.Devices.ContainsKey(d.Id)) { settings.Devices[d.Id] = new(); dirty = true; }
        }
        if (dirty) saver.Change(400, Timeout.Infinite);
        LookAtPc(true);
        Render(false);
        lights.Resend();
    }
    async Task SetZone(string id, string zone, int count, int fans)
    {
        await scanning.WaitAsync(life.Token);
        try
        {
            await hub.ResizeAsync(id, int.Parse(zone), count, life.Token);
            var list = await hub.DiscoverAsync(life.Token);
            if (list.FirstOrDefault(d => d.Id == id)?.Zones.FirstOrDefault(z => z.Id == zone)?.Count != count)
                throw new IOException("The controller didn't accept that number of LEDs.");
            lock (sync)
            {
                if (!settings.Devices.TryGetValue(id, out var d)) settings.Devices[id] = d = new();
                d.Zones[zone] = count;
                d.Fans[zone] = fans;
            }
            Use(list);
            Changes();
        }
        finally { scanning.Release(); }
    }

    // ---- Automation ----
    readonly Warmth warmth = new();
    async Task Automate()
    {
        while (!life.IsCancellationRequested)
        {
            // While the lights are off because nobody is here, look more often so they are back at the first touch.
            try { await Task.Delay(away ? 200 : 2000, life.Token); } catch (OperationCanceledException) { return; }
            try
            {
                var gone = settings.AwayMinutes > 0 && Presence.IdleSeconds() >= settings.AwayMinutes * 60 && !Presence.FullScreen();
                if (gone != away) { away = gone; ApplyMaster(); if (!away) lights.Resend(); }
                if (away) continue;
                AutomationRule[] rules;
                lock (sync) rules = [.. settings.Rules];
                string? want = null;
                if (rules.Any(r => r.Enabled))
                {
                    HashSet<string> running = new(StringComparer.OrdinalIgnoreCase);
                    // Listing programs is the costly part, so skip it unless a rule asks.
                    if (rules.Any(r => r.Enabled && r.Trigger == TriggerKind.Application))
                        foreach (var p in Process.GetProcesses()) using (p) running.Add(p.ProcessName);
                    var power = System.Windows.Forms.SystemInformation.PowerStatus;
                    var sensors = rules.Where(r => r.Trigger == TriggerKind.Temperature).Select(r => r.Source).Distinct().Select(id => (id, v: Read(id))).Where(x => double.IsFinite(x.v)).ToDictionary(x => x.id, x => x.v);
                    Dictionary<string, double> recent;
                    lock (events) recent = events.Where(e => Environment.TickCount64 - e.Value.At < 15_000).ToDictionary(e => e.Key, e => e.Value.Value);
                    want = Automations.Select(rules, new(DateTimeOffset.Now, running, sensors, power.BatteryLifePercent <= 1 ? power.BatteryLifePercent * 100 : -1, power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online, recent, warmth.Look(rules, sensors, DateTimeOffset.UtcNow)));
                }
                if (want != rule) Follow(want);
                if (rule is null && settings.PlaylistOn && Environment.TickCount64 - playlistAt > settings.PlaylistMinutes * 60_000L) NextScene(true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } // A program ended while it was looked at.
            catch (Exception e) when (e is not OutOfMemoryException) { Program.Log(e); }
        }
    }
    /// <summary>A rule borrows the lights. When it ends, the scene the user picked comes back.</summary>
    void Follow(string? want)
    {
        rule = want;
        ruleOff = want == "off";
        lock (sync)
            if (want is null) active = settings.SceneId;
            else if (settings.Scenes.Any(s => s.Id == want)) active = want;
        ApplyMaster();
        Render(true);
        Changes(false);
    }
    public void Activate(string id, bool automatic = false)
    {
        lock (sync)
        {
            if (!settings.Scenes.Any(s => s.Id == id)) throw new InvalidOperationException("That scene no longer exists.");
            active = id;
            if (!automatic) settings.SceneId = id;
            ruleOff = false;
        }
        playlistAt = Environment.TickCount64;
        ApplyMaster();
        Render(true);
        Changes(!automatic);
    }
    public void NextScene(bool automatic = false)
    {
        string id;
        lock (sync)
        {
            var list = automatic ? [.. settings.Playlist.Where(p => settings.Scenes.Any(s => s.Id == p))] : settings.Scenes.Select(s => s.Id).ToList();
            if (list.Count == 0) return;
            id = list[(list.IndexOf(active) + 1) % list.Count];
        }
        Activate(id, automatic);
    }
    public void Toggle() { settings.LightsOn = !settings.LightsOn; ruleOff = false; ApplyMaster(); Changes(); }

    void StartApi()
    {
        api?.Dispose();
        api = null;
        if (!settings.ApiEnabled) return;
        try { api = new(settings.ApiPort, new EventApi(() => settings.ApiToken, (n, v) => { lock (events) if (events.Count < 256 || events.ContainsKey(n)) events[n] = (v, Environment.TickCount64); lights.Poke(); }, id => Activate(id)).Handle); }
        catch (System.Net.Sockets.SocketException) { Report($"Port {settings.ApiPort} is already used by another program."); }
    }
    void Report(string text) => Push?.Invoke("E" + JsonSerializer.Serialize(text));

    // ---- Interface ----
    public void Watch(bool on) { lights.Watching = on; if (!on) { watching = wantCooler = wantLooks = wantEditor = false; screens.Hold(null); lights.Previews = false; lights.Scenes = null; } lights.Poke(); WatchScreen(); }
    /// <summary>The window is still open but nobody can see it, so it is sent no pictures. The LEDs are not affected.</summary>
    public void Pause(bool on) { lights.Watching = !on; if (on) lights.Poke(); else lights.Repeat(); WatchScreen(); }
    string State()
    {
        lock (sync)
        {
            var node = JsonSerializer.SerializeToNode(settings, Json.File)!;
            node.AsObject().Remove("apiToken");
            return "T" + JsonSerializer.Serialize(new
            {
                version = Program.Version, settings = node, active, rule, phase, message, notes, service,
                lit = lights.Now?.Targets.Select(t => t.Device.Id) ?? [],
                devices, warnings = hardware.Warnings,
                sensors = hardware.Sensors.Select(s => new { s.Id, s.Name, s.Kind, s.Unit, s.DeviceId }),
                hardware = hardware.Devices.Select(d => new { d.Id, d.Name, d.Vendor }),
                aliases = new { cpu = Resolve("cpu"), gpu = Resolve("gpu") },
                fans = hardware.Fans, calibrations, driver = OpenRgbBackend.PawnIoInstalled(), simulated, audio = inputs.Problem, rig, screenProblem = screens.Problem, taken = ShortcutsTaken, repository = Program.Repository,
            }, Json.Reply);
        }
    }
    static readonly HashSet<string> Editable = ["brightness", "lightsOn", "fps", "startWithWindows", "startInTray", "lightsOffWhenLocked", "fahrenheit", "reducedMotion", "retentionDays", "playlist", "playlistMinutes", "playlistOn", "apiEnabled", "apiPort", "rules", "alerts", "sensorNames", "pinned", "recentColors", "awayMinutes", "shortcuts", "checkUpdates", "closeOthers", "keepOpen", "askedForLights", "liquidCooler"];
    /// <summary>Runs one request from the interface: {"id":1,"m":"method","a":{…}}.</summary>
    public async Task<string> Call(string request)
    {
        var id = 0;
        try
        {
            var r = JsonNode.Parse(request)!;
            id = (int)r["id"]!;
            var result = await Run((string)r["m"]!, r["a"] as JsonObject ?? []);
            return "R" + JsonSerializer.Serialize(new { id, r = result }, Json.Reply);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // Some errors are only written for programmers.
            var inside = e is JsonException or NullReferenceException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException or InvalidCastException or OverflowException || e.Source == "System.Text.Json";
            if (inside) Program.Log(e);
            return "R" + JsonSerializer.Serialize(new { id, e = e is OperationCanceledException ? "The hardware service took too long to answer." : inside ? "MK RGB could not do that." : e.Message }, Json.Reply);
        }
    }
    async Task<object?> Run(string method, JsonObject a)
    {
        string Text(string key) => (string?)a[key] ?? "";
        switch (method)
        {
            case "state": lights.Repeat(); return State()[1..];
            case "effects": return Effects.All;
            case "looks": return ScreenLooks.All;
            case "previews":
                if (a["on"] is { } strips) lights.Previews = (bool)strips;
                if (a["scenes"] is { } looks)
                    lock (sync) lights.Scenes = (bool)looks ? new(settings.Scenes, devices, settings.Devices, lights.Scenes) : null;
                if (a["calm"] is { } calm) lights.Calm = (bool)calm;
                if (a["cooler"] is { } cooler) wantCooler = (bool)cooler;
                if (a["looks"] is { } list) wantLooks = (bool)list;
                if (a["editor"] is { } editor) { wantEditor = (bool)editor; if (!wantEditor) screens.Hold(null); }
                WatchScreen();
                lights.Poke();
                return null;
            case "scene.save":
                {
                    var scene = a["scene"].Deserialize<Scene>(Json.Ui)!;
                    SettingsStore.Validate(scene);
                    lock (sync)
                    {
                        var i = settings.Scenes.FindIndex(s => s.Id == scene.Id);
                        if (i < 0) throw new InvalidOperationException("That scene no longer exists.");
                        settings.Scenes[i] = scene;
                    }
                    if (scene.Id == active) Render((bool?)a["smooth"] ?? false);
                    Changes();
                    return null;
                }
            case "screen":
                {
                    lock (sync)
                    {
                        if (rig.Cooler is not { Screen.Driver: not null } c) throw new InvalidOperationException("This PC has no cooler screen that MK RGB can control.");
                        var node = JsonSerializer.SerializeToNode(settings.Screens.GetValueOrDefault(c.Id) ?? new(), Json.Ui)!.AsObject();
                        foreach (var (key, value) in a) { if (key is not ("look" or "colors" or "match" or "speed" or "brightness" or "turn" or "picture" or "design")) throw new InvalidOperationException("Unknown setting: " + key); node[key] = value?.DeepClone(); }
                        var next = node.Deserialize<ScreenSetup>(Json.Ui)!;
                        SettingsStore.Validate(next);
                        if (next.Look == ScreenLooks.Own.Id && !settings.Designs.Exists(d => d.Id == next.Design)) throw new InvalidOperationException("That screen no longer exists.");
                        settings.Screens[c.Id] = next;
                    }
                    ShowScreen(); Changes();
                    return null;
                }
            case "design.save":
                {
                    var design = a["design"].Deserialize<ScreenDesign>(Json.Ui) ?? throw new InvalidDataException("That screen is empty.");
                    ScreenDesigns.Validate(design); PutDesign(design);
                    return null;
                }
            case "design.remove":
                lock (sync)
                {
                    settings.Designs.RemoveAll(d => d.Id == Text("id"));
                    // The cooler goes back to its own picture. The file of a video stays for a day, so this can be undone.
                    foreach (var (key, s) in settings.Screens.Where(s => s.Value.Design == Text("id")).ToList()) settings.Screens[key] = s with { Design = "", Look = s.Look == ScreenLooks.Own.Id ? "" : s.Look };
                }
                ShowScreen(); Changes();
                return null;
            case "design.hold": screens.Hold(Text("id") is { Length: > 0 } held ? held : null); return null;
            case "design.draw":
                {
                    // One still picture, for the choice of layouts to start with.
                    var design = a["design"].Deserialize<ScreenDesign>(Json.Ui)!; ScreenDesigns.Validate(design);
                    var (w, h) = rig.Cooler?.Screen is { } s ? (s.Width, s.Height) : (1, 1); if ((bool?)a["turned"] ?? false) (w, h) = (h, w);
                    return await Task.Run(() =>
                    {
                        var k = 264d / Math.Max(w, h); using var p = new ScreenPainter(Math.Max(8, (int)(w * k)), Math.Max(8, (int)(h * k))) { Sketch = true }; using var jpeg = new Jpeg(); var f = Facts();
                        for (var i = 0; i < 10; i++) p.Draw(new() { Look = ScreenLooks.Own.Id }, [], f, 3 + i * .1, Pictures, design);
                        return Convert.ToBase64String(jpeg.Make(p.Draw(new() { Look = ScreenLooks.Own.Id }, [], f, 4, Pictures, design), 85));
                    });
                }
            case "design.ready":
                {
                    // The ready-made screens for this cooler, taken apart: all of them to start with, or one in the colors it has now.
                    var (w, h) = rig.Cooler?.Screen is { } s ? (s.Width, s.Height) : (1, 1); if ((bool?)a["turned"] ?? false) (w, h) = (h, w);
                    var k = 240d / Math.Min(w, h); var colors = a["colors"].Deserialize<List<string>>(Json.Ui);
                    return ScreenLooks.All.Where(l => l.Ready && Text("look") is var one && (one == "" || one == l.Id)).Select(l => ReadyScreens.Make(l, w * k, h * k, colors)).ToArray();
                }
            case "design.export":
                {
                    ScreenDesign design; lock (sync) design = settings.Designs.Find(d => d.Id == Text("id")) ?? throw new InvalidOperationException("That screen no longer exists.");
                    return await Task.Run(() => Save(design.Name + ".mkscreen", "Cooler screen|*.mkscreen", f => MediaInbox.Export(design, Pictures, f)));
                }
            case "design.import":
                {
                    var design = await Task.Run(() => inbox.Import(Text("id")));
                    PutDesign(design);
                    return design.Id;
                }
            case "media.begin": return inbox.Begin(Text("name"), (long)a["size"]!);
            case "media.add": await Task.Run(() => inbox.Add(Text("id"), Text("data"))); return null;
            case "media.look": return await Task.Run(() => inbox.Look(Text("id")));
            case "media.peek": return await Task.Run(() => inbox.Peek(Text("id"), (double)a["at"]!));
            case "media.keep":
                {
                    // A clip is made as large as the screen it is for, and no larger.
                    var (w, h) = rig.Cooler?.Screen is { } s ? (s.Width, s.Height) : (480, 480); if (w < h) (w, h) = (h, w);
                    var (id, start, length, last) = (Text("id"), (double?)a["start"] ?? 0, (double?)a["length"] ?? Clip.Longest, 0L);
                    if ((bool?)a["tall"] ?? false) (w, h) = (h, w);
                    return await Task.Run(() => inbox.Keep(id, start, length, w, h, part =>
                    {
                        if (Environment.TickCount64 - last < 100) return;
                        last = Environment.TickCount64; Push?.Invoke("G" + JsonSerializer.Serialize(new { id, part }, Json.Reply));
                    }));
                }
            case "media.drop": await Task.Run(() => inbox.Drop(Text("id"))); return null;
            case "fonts": return await Task.Run(() => { using var all = new System.Drawing.Text.InstalledFontCollection(); return all.Families.Select(f => f.Name).Where(n => n.Length > 0).ToArray(); });
            case "scene.use": Activate(Text("id")); return null;
            case "scene.add":
                {
                    var scene = a["scene"] is { } given ? SettingsStore.ImportScene(given is JsonValue ? (string)given! : given.ToJsonString()) : Json.Clone(settings.Current) with { Id = Layer.NewId() };
                    if (Text("name") is { Length: > 0 } name) { scene.Name = name; SettingsStore.Validate(scene); }
                    lock (sync) { if (settings.Scenes.Count >= 500) throw new InvalidOperationException("You have reached 500 scenes."); settings.Scenes.Add(scene); }
                    Activate(scene.Id);
                    return scene.Id;
                }
            case "scene.remove":
                lock (sync)
                {
                    if (settings.Scenes.Count == 1) throw new InvalidOperationException("Keep at least one scene.");
                    var id = Text("id"); var at = settings.Scenes.FindIndex(s => s.Id == id); if (at < 0) return null;
                    if (removed.Count > 20) removed.Clear();
                    removed[id] = new(settings.Scenes[at], at, settings.Playlist.IndexOf(id), [.. settings.Rules.Where(r => r.SceneId == id).Select(r => r.Id)], settings.SceneId == id);
                    settings.Scenes.RemoveAt(at);
                    settings.Playlist.Remove(id);
                    foreach (var r in settings.Rules.Where(r => r.SceneId == id)) r.SceneId = "";
                    if (settings.SceneId == id) settings.SceneId = settings.Scenes[0].Id;
                    if (active == id) active = settings.SceneId;
                }
                Render(true); Changes();
                return null;
            case "scene.return":
                {
                    // Undo: everything that belonged to the scene comes back with it.
                    Removed? r;
                    lock (sync)
                    {
                        if (!removed.Remove(Text("id"), out r)) throw new InvalidOperationException("That scene can't be brought back any more.");
                        if (settings.Scenes.Exists(s => s.Id == r.Scene.Id)) return null;
                        settings.Scenes.Insert(Math.Min(r.At, settings.Scenes.Count), r.Scene);
                        if (r.Turn >= 0) settings.Playlist.Insert(Math.Min(r.Turn, settings.Playlist.Count), r.Scene.Id);
                        foreach (var x in settings.Rules.Where(x => x.SceneId == "" && r.Rules.Contains(x.Id))) x.SceneId = r.Scene.Id;
                    }
                    if (r.Used) Activate(r.Scene.Id); else { Render(false); Changes(); }
                    return null;
                }
            case "scene.export":
                {
                    var scene = settings.Scenes.First(s => s.Id == Text("id"));
                    return Save(scene.Name + ".mkscene.json", "Scene|*.json", f => File.WriteAllText(f, JsonSerializer.Serialize(scene, Json.File)));
                }
            case "scene.order":
                lock (sync) { var order = a["ids"].Deserialize<List<string>>()!; settings.Scenes = [.. settings.Scenes.OrderBy(s => order.IndexOf(s.Id) is >= 0 and var i ? i : 999)]; }
                Changes();
                return null;
            case "set":
                {
                    lock (sync)
                    {
                        var node = JsonSerializer.SerializeToNode(settings, Json.Ui)!.AsObject();
                        foreach (var (key, value) in a) { if (!Editable.Contains(key)) throw new InvalidOperationException("Unknown setting: " + key); node[key] = value?.DeepClone(); }
                        var changed = node.Deserialize<AppSettings>(Json.Ui)!;
                        SettingsStore.Validate(changed);
                        settings = changed;
                    }
                    lights.Fps = settings.Fps;
                    if (a.ContainsKey("lightsOn")) ruleOff = false;
                    ApplyMaster();
                    if (a.ContainsKey("apiEnabled") || a.ContainsKey("apiPort")) StartApi();
                    if (a.ContainsKey("startWithWindows") || a.ContainsKey("startInTray")) ApplyStartup();
                    if (a.ContainsKey("shortcuts")) ShortcutsChanged?.Invoke();
                    if (a.ContainsKey("liquidCooler")) LookAtPc(true);
                    if (a.ContainsKey("closeOthers") && settings.CloseOthers) { clearOthers = true; phase = "scanning"; nextTry = 0; }
                    if (a.ContainsKey("playlistOn")) playlistAt = Environment.TickCount64;
                    Changes();
                    return null;
                }
            case "scan": clearOthers = searchAgain = true; phase = "scanning"; nextTry = 0; return null;
            case "others":
                {
                    var open = simulated ? [] : RgbApps.Open();
                    return RgbApps.All.Select(x => new { x.Id, x.Name, x.Cools, Open = open.Contains(x) });
                }
            case "identify":
                if (!devices.Any(d => d.Id == Text("id") && d.LedCount > 0)) throw new InvalidOperationException("Set up this device's LEDs first.");
                lights.Identify(Text("id"));
                return null;
            case "device":
                {
                    lock (sync)
                    {
                        if (!settings.Devices.TryGetValue(Text("id"), out var d)) settings.Devices[Text("id")] = d = new();
                        var next = d with { };
                        if (a["name"] is { } n) next.Name = string.IsNullOrWhiteSpace((string?)n) ? null : ((string)n!)[..Math.Min(60, ((string)n!).Length)];
                        if (a["colorOrder"] is { } o) next.ColorOrder = (string)o!;
                        if (a["off"] is { } f) next.Off = (bool)f;
                        SettingsStore.Validate(settings with { Devices = new() { [Text("id")] = next } });
                        settings.Devices[Text("id")] = next;
                    }
                    Render(true); Changes();
                    return null;
                }
            case "device.order":
                lock (sync) { var i = 0; foreach (var id in a["ids"].Deserialize<List<string>>()!) if (settings.Devices.TryGetValue(id, out var d)) d.Position = i++; }
                Render(false); Changes();
                return null;
            case "zone": await SetZone(Text("id"), Text("zone"), (int)a["count"]!, (int?)a["fans"] ?? 0); return null;
            case "history":
                {
                    var to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    var points = await Task.Run(() => history.Read(Resolve(Text("id")), to - (long)((double)a["hours"]! * 3_600_000), to, Math.Clamp((int?)a["points"] ?? 600, 10, 4000)));
                    return points.Select(p => new object[] { p.At, Math.Round(p.Low, 3), Math.Round(p.Average, 3), Math.Round(p.High, 3) });
                }
            case "history.export":
                {
                    // Names above the columns instead of the numbers Windows uses.
                    Dictionary<string, string> titles;
                    string Title(SensorSample s) => $"{hardware.Devices.FirstOrDefault(d => d.Id == s.DeviceId)?.Name}: {settings.SensorNames.GetValueOrDefault(s.Id, s.Name)} ({new Reading(0, s.Kind, s.Unit).Write(false, 0).Unit.Trim()})".Replace(" ()", "").TrimStart(':', ' ');
                    lock (sync) titles = hardware.Sensors.DistinctBy(s => s.Id).ToDictionary(s => s.Id, Title);
                    return await Task.Run(() => Save("mk-rgb-history.csv", "Spreadsheet|*.csv", f => { using var w = new StreamWriter(f, false, new System.Text.UTF8Encoding(true)); history.Export(w, id => titles.GetValueOrDefault(id, id)); }));
                }
            case "fans.apply":
                {
                    var policies = a["policies"].Deserialize<List<FanPolicy>>(Json.Ui)!;
                    foreach (var p in policies) SettingsStore.Validate(p);
                    if (!simulated) await PipeClient.Call<bool>("apply", policies, 5000, life.Token);
                    lock (sync) settings.Fans = policies;
                    Changes();
                    return null;
                }
            case "fans.test":
                {
                    var ask = a.Deserialize<CalibrationRequest>(Json.Ui)!;
                    if (simulated)
                    {
                        // Lets the fan page be tried without ever moving a real fan.
                        await Task.Delay(1000, life.Token);
                        calibrations = new(calibrations) { [ask.ChannelId] = new(ask.ChannelId, 30, 40, false, DateTimeOffset.UtcNow, ask.RpmSensorId, ask.TemperatureSensorId, ask.IsPump) };
                        Changes(false);
                        return calibrations[ask.ChannelId];
                    }
                    var result = await PipeClient.Call<CalibrationResult>("calibrate", ask, 90_000, life.Token);
                    calibrations = await PipeClient.Call<Dictionary<string, CalibrationResult>>("calibrations", token: life.Token);
                    Changes(false);
                    return result;
                }
            case "fans.reset":
                if (!simulated) await PipeClient.Call<bool>("restore", token: life.Token);
                lock (sync) settings.Fans = [];
                Changes();
                return null;
            case "backup": return Save("mk-rgb-backup.json", "Backup|*.json", f => File.WriteAllText(f, JsonSerializer.Serialize(settings with { ApiToken = "" }, Json.File)));
            case "restore":
                {
                    AppSettings? incoming = null; var lost = 0;
                    try { incoming = SettingsStore.Parse(Text("text"), out lost); }
                    catch (Exception e) when (e is JsonException or InvalidDataException or NotSupportedException or ArgumentException) { }
                    if (incoming is not { Scenes.Count: > 0 }) throw new InvalidDataException("That file is not an MK RGB backup.");
                    // Never a key out of a file, so programs that use the one of this PC keep working and nobody else knows it.
                    incoming.ApiToken = settings.ApiToken;
                    lost += SettingsStore.Mend(incoming);
                    SettingsStore.Validate(incoming);
                    // Fan curves always need a fresh check on the PC they run on.
                    incoming.Fans = settings.Fans; incoming.Window = settings.Window;
                    lock (sync) { settings = incoming; active = settings.Current.Id; settings.SceneId = active; }
                    lights.Fps = settings.Fps; ApplyMaster(); Render(true); StartApi(); Startup(); ShortcutsChanged?.Invoke(); LookAtPc(true); Changes();
                    return lost;
                }
            case "cs2": return Save("gamestate_integration_mkrgb.cfg", "Counter-Strike 2 config|*.cfg", f => File.WriteAllText(f, EventApi.Cs2Config(settings)));
            case "token": return settings.ApiToken;
            case "token.new": lock (sync) settings.ApiToken = AppSettings.NewToken(); Changes(); return settings.ApiToken;
            case "driver": InstallDriver(); return null;
            case "watch": watching = (bool)a["on"]!; return null;
            case "updates": return await Updates.Look(life.Token);
            case "support": return Support();
            case "performance":
                {
                    using var me = Process.GetCurrentProcess();
                    return new { drawn = lights.FramesDrawn, sent = lights.FramesSent, microseconds = lights.FramesDrawn == 0 ? 0 : lights.DrawTicks * 1e6 / Stopwatch.Frequency / lights.FramesDrawn, cpu = me.TotalProcessorTime.TotalSeconds, memory = me.PrivateMemorySize64, history = history.Size, written = history.BytesWritten };
                }
            case "url":
                Host?.OpenUrl(Link(Text("url")) ?? throw new InvalidOperationException("That link is not allowed."));
                return null;
            case "window": Host?.Window(Text("do")); return null;
            default: throw new InvalidOperationException("Unknown request: " + method);
        }
    }
    sealed record Removed(Scene Scene, int At, int Turn, HashSet<string> Rules, bool Used);
    readonly Dictionary<string, Removed> removed = [];
    void PutDesign(ScreenDesign design)
    {
        lock (sync)
        {
            var i = settings.Designs.FindIndex(d => d.Id == design.Id);
            if (i >= 0) settings.Designs[i] = design;
            else if (settings.Designs.Count >= ScreenDesigns.Most) throw new InvalidOperationException($"You have reached {ScreenDesigns.Most} screens of your own. Delete one first.");
            else settings.Designs.Add(design);
        }
        ShowScreen(); Changes();
    }
    /// <summary>Only the project page and the driver's page can be opened. The address is taken apart first, because "/project/../../other" begins well too.</summary>
    public static string? Link(string text) => Uri.TryCreate(text, UriKind.Absolute, out var u) && u is { Scheme: "https", IsDefaultPort: true, UserInfo: "" }
        && (u.Host == "github.com" && (u.AbsolutePath + "/").StartsWith($"/{Program.Repository}/", StringComparison.Ordinal) && !u.AbsolutePath.Contains('%') || u.Host == "pawnio.eu") ? u.AbsoluteUri : null;
    /// <summary>What a bug report needs, and nothing about the person: no paths, serial numbers, scene names or program names.</summary>
    string Support()
    {
        lock (sync)
        {
            List<string> lines = [$"MK RGB {Program.Version}{(simulated ? " (simulated)" : "")}, Windows {Environment.OSVersion.Version}, .NET {Environment.Version}",
                $"Hardware service: {(service ? "running" : "not answering")}. PawnIO driver: {(OpenRgbBackend.PawnIoInstalled() ? "installed" : "missing")}.",
                $"Lights: {phase}. {message}", .. devices.Select(d => $"- {d.Name}: {d.LedCount} LEDs, {d.Zones.Count} zones"),
                $"Sensors: {hardware.Sensors.Count} on {string.Join(", ", hardware.Devices.Select(d => d.Name).Distinct())}", $"Fan channels: {hardware.Fans.Count}", $"Cooler: {(rig.Cooler is { } c ? c.Name + (c.Screen is { } s ? $", screen {s.Width}x{s.Height}, {s.Driver ?? "not supported"}, {screens.Sent} pictures sent" : "") : "not recognized" + (Coolers.Unknown(usb) is { Length: > 0 } maybe ? ". Devices of cooler makers: " + string.Join(", ", maybe) : ""))}", .. notes.Concat(hardware.Warnings).Distinct().Select(n => "! " + n)];
            var text = string.Join("\n", lines);
            foreach (var secret in new[] { Environment.UserName, Environment.MachineName }) if (secret.Length > 2) text = System.Text.RegularExpressions.Regex.Replace(text, $@"\b{System.Text.RegularExpressions.Regex.Escape(secret)}\b", "(hidden)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return text;
        }
    }
    string? Save(string name, string filter, Action<string> write)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        if (Host?.PickSave(name, filter) is not { } path) return null;
        try { write(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new InvalidOperationException("That file could not be written. If it is open in another program, close it there first. If not, choose another folder."); }
        return path;
    }
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "MK RGB";
    /// <summary>Windows keeps its own list of programs that were switched off in Task Manager. The first byte is odd for those.</summary>
    static bool SwitchedOff() { using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"); return key?.GetValue(RunName) is byte[] { Length: > 0 } state && state[0] % 2 == 1; }
    /// <summary>What Windows will really do is what counts, so the switch in Settings shows that.</summary>
    void ReadStartup()
    {
        if (StartupCommand is null) return;
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        var now = key?.GetValue(RunName) as string; var on = now != null && !SwitchedOff();
        // The app was moved to another folder, so Windows would look for it in the old one.
        if (on && now!.Split('"') is [_, var file, ..] && !File.Exists(file)) { using var write = Registry.CurrentUser.CreateSubKey(RunKey); write.SetValue(RunName, now = StartupCommand + (now.EndsWith("--background") ? " --background" : "")); }
        lock (sync)
        {
            if (settings.StartWithWindows == on && (!on || settings.StartInTray == now!.EndsWith("--background"))) return;
            settings.StartWithWindows = on; if (on) settings.StartInTray = now!.EndsWith("--background");
        }
        Changes();
    }
    void ApplyStartup()
    {
        if (StartupCommand is null) return;
        if (settings.StartWithWindows && SwitchedOff())
        {
            lock (sync) settings.StartWithWindows = false;
            Changes();
            throw new InvalidOperationException("Windows was told not to start MK RGB. Open Task Manager, choose Startup apps and turn it on there.");
        }
        Startup();
    }
    void Startup()
    {
        if (StartupCommand is null) return;
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (settings.StartWithWindows) key.SetValue(RunName, StartupCommand + (settings.StartInTray ? " --background" : ""));
        else key.DeleteValue(RunName, false);
    }
    void InstallDriver()
    {
        var setup = Path.Combine(AppContext.BaseDirectory, "drivers", "PawnIO_setup.exe");
        if (!File.Exists(setup)) { Host?.OpenUrl("https://pawnio.eu"); return; }
        try { Process.Start(new ProcessStartInfo(setup, "-install") { UseShellExecute = true, Verb = "runas" })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { throw new InvalidOperationException("The driver wasn't installed because Windows didn't get permission."); }
    }
    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.SessionSwitch -= OnSession;
        // First of all, because Windows gives a program only a few seconds when it shuts down.
        SaveNow();
        life.Cancel();
        Push = null;
        api?.Dispose();
        lights.Dispose();
        screens.Dispose();
        inbox.Dispose();
        try { Task.WaitAll([.. loops], 5000); } catch (AggregateException) { }
        inputs.Dispose();
        history.Dispose();
        SaveNow();
        saver.Dispose(); pusher.Dispose();
        hub.DisposeAsync().AsTask().Wait(2000);
    }
}
