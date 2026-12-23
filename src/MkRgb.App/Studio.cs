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

    public Studio(IRgbHub? simulator = null)
    {
        simulated = simulator != null;
        hub = simulator ?? new OpenRgb();
        settings = store.Load();
        active = settings.SceneId;
        history = new(Path.Combine(Paths.UserData, "history"));
        inputs = new(live);
        live.Sensor = Smoothed;
        live.Event = name => { lock (events) return events.TryGetValue(name, out var e) && Environment.TickCount64 - e.At < 15_000 ? e.Value : double.NaN; };
        lights = new(hub, live, inputs) { Fps = settings.Fps };
        lights.Picture += p => { if (Push is { } push) push("F" + Convert.ToBase64String(p)); };
        lights.ScenePicture += p => { if (Push is { } push) push("N" + Convert.ToBase64String(p)); };
        lights.PreviewPicture += p => { if (Push is { } push) push("P" + Convert.ToBase64String(p)); };
        lights.Lost += () => nextTry = Math.Min(nextTry, Environment.TickCount64 + 500);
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
        StartApi();
    }
    void OnPower(object? s, PowerModeChangedEventArgs e)
    {
        // Controllers lose their colors during sleep.
        if (e.Mode == PowerModes.Resume) { nextTry = Environment.TickCount64 + 2000; phase = "waking"; lights.Resend(); }
    }
    void OnSession(object? s, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
        else if (e.Reason == SessionSwitchReason.SessionUnlock) { locked = false; lights.Resend(); }
        ApplyMaster();
    }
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
    void ApplyMaster() => lights.SetMaster(settings.LightsOn && !ruleOff && !(locked && settings.LightsOffWhenLocked) && !away ? (float)settings.Brightness : 0);
    void Changes(bool save = true) { if (save) { dirty = true; saver.Change(400, Timeout.Infinite); } pusher.Change(30, Timeout.Infinite); }
    void SaveNow() { lock (sync) { if (!dirty) return; dirty = false; try { store.Save(settings); } catch (IOException e) { dirty = true; Notify?.Invoke("Settings could not be saved: " + e.Message); } } }
    void Render(bool smoothly)
    {
        lock (sync)
        {
            var scene = settings.Scenes.FirstOrDefault(s => s.Id == active) ?? settings.Current;
            lights.Show(new Renderer(scene, devices, settings.Devices, lights.Now), smoothly);
        }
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
                        lock (sync)
                        {
                            hardware = full;
                            sensorIds = [.. full.Sensors.Select(s => s.Id)];
                            sensorIndex = [];
                            for (var i = 0; i < sensorIds.Length; i++) sensorIndex.TryAdd(sensorIds[i], i);
                        }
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
                history.Add(at.ToUnixTimeMilliseconds(), sensorIds, values);
                if (lights.Watching && Push is { } push)
                    push("S" + JsonSerializer.Serialize(new { at = at.ToUnixTimeMilliseconds(), v = values.Select(v => float.IsFinite(v) ? Math.Round(v, 3) : (double?)null) }, Json.Ui));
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
                    catch (Exception e) when (e is HttpRequestException or InvalidOperationException) { }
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
            try { await Task.Delay(400, life.Token); } catch (OperationCanceledException) { return; }
        }
    }
    /// <summary>Only at the start and when you ask for it. An app you open later is yours to use.</summary>
    volatile bool clearOthers = true;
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
                    want = Automations.Select(rules, new(DateTimeOffset.Now, running, sensors, power.BatteryLifePercent <= 1 ? power.BatteryLifePercent * 100 : -1, power.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online, recent));
                }
                if (want != rule) Follow(want);
                if (rule is null && settings.PlaylistOn && Environment.TickCount64 - playlistAt > settings.PlaylistMinutes * 60_000L) NextScene(true);
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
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
    public void Watch(bool on) { lights.Watching = on; if (!on) { watching = false; lights.Previews = false; lights.Scenes = null; } lights.Poke(); }
    string State()
    {
        lock (sync)
        {
            var node = JsonSerializer.SerializeToNode(settings, Json.Ui)!;
            node.AsObject().Remove("apiToken");
            return "T" + JsonSerializer.Serialize(new
            {
                version = Program.Version, settings = node, active, rule, phase, message, notes, service,
                lit = lights.Now?.Targets.Select(t => t.Device.Id) ?? [],
                devices, warnings = hardware.Warnings,
                sensors = hardware.Sensors.Select(s => new { s.Id, s.Name, s.Kind, s.Unit, s.DeviceId }),
                hardware = hardware.Devices.Select(d => new { d.Id, d.Name, d.Vendor }),
                aliases = new { cpu = Resolve("cpu"), gpu = Resolve("gpu") },
                fans = hardware.Fans, calibrations, driver = OpenRgbBackend.PawnIoInstalled(), simulated, audio = inputs.Problem, taken = ShortcutsTaken, repository = Program.Repository,
            }, Json.Reply);
        }
    }
    static readonly HashSet<string> Editable = ["brightness", "lightsOn", "fps", "startWithWindows", "startInTray", "lightsOffWhenLocked", "fahrenheit", "reducedMotion", "retentionDays", "playlist", "playlistMinutes", "playlistOn", "apiEnabled", "apiPort", "rules", "alerts", "sensorNames", "pinned", "recentColors", "awayMinutes", "shortcuts", "checkUpdates", "closeOthers", "keepOpen", "askedForLights"];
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
            return "R" + JsonSerializer.Serialize(new { id, e = e is OperationCanceledException ? "The hardware service took too long to answer." : e.Message }, Json.Reply);
        }
    }
    async Task<object?> Run(string method, JsonObject a)
    {
        string Text(string key) => (string?)a[key] ?? "";
        switch (method)
        {
            case "state": lights.Repeat(); return State()[1..];
            case "effects": return Effects.All;
            case "previews":
                if (a["on"] is { } strips) lights.Previews = (bool)strips;
                if (a["scenes"] is { } looks)
                    lock (sync) lights.Scenes = (bool)looks ? new(settings.Scenes, devices, settings.Devices, lights.Scenes) : null;
                if (a["calm"] is { } calm) lights.Calm = (bool)calm;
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
            case "scene.use": Activate(Text("id")); return null;
            case "scene.add":
                {
                    var scene = a["scene"] is { } given ? SettingsStore.ImportScene(given is JsonValue ? (string)given! : given.ToJsonString()) : Json.Clone(settings.Current) with { Id = Layer.NewId() };
                    if (Text("name") is { Length: > 0 } name) scene.Name = name;
                    lock (sync) { if (settings.Scenes.Count >= 500) throw new InvalidOperationException("You have reached 500 scenes."); settings.Scenes.Add(scene); }
                    Activate(scene.Id);
                    return scene.Id;
                }
            case "scene.remove":
                lock (sync)
                {
                    if (settings.Scenes.Count == 1) throw new InvalidOperationException("Keep at least one scene.");
                    settings.Scenes.RemoveAll(s => s.Id == Text("id"));
                    settings.Playlist.Remove(Text("id"));
                    foreach (var r in settings.Rules.Where(r => r.SceneId == Text("id"))) r.SceneId = "";
                    if (settings.SceneId == Text("id")) settings.SceneId = settings.Scenes[0].Id;
                    if (active == Text("id")) active = settings.SceneId;
                }
                Render(true); Changes();
                return null;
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
                    if (a.ContainsKey("closeOthers") && settings.CloseOthers) { clearOthers = true; phase = "scanning"; nextTry = 0; }
                    if (a.ContainsKey("playlistOn")) playlistAt = Environment.TickCount64;
                    Changes();
                    return null;
                }
            case "scan": clearOthers = true; phase = "scanning"; nextTry = 0; return null;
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
            case "history.export": return Save("mk-rgb-history.csv", "Spreadsheet|*.csv", f => { using var w = new StreamWriter(f); history.Export(w); });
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
                    var incoming = JsonSerializer.Deserialize<AppSettings>(Text("text"), Json.Ui) ?? throw new InvalidDataException("That file is empty.");
                    SettingsStore.Validate(incoming);
                    // Fan curves always need a fresh check on the PC they run on.
                    incoming.Fans = settings.Fans;
                    if (incoming.ApiToken.Length < 32) incoming.ApiToken = settings.ApiToken;
                    lock (sync) { settings = incoming; active = settings.Current.Id; settings.SceneId = active; }
                    lights.Fps = settings.Fps; ApplyMaster(); Render(true); StartApi(); Changes();
                    return null;
                }
            case "cs2": return Save("gamestate_integration_mkrgb.cfg", "Counter-Strike 2 config|*.cfg", f => File.WriteAllText(f, EventApi.Cs2Config(settings)));
            case "token": return settings.ApiToken;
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
                if (!Text("url").StartsWith($"https://github.com/{Program.Repository}") && Text("url") != "https://pawnio.eu") throw new InvalidOperationException("That link is not allowed.");
                Host?.OpenUrl(Text("url"));
                return null;
            case "window": Host?.Window(Text("do")); return null;
            default: throw new InvalidOperationException("Unknown request: " + method);
        }
    }
    /// <summary>What a bug report needs, and nothing about the person: no paths, serial numbers, scene names or program names.</summary>
    string Support()
    {
        lock (sync)
        {
            List<string> lines = [$"MK RGB {Program.Version}{(simulated ? " (simulated)" : "")}, Windows {Environment.OSVersion.Version}, .NET {Environment.Version}",
                $"Hardware service: {(service ? "running" : "not answering")}. PawnIO driver: {(OpenRgbBackend.PawnIoInstalled() ? "installed" : "missing")}.",
                $"Lights: {phase}. {message}", .. devices.Select(d => $"- {d.Name}: {d.LedCount} LEDs, {d.Zones.Count} zones"),
                $"Sensors: {hardware.Sensors.Count} on {string.Join(", ", hardware.Devices.Select(d => d.Name).Distinct())}", $"Fan channels: {hardware.Fans.Count}", .. notes.Concat(hardware.Warnings).Distinct().Select(n => "! " + n)];
            var text = string.Join("\n", lines);
            foreach (var secret in new[] { Environment.UserName, Environment.MachineName }) if (secret.Length > 2) text = System.Text.RegularExpressions.Regex.Replace(text, $@"\b{System.Text.RegularExpressions.Regex.Escape(secret)}\b", "(hidden)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return text;
        }
    }
    string? Save(string name, string filter, Action<string> write)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '-');
        if (Host?.PickSave(name, filter) is not { } path) return null;
        write(path);
        return path;
    }
    void ApplyStartup()
    {
        if (StartupCommand is null) return;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (settings.StartWithWindows) key.SetValue("MK RGB", StartupCommand + (settings.StartInTray ? " --background" : ""));
        else key.DeleteValue("MK RGB", false);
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
        life.Cancel();
        Push = null;
        api?.Dispose();
        lights.Dispose();
        try { Task.WaitAll([.. loops], 5000); } catch (AggregateException) { }
        inputs.Dispose();
        history.Dispose();
        saver.Dispose(); pusher.Dispose();
        SaveNow();
        hub.DisposeAsync().AsTask().Wait(2000);
    }
}
