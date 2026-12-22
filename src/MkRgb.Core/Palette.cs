using System.Numerics;

namespace MkRgb.Core;

/// <summary>
/// A 256-step color ramp blended in OKLab, so a red to blue fade passes through clean purples instead of grey.
/// Building it once means each LED costs one table lookup per frame.
/// </summary>
public sealed class Palette
{
    public const int Size = 256;
    readonly Vector3[] open = new Vector3[Size], loop = new Vector3[Size];
    public int Colors { get; }
    public static readonly Palette Rainbow = MakeRainbow();
    Palette() => Colors = 6;
    public Palette(IReadOnlyList<string> hex)
    {
        var stops = hex.Select(h => ToLab(Rgb.Parse(h))).ToArray();
        if (stops.Length == 0) stops = [ToLab(default)];
        Colors = stops.Length;
        for (var i = 0; i < Size; i++)
        {
            var a = i / (float)(Size - 1) * (stops.Length - 1);
            var k = Math.Min((int)a, stops.Length - 1);
            open[i] = FromLab(Vector3.Lerp(stops[k], stops[Math.Min(k + 1, stops.Length - 1)], a - k));
            var b = i / (float)Size * stops.Length;
            k = (int)b;
            loop[i] = FromLab(Vector3.Lerp(stops[k], stops[(k + 1) % stops.Length], b - k));
        }
    }
    static Palette MakeRainbow()
    {
        var p = new Palette();
        for (var i = 0; i < Size; i++)
        {
            var h = i / (float)Size * 6;
            var x = 1 - Math.Abs(h % 2 - 1);
            p.loop[i] = p.open[i] = (int)h switch { 0 => new(1, x, 0), 1 => new(x, 1, 0), 2 => new(0, 1, x), 3 => new(0, x, 1), 4 => new(x, 0, 1), _ => new(1, 0, x) };
        }
        return p;
    }
    /// <summary>End to end: 0 is the first color, 1 is the last.</summary>
    public Vector3 Open(float t) => open[Math.Clamp((int)(t * (Size - 1) + .5f), 0, Size - 1)];
    /// <summary>Wraps around, for moving patterns.</summary>
    public Vector3 Loop(float t) => loop[(int)((t - MathF.Floor(t)) * Size) & (Size - 1)];
    /// <summary>One exact color, not a blend.</summary>
    public Vector3 Stop(int i) => Colors == 1 ? open[0] : open[(int)MathF.Round((float)((i % Colors + Colors) % Colors) / (Colors - 1) * (Size - 1))];

    static float Lin(float c) => c <= .04045f ? c / 12.92f : MathF.Pow((c + .055f) / 1.055f, 2.4f);
    static float Gam(float c) => c <= .0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - .055f;
    static Vector3 ToLab(Rgb c)
    {
        float r = Lin(c.R / 255f), g = Lin(c.G / 255f), b = Lin(c.B / 255f);
        var l = MathF.Cbrt(.4122214708f * r + .5363325363f * g + .0514459929f * b);
        var m = MathF.Cbrt(.2119034982f * r + .6806995451f * g + .1073969566f * b);
        var s = MathF.Cbrt(.0883024619f * r + .2817188376f * g + .6299787005f * b);
        return new(.2104542553f * l + .7936177850f * m - .0040720468f * s, 1.9779984951f * l - 2.4285922050f * m + .4505937099f * s, .0259040371f * l + .7827717662f * m - .8086757660f * s);
    }
    static Vector3 FromLab(Vector3 c)
    {
        float l = c.X + .3963377774f * c.Y + .2158037573f * c.Z, m = c.X - .1055613458f * c.Y - .0638541728f * c.Z, s = c.X - .0894841775f * c.Y - 1.2914855480f * c.Z;
        l *= l * l; m *= m * m; s *= s * s;
        return Vector3.Clamp(new(Gam(4.0767416621f * l - 3.3077115913f * m + .2309699292f * s), Gam(-1.2684380046f * l + 2.6097574011f * m - .3413193965f * s), Gam(-.0041960863f * l - .7034186147f * m + 1.7076147010f * s)), Vector3.Zero, Vector3.One);
    }
}
