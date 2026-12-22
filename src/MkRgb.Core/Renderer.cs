using System.Numerics;

namespace MkRgb.Core;

/// <summary>Turns a scene into LED bytes. Built once per change, then runs every frame without allocating.</summary>
public sealed class Renderer
{
    public sealed class Target
    {
        public required Device Device;
        public required float[] Local, Global;
        internal Stack[] Layers = [];
        internal (int Led, Vector3 Color)[] Paint = [];
        internal bool Off;
        internal byte[] Order = [0, 1, 2];
        /// <summary>Colors as people see them, three bytes per LED.</summary>
        public byte[] Seen = [];
        /// <summary>The same colors in the order this device expects.</summary>
        public byte[] Wire = [];
    }
    internal sealed class Stack
    {
        public required Layer Layer;
        public required Palette Palette;
        public int Effect;
        public double Phase;
    }
    public Target[] Targets { get; private set; } = [];
    public bool Animated { get; private set; }
    public bool NeedsAudio { get; private set; }
    public bool NeedsScreen { get; private set; }
    readonly Dictionary<string, Stack> stacks = [];
    Vector3[] a = [], b = [];

    /// <param name="old">Previous renderer, so running animations carry on from the same point.</param>
    public Renderer(Scene scene, IReadOnlyList<Device> devices, IReadOnlyDictionary<string, DeviceSetup> setup, Renderer? old = null)
    {
        Stack Make(Layer l)
        {
            if (stacks.TryGetValue(l.Id, out var made)) return made;
            var phase = old != null && old.stacks.TryGetValue(l.Id, out var was) && was.Layer.Effect == l.Effect ? was.Phase : 0;
            return stacks[l.Id] = new() { Layer = l, Palette = new(l.Colors), Effect = Effects.IndexOf(l.Effect), Phase = phase };
        }
        var shared = scene.Layers.Where(l => !l.Hidden).Select(Make).ToArray();
        var lit = devices.Where(d => d.LedCount > 0).OrderBy(d => setup.GetValueOrDefault(d.Id)?.Position ?? 1000).ToArray();
        float total = lit.Sum(d => d.LedCount), offset = 0;
        var targets = new List<Target>();
        foreach (var d in lit)
        {
            var n = d.LedCount;
            var t = new Target { Device = d, Local = new float[n], Global = new float[n], Seen = new byte[n * 3], Wire = new byte[n * 3] };
            for (var i = 0; i < n; i++)
            {
                t.Global[i] = (offset + i + .5f) / total;
                t.Local[i] = (i + .5f) / n;
            }
            // Each header holds separate parts (a fan, a strip), so the pattern runs along each one.
            foreach (var z in d.Zones.Where(z => z.Count > 1 && d.Zones.Count > 1))
                for (var i = 0; i < z.Count && z.Start + i < n; i++)
                    t.Local[z.Start + i] = (i + .5f) / z.Count;
            offset += n;
            var s = setup.GetValueOrDefault(d.Id);
            t.Off = s?.Off == true;
            t.Order = [.. (s?.ColorOrder ?? "RGB").Select(c => (byte)"RGB".IndexOf(c))];
            t.Layers = scene.Own.TryGetValue(d.Id, out var own) ? [Make(own)] : shared;
            if (scene.Paint.TryGetValue(d.Id, out var paint))
                t.Paint = [.. paint.Where(p => p.Key >= 0 && p.Key < n).Select(p => (p.Key, Unpack(Rgb.Parse(p.Value))))];
            targets.Add(t);
        }
        Targets = [.. targets];
        var used = Targets.Where(t => !t.Off).SelectMany(t => t.Layers).Distinct().ToArray();
        Animated = used.Any(l => Effects.IsAnimated(l.Layer));
        NeedsAudio = used.Any(l => l.Layer.Effect == "music");
        NeedsScreen = used.Any(l => l.Layer.Effect == "screen");
        var most = Targets.Length == 0 ? 0 : Targets.Max(t => t.Device.LedCount);
        a = new Vector3[most];
        b = new Vector3[most];
    }
    static Vector3 Unpack(Rgb c) => new(c.R / 255f, c.G / 255f, c.B / 255f);

    public static float Level(Layer l, Signals live)
    {
        var v = l.Effect switch { "sensor" => live.Sensor?.Invoke(l.Source), "game" => live.Event?.Invoke(l.Source.Length > 0 ? l.Source : "health"), _ => 0 };
        if (v is not { } x || !double.IsFinite(x)) return l.Effect == "game" ? 1 : float.NaN;
        double low = l.Effect == "game" ? 0 : l.Low, high = l.Effect == "game" ? 100 : l.High;
        return (float)Math.Clamp((x - low) / Math.Max(.001, high - low), 0, 1);
    }

    /// <summary>Draws one frame. <paramref name="dt"/> is the time since the last one, in seconds.</summary>
    public void Frame(double dt, Signals live, float master)
    {
        foreach (var s in stacks.Values)
            s.Phase += dt * s.Layer.Speed;
        foreach (var t in Targets)
        {
            var n = t.Device.LedCount;
            var frame = a.AsSpan(0, n);
            frame.Clear();
            if (!t.Off)
            {
                foreach (var s in t.Layers)
                {
                    var l = s.Layer;
                    var next = b.AsSpan(0, n);
                    var at = l.Span ? t.Global : t.Local;
                    Effects.Render(s.Effect, s.Palette, at, next, s.Phase, (float)l.Scale, l.Reverse, live, Level(l, live));
                    float bright = (float)l.Brightness, opacity = (float)l.Opacity, from = (float)l.MaskStart, to = (float)l.MaskEnd;
                    for (var i = 0; i < n; i++)
                        if (at[i] >= from && at[i] <= to)
                            frame[i] = Effects.Blend(frame[i], next[i] * bright, l.Blend, opacity);
                }
                foreach (var (led, color) in t.Paint)
                    frame[led] = color;
            }
            for (var i = 0; i < n; i++)
            {
                var c = Vector3.Clamp(frame[i] * master, Vector3.Zero, Vector3.One) * 255 + new Vector3(.5f);
                var k = i * 3;
                t.Seen[k] = (byte)c.X; t.Seen[k + 1] = (byte)c.Y; t.Seen[k + 2] = (byte)c.Z;
                t.Wire[k] = t.Seen[k + t.Order[0]]; t.Wire[k + 1] = t.Seen[k + t.Order[1]]; t.Wire[k + 2] = t.Seen[k + t.Order[2]];
            }
        }
    }
}
