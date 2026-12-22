using System.Numerics;

namespace MkRgb.Core;

/// <param name="Uses">Controls that matter for the effect, so the interface only shows those.</param>
public record EffectInfo(string Id, string Name, string Group, string[] Uses, string[] Colors, double Speed = .4, double Scale = 1);

/// <summary>Live values effects can react to. Written by the inputs, read by the render thread.</summary>
public sealed class Signals
{
    public const int Bands = 32, ScreenZones = 32;
    public readonly float[] Spectrum = new float[Bands];
    public float Bass;
    public readonly Vector3[] Screen = new Vector3[ScreenZones];
    public volatile Func<string, double>? Sensor;
    public volatile Func<string, double>? Event;
}

public static class Effects
{
    public static readonly EffectInfo[] All =
    [
        new("solid", "Solid", "Calm", ["colors1"], ["#FF5A1F"]),
        new("gradient", "Gradient", "Calm", ["colors", "span", "reverse"], ["#FF2D55", "#FFB01F"]),
        new("breathe", "Breathe", "Calm", ["colors", "speed"], ["#FF4A1F"], .35),
        new("fade", "Color fade", "Calm", ["colors", "speed"], ["#FF3B1F", "#FFB01F", "#1FC8FF"], .25),
        new("aurora", "Aurora", "Calm", ["colors", "speed", "scale", "span"], ["#1BFFA1", "#19A7FF", "#8B3DFF"], .35),
        new("wave", "Wave", "Motion", ["colors", "speed", "scale", "span", "reverse"], ["#FF2D1F", "#FF9A1F"]),
        new("rainbow", "Rainbow", "Motion", ["speed", "scale", "span", "reverse"], []),
        new("comet", "Comet", "Motion", ["colors", "speed", "scale", "span", "reverse"], ["#FFFFFF", "#22B8FF"], .5),
        new("scanner", "Scanner", "Motion", ["colors", "speed", "span"], ["#FF1F1F"], .5),
        new("ripple", "Ripple", "Motion", ["colors", "speed", "scale", "span", "reverse"], ["#1FE0FF", "#0B2A66"], .5),
        new("plasma", "Plasma", "Motion", ["colors", "speed", "scale", "span"], ["#FF1F8F", "#7A1FFF", "#1F6BFF"], .4),
        new("fire", "Fire", "Nature", ["colors", "speed", "span"], ["#3A0500", "#FF3B00", "#FFB01F", "#FFF1C2"], .6),
        new("sparkle", "Stars", "Nature", ["colors", "speed", "span"], ["#FFFFFF", "#8FC7FF"], .4),
        new("rain", "Rain", "Nature", ["colors", "speed", "span", "reverse"], ["#2FA8FF", "#0A2A55"], .5),
        new("lightning", "Lightning", "Nature", ["colors", "speed"], ["#DCE9FF", "#0A1230"], .5),
        new("heartbeat", "Heartbeat", "Nature", ["colors", "speed"], ["#FF1F3D"], .5),
        new("music", "Music", "Live", ["colors", "span"], ["#FF2D55", "#FFB01F", "#1FFFA1"]),
        new("screen", "Match screen", "Live", ["span"], []),
        new("sensor", "Temperature", "Live", ["colors", "source"], ["#1F8BFF", "#2BE58A", "#FFC21F", "#FF2D1F"]),
        new("game", "Game health", "Live", ["colors", "event"], ["#FF1F1F", "#FFC21F", "#2BE56A"]),
    ];
    static readonly string[] Ids = [.. All.Select(e => e.Id)];
    public static int IndexOf(string id) => Array.IndexOf(Ids, id);
    /// <summary>True when the picture can change without the user touching anything.</summary>
    public static bool IsAnimated(Layer l) => l.Effect is not ("solid" or "gradient") && !(l.Effect is "breathe" or "fade" or "wave" or "rainbow" && l.Speed <= 0);

    static float Hash(float n) { n = MathF.Sin(n * 127.1f + 11.7f) * 43758.547f; return n - MathF.Floor(n); }
    static float Noise(float x, float y)
    {
        float ix = MathF.Floor(x), iy = MathF.Floor(y), fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        var n = ix + iy * 57;
        return float.Lerp(float.Lerp(Hash(n), Hash(n + 1), fx), float.Lerp(Hash(n + 57), Hash(n + 58), fx), fy);
    }
    static float Frac(float x) => x - MathF.Floor(x);

    /// <summary>Color of every LED for one layer. <paramref name="at"/> holds positions from 0 to 1. Never allocates.</summary>
    public static void Render(int effect, Palette pal, ReadOnlySpan<float> at, Span<Vector3> to, double phase, float scale, bool reverse, Signals live, float level)
    {
        // Doubles keep long sessions smooth; a float phase would visibly step after a few days.
        var p = (float)(phase % 4096);
        var beat = (int)Math.Floor(phase);
        var f = (float)(phase - beat);
        switch (Ids[effect])
        {
            case "solid": to.Fill(pal.Stop(0)); break;
            case "gradient": for (var i = 0; i < to.Length; i++) to[i] = pal.Open(reverse ? 1 - at[i] : at[i]); break;
            case "breathe":
                {
                    var s = .5f - .5f * MathF.Cos(f * MathF.Tau);
                    to.Fill(pal.Stop(beat) * (.04f + .96f * s * s));
                    break;
                }
            case "fade": to.Fill(pal.Loop((float)(phase / pal.Colors % 1))); break;
            case "wave": for (var i = 0; i < to.Length; i++) to[i] = pal.Loop((reverse ? 1 - at[i] : at[i]) * scale - p); break;
            case "rainbow": for (var i = 0; i < to.Length; i++) to[i] = Palette.Rainbow.Loop((reverse ? 1 - at[i] : at[i]) * scale - p); break;
            case "comet":
                for (var i = 0; i < to.Length; i++)
                {
                    var d = Frac(p - (reverse ? 1 - at[i] : at[i]) * scale);
                    to[i] = pal.Open(MathF.Min(1, d * 2.2f)) * MathF.Exp(-d * 5.5f);
                }
                break;
            case "scanner":
                {
                    var tri = 1 - MathF.Abs(f * 2 - 1);
                    var head = tri * tri * (3 - 2 * tri);
                    for (var i = 0; i < to.Length; i++) { var d = (at[i] - head) / .13f; to[i] = pal.Open(at[i]) * MathF.Exp(-d * d); }
                    break;
                }
            case "ripple":
                for (var i = 0; i < to.Length; i++) { var d = MathF.Abs(at[i] - .5f) * 2 * scale; to[i] = pal.Loop(reverse ? d + p : d - p); }
                break;
            case "aurora":
                for (var i = 0; i < to.Length; i++)
                {
                    var x = at[i] * 2.4f * scale;
                    var glow = Noise(x * 1.7f + p * .9f, p * .55f + 40);
                    to[i] = pal.Loop(Noise(x + p * .35f, p * .4f) * 1.2f) * (.12f + .88f * glow * glow * (3 - 2 * glow));
                }
                break;
            case "plasma":
                for (var i = 0; i < to.Length; i++)
                {
                    var x = at[i] * scale;
                    to[i] = pal.Loop((MathF.Sin(x * 5 + p * 2) + MathF.Sin(x * 8.3f - p * 2.7f) + MathF.Sin((x + MathF.Sin(p * .7f)) * 6)) / 6 + .5f);
                }
                break;
            case "fire":
                for (var i = 0; i < to.Length; i++)
                {
                    var heat = .62f * Noise(at[i] * 5 - p * 1.1f, p * 3.2f) + .38f * Noise(at[i] * 13 + 9, p * 7.5f);
                    heat = Math.Clamp((heat - .18f) * 1.45f, 0, 1);
                    to[i] = pal.Open(heat) * (.25f + .75f * heat);
                }
                break;
            case "sparkle":
                for (var i = 0; i < to.Length; i++)
                {
                    var seed = MathF.Round(at[i] * 997);
                    var t = p * (.6f + .8f * Hash(seed)) + Hash(seed + 31) * 7;
                    var star = Hash(seed + MathF.Floor(t) * 3.7f) > .45f ? MathF.Pow(MathF.Sin(Frac(t) * MathF.PI), 6) : 0;
                    to[i] = pal.Open(Hash(seed + 71)) * (.03f + .97f * star);
                }
                break;
            case "rain":
                for (var i = 0; i < to.Length; i++)
                {
                    var x = reverse ? 1 - at[i] : at[i];
                    float sum = 0;
                    for (var k = 0; k < 3; k++)
                    {
                        var d = Frac(p * (.7f + .33f * k) + k * .37f - x);
                        sum = MathF.Max(sum, MathF.Exp(-d * 14));
                    }
                    to[i] = Vector3.Lerp(pal.Open(1), pal.Open(0), sum);
                }
                break;
            case "lightning":
                {
                    var on = Hash(beat * 1.31f) > .35f;
                    var start = Hash(beat * 2.7f) * .6f;
                    var t = f - start;
                    var flash = on && t > 0 ? MathF.Exp(-t * 11) * (.55f + .45f * Hash(MathF.Floor(t * 26) + beat)) : 0;
                    var center = Hash(beat * 5.9f);
                    for (var i = 0; i < to.Length; i++)
                        to[i] = Vector3.Lerp(pal.Open(1), pal.Open(0), Math.Clamp(flash * (1.3f - MathF.Abs(at[i] - center)), 0, 1));
                    break;
                }
            case "heartbeat":
                {
                    static float Bump(float x) => MathF.Exp(-x * x);
                    var s = Bump((f - .15f) / .05f) + .7f * Bump((f - .36f) / .07f);
                    to.Fill(pal.Stop(beat) * MathF.Min(1, .05f + s));
                    break;
                }
            case "music":
                for (var i = 0; i < to.Length; i++)
                {
                    var b = at[i] * (Signals.Bands - 1);
                    var k = Math.Min((int)b, Signals.Bands - 2);
                    var v = float.Lerp(live.Spectrum[k], live.Spectrum[k + 1], b - k);
                    to[i] = pal.Open(at[i]) * Math.Clamp(.04f + v + live.Bass * .25f, 0, 1);
                }
                break;
            case "screen":
                for (var i = 0; i < to.Length; i++) to[i] = live.Screen[Math.Clamp((int)(at[i] * Signals.ScreenZones), 0, Signals.ScreenZones - 1)];
                break;
            default: to.Fill(float.IsNaN(level) ? Vector3.Zero : pal.Open(level)); break; // sensor, game
        }
    }
    public static Vector3 Blend(Vector3 under, Vector3 over, BlendMode mode, float opacity) => Vector3.Lerp(under, mode switch
    {
        BlendMode.Add => Vector3.Min(under + over, Vector3.One),
        BlendMode.Multiply => under * over,
        BlendMode.Screen => Vector3.One - (Vector3.One - under) * (Vector3.One - over),
        _ => over
    }, opacity);
}
