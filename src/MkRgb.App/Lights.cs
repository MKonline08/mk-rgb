using System.Runtime.InteropServices;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.App;

/// <summary>
/// The render thread. It draws at the chosen frame rate while something moves, sends a device only the frames that
/// differ from its last one, and sleeps completely when the picture is still.
/// </summary>
public sealed class Lights : IDisposable
{
    const double FadeSeconds = .45;
    readonly IRgbHub hub;
    readonly Signals live;
    readonly Inputs inputs;
    readonly Thread thread;
    readonly AutoResetEvent wake = new(false);
    readonly nint timer = CreateWaitableTimerExW(0, 0, 2, 0x1F0003);
    volatile bool stop;
    Renderer? next;
    volatile Renderer? newest;
    volatile bool blend, resend, repeat;
    volatile float master = 1;
    Renderer? current, leaving;
    double fade = 1;
    float shown = 0;
    readonly Dictionary<string, (byte[] Wire, long At)> sent = [];
    string? identify;
    long identifyUntil;

    public int Fps { get; set; } = 60;
    public bool Watching { get; set; }
    public bool Previews { get; set; }
    /// <summary>The window is open but another program is in front, so its pictures can be slower. The LEDs are not affected.</summary>
    public bool Calm { get; set; }
    /// <summary>LED colors for the interface, all devices back to back.</summary>
    public event Action<byte[]>? Picture;
    /// <summary>Every scene at once, for the Scenes page. Null when nobody looks.</summary>
    public SceneStrip? Scenes { get => scenes; set { scenes = value; wake.Set(); } }
    volatile SceneStrip? scenes;
    public event Action<byte[]>? PreviewPicture, ScenePicture;
    public event Action? Lost;
    /// <summary>An error nobody expected, for the log.</summary>
    public event Action<Exception>? Trouble;
    public long FramesDrawn, FramesSent;
    /// <summary>Stopwatch ticks spent drawing, for the performance page.</summary>
    public long DrawTicks;
    public Renderer? Now => newest;

    public Lights(IRgbHub hub, Signals live, Inputs inputs)
    {
        this.hub = hub; this.live = live; this.inputs = inputs;
        thread = new(Run) { IsBackground = true, Name = "Lights", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }
    public void Show(Renderer r, bool smooth) { blend = smooth; newest = r; Volatile.Write(ref next, r); wake.Set(); }
    public void SetMaster(float v) { master = v; wake.Set(); }
    public void Resend() { resend = true; wake.Set(); }
    public void Poke() => wake.Set();
    /// <summary>Gives the current picture to an interface that has just opened, even if nothing moves.</summary>
    public void Repeat() { repeat = true; wake.Set(); }
    public void Identify(string id) { identify = id; identifyUntil = Environment.TickCount64 + 3600; wake.Set(); }

    void Run()
    {
        while (!stop)
            try { Loop(); }
            catch (Exception e)
            {
                // One scene that can't be drawn must not end the app. The lights keep their last colors until something changes.
                current = leaving = null; scenes = null;
                Trouble?.Invoke(e);
                wake.WaitOne(1000);
            }
    }
    void Loop()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        double last = 0, due = 0, previewDue = 0, pictureDue = 0, sceneDue = 0;
        var preview = new PreviewStrip();
        byte[] picture = [];
        var scratch = Array.Empty<byte>();
        while (!stop)
        {
            var now = clock.Elapsed.TotalSeconds;
            var dt = Math.Min(now - last, .1);
            last = now;
            if (Interlocked.Exchange(ref next, null) is { } fresh)
            {
                if (blend && current != null) { leaving = current; fade = 0; }
                current = fresh;
                resend |= !blend;
            }
            var idle = true;
            if (current is { } r)
            {
                inputs.Want(r.NeedsAudio && master > 0, r.NeedsScreen && master > 0);
                if (r.NeedsAudio) inputs.Smooth((float)dt);
                shown = Math.Abs(master - shown) < .004f ? master : shown + (master - shown) * (1 - MathF.Exp((float)-dt * 9));
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                r.Frame(dt, live, shown);
                if (leaving is { } was)
                {
                    fade += dt / FadeSeconds;
                    if (fade >= 1) leaving = null;
                    else { was.Frame(dt, live, shown); Mix(was, r, (float)(fade * fade * (3 - 2 * fade))); }
                }
                if (identify != null)
                {
                    if (Environment.TickCount64 > identifyUntil) identify = null;
                    else if (r.Targets.FirstOrDefault(t => t.Device.Id == identify) is { } t)
                    {
                        var on = (byte)(Environment.TickCount64 / 200 % 2 == 0 ? 255 : 0);
                        Array.Fill(t.Seen, on); Array.Fill(t.Wire, on);
                    }
                }
                FramesDrawn++;
                DrawTicks += System.Diagnostics.Stopwatch.GetTimestamp() - started;
                Send(r, r.Animated && shown > 0 || leaving != null || shown != master);
                var owed = false;
                if (Watching && now < pictureDue) owed = true; // Never go to sleep before the last picture was shown.
                else if (Watching)
                {
                    pictureDue = Math.Max(now, pictureDue + (Calm ? 1 / 20d : 1 / 60d));
                    var size = r.Targets.Sum(t => t.Seen.Length);
                    if (picture.Length != size) { picture = new byte[size]; scratch = new byte[size]; }
                    var at = 0;
                    foreach (var t in r.Targets) { t.Seen.CopyTo(scratch, at); at += t.Seen.Length; }
                    var again = repeat;
                    repeat = false;
                    if (again || !scratch.AsSpan().SequenceEqual(picture)) { (picture, scratch) = (scratch, picture); Picture?.Invoke(picture); }
                }
                idle = !(r.Animated && shown > 0) && leaving is null && shown == master && identify is null && !owed;
            }
            if (Previews && Watching)
            {
                idle = false;
                if (now >= previewDue) { var step = Calm ? .1 : .05; previewDue = now + step; PreviewPicture?.Invoke(preview.Draw(step, live)); }
            }
            if (scenes is { } all && Watching)
            {
                idle = false;
                if (now >= sceneDue) { var step = Calm ? .1 : 1 / 30d; sceneDue = now + step; ScenePicture?.Invoke(all.Draw(step, live)); }
            }
            if (Volatile.Read(ref next) != null) continue;
            if (idle)
            {
                // Some controllers forget their color after a while, so repeat a still picture every 30 seconds.
                if (!wake.WaitOne(30_000)) resend = true;
                last = clock.Elapsed.TotalSeconds;
                due = last;
                continue;
            }
            due += 1d / Math.Clamp(Fps, 10, 120);
            var wait = due - clock.Elapsed.TotalSeconds;
            if (wait < -.1) { due = clock.Elapsed.TotalSeconds; continue; }
            if (wait > 0)
            {
                var ticks = -(long)(wait * 1e7);
                if (timer != 0 && SetWaitableTimer(timer, ref ticks, 0, 0, 0, false)) _ = WaitForSingleObject(timer, 200);
                else Thread.Sleep((int)(wait * 1000));
            }
        }
    }
    static void Mix(Renderer from, Renderer to, float k)
    {
        foreach (var t in to.Targets)
        {
            var f = Array.Find(from.Targets, x => x.Device.Id == t.Device.Id && x.Seen.Length == t.Seen.Length);
            if (f is null) continue;
            for (var i = 0; i < t.Seen.Length; i++)
            {
                t.Seen[i] = (byte)(f.Seen[i] + (t.Seen[i] - f.Seen[i]) * k + .5f);
                t.Wire[i] = (byte)(f.Wire[i] + (t.Wire[i] - f.Wire[i]) * k + .5f);
            }
        }
    }
    /// <summary>
    /// True when nobody could see the difference: at most one step, or 1.5% of a bright color. Slow effects change by
    /// less than that most frames. Such a frame waits up to a tenth of a second, so the colors never drift.
    /// </summary>
    public static bool Alike(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        for (var i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > Math.Max(1, a[i] >> 6)) return false;
        return true;
    }
    /// <summary>
    /// The least time in ms between two pictures of a moving effect. A graphics card's lights hang on a slow wire that its
    /// driver waits for at full speed: about 5 ms of processor time a picture, so those get at most 30 a second.
    /// </summary>
    public static int Pause(Device d) => d.Type == 2 ? 28 : 0;
    void Send(Renderer r, bool moving)
    {
        if (hub.NeedsDiscovery) { if (r.Targets.Length > 0) Lost?.Invoke(); return; }
        var all = resend;
        resend = false;
        try
        {
            foreach (var t in r.Targets)
            {
                var now = System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000);
                if (!sent.TryGetValue(t.Device.Id, out var last) || last.Wire.Length != t.Wire.Length) last = (new byte[t.Wire.Length], 0);
                else if (!all && last.Wire.AsSpan().SequenceEqual(t.Wire)) continue;
                else if (!all && moving && (now - last.At < Pause(t.Device) || now - last.At < 100 && Alike(last.Wire, t.Wire))) continue;
                hub.Write(t.Device.Id, t.Wire);
                t.Wire.CopyTo(last.Wire, 0);
                sent[t.Device.Id] = (last.Wire, now);
                FramesSent++;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { resend = true; Lost?.Invoke(); }
    }
    public void Dispose()
    {
        stop = true;
        wake.Set();
        thread.Join(4000);
        if (timer != 0) CloseHandle(timer);
    }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern nint CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32")] static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint done, nint arg, bool resume);
    [DllImport("kernel32")] static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32")] static extern bool CloseHandle(nint handle);
}
/// <summary>A short strip of every effect in its default colors, drawn by the same code that drives the LEDs.</summary>
public sealed class PreviewStrip
{
    public const int Leds = 20;
    readonly Palette[] palettes = [.. Effects.All.Select(e => new Palette(e.Colors))];
    readonly double[] phases = [.. Effects.All.Select((_, i) => i * .37)];
    readonly float[] at = [.. Enumerable.Range(0, Leds).Select(i => (i + .5f) / Leds)];
    readonly System.Numerics.Vector3[] strip = new System.Numerics.Vector3[Leds];
    readonly Signals fake = new();
    double time;
    /// <summary>Live effects would sit dark without music or a game, so previews act out a short demo.</summary>
    public static void Act(Signals fake, double time)
    {
        for (var i = 0; i < Signals.Bands; i++) fake.Spectrum[i] = (float)Math.Pow(Math.Abs(Math.Sin(time * (2.1 + i % 5 * .7) + i * 1.3)), 2) * (1 - i / 60f);
        for (var i = 0; i < Signals.ScreenZones; i++) fake.Screen[i] = Palette.Rainbow.Loop((float)(i / 40d + time * .08)) * .8f;
    }
    public byte[] Draw(double dt, Signals live)
    {
        time += dt;
        Act(fake, time);
        var to = new byte[Effects.All.Length * Leds * 3];
        for (int e = 0, k = 0; e < Effects.All.Length; e++)
        {
            phases[e] += dt * Effects.All[e].Speed;
            Effects.Render(e, palettes[e], at, strip, phases[e], 1, false, fake, (float)(.5 - .5 * Math.Cos(time * .8 + e)));
            foreach (var c in strip) { to[k++] = (byte)(c.X * 255); to[k++] = (byte)(c.Y * 255); to[k++] = (byte)(c.Z * 255); }
        }
        return to;
    }
}
/// <summary>Draws every scene on your own devices, with the same renderer that drives the LEDs.</summary>
public sealed class SceneStrip
{
    readonly Dictionary<string, Renderer> renderers = [];
    readonly Signals fake = new();
    double time;
    public SceneStrip(IReadOnlyList<Scene> scenes, IReadOnlyList<Device> devices, IReadOnlyDictionary<string, DeviceSetup> setup, SceneStrip? old)
    {
        time = old?.time ?? 0;
        foreach (var s in scenes) renderers[s.Id] = new(s, devices, setup, old?.renderers.GetValueOrDefault(s.Id));
    }
    public byte[] Draw(double dt, Signals live)
    {
        time += dt;
        PreviewStrip.Act(fake, time);
        fake.Sensor = live.Sensor;
        fake.Event = _ => 50 - 50 * Math.Cos(time * .8);
        var to = new byte[renderers.Values.Sum(r => r.Targets.Sum(t => t.Seen.Length))];
        var at = 0;
        foreach (var r in renderers.Values)
        {
            r.Frame(dt, fake, 1);
            foreach (var t in r.Targets) { t.Seen.CopyTo(to, at); at += t.Seen.Length; }
        }
        return to;
    }
}
