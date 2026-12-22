using System.Numerics;
using MkRgb.Core;

namespace MkRgb.Tests;

public class EffectTests
{
    static Device Device(string id, int leds, params Zone[] zones) => new(id, id, "", Capability.Rgb, leds, [.. zones], "", true, 0);
    static readonly Signals Live = new() { Sensor = _ => 60, Event = _ => 50 };
    static Scene Of(Layer l) => new() { Layers = [l] };
    static byte[] Draw(Layer l, double seconds = 0, int leds = 12) { var r = new Renderer(Of(l), [Device("a", leds)], new Dictionary<string, DeviceSetup>()); r.Frame(seconds, Live, 1); return r.Targets[0].Seen; }

    [Fact]
    public void EveryEffectStaysInRangeForEveryInput()
    {
        var at = Enumerable.Range(0, 64).Select(i => i / 63f).ToArray();
        var to = new Vector3[64];
        for (var e = 0; e < Effects.All.Length; e++)
            foreach (var phase in new[] { 0, .001, 1, 17.31, 123456.789, 1e9 })
                foreach (var scale in new[] { .25f, 1, 5 })
                    foreach (var level in new[] { 0, .5f, 1, float.NaN })
                        foreach (var colors in new string[][] { [], ["#FFFFFF"], ["#000000"], ["#FF0000", "#00FF00", "#0000FF"] })
                        {
                            Effects.Render(e, new(colors), at, to, phase, scale, true, Live, level);
                            Assert.All(to, c => Assert.True(float.IsFinite(c.X + c.Y + c.Z) && c.X >= -1e-4f && c.Y >= -1e-4f && c.Z >= -1e-4f, $"{Effects.All[e].Id} gave {c}"));
                        }
    }
    [Fact]
    public void AnimatedEffectsMoveAndStillOnesDoNot()
    {
        foreach (var e in Effects.All)
        {
            var l = new Layer { Effect = e.Id, Colors = [.. e.Colors], Speed = 1 };
            var r = new Renderer(Of(l), [Device("a", 24)], new Dictionary<string, DeviceSetup>());
            var seen = new HashSet<string>();
            for (var i = 0; i < 400; i++) { r.Frame(.05, Live, 1); seen.Add(Convert.ToHexString(r.Targets[0].Seen)); }
            if (e.Id is "music" or "screen" or "sensor" or "game") continue; // These follow live input, which is constant here.
            Assert.True(r.Animated == seen.Count > 1, $"{e.Id}: animated={r.Animated}, {seen.Count} different pictures");
        }
    }
    [Theory]
    [InlineData("#FF0000")]
    [InlineData("#12AB9F")]
    [InlineData("#FFFFFF")]
    [InlineData("#000000")]
    public void SolidGivesExactlyTheChosenColor(string hex) { var p = Draw(new() { Effect = "solid", Colors = [hex] }); for (var i = 0; i < p.Length; i += 3) Assert.Equal(hex, $"#{p[i]:X2}{p[i + 1]:X2}{p[i + 2]:X2}"); }
    [Fact]
    public void GradientEndsMatchTheChosenColors()
    {
        var p = new Palette(["#FF0000", "#0000FF"]);
        Assert.True(Vector3.Distance(p.Open(0), new(1, 0, 0)) < .01f);
        Assert.True(Vector3.Distance(p.Open(1), new(0, 0, 1)) < .01f);
    }
    [Fact]
    public void ColorOrderChangesOnlyWhatTheDeviceReceives()
    {
        var r = new Renderer(Of(new() { Effect = "solid", Colors = ["#0A141E"] }), [Device("a", 1)], new Dictionary<string, DeviceSetup> { ["a"] = new() { ColorOrder = "GRB" } });
        r.Frame(0, Live, 1);
        Assert.Equal(new byte[] { 10, 20, 30 }, r.Targets[0].Seen);
        Assert.Equal(new byte[] { 20, 10, 30 }, r.Targets[0].Wire);
    }
    [Fact]
    public void PaintOwnLooksAndSwitchedOffDevicesWork()
    {
        var s = Of(new() { Effect = "solid", Colors = ["#FF0000"] });
        s.Own["b"] = new() { Effect = "solid", Colors = ["#00FF00"] };
        s.Paint["a"] = new() { [1] = "#0000FF", [99] = "#FFFFFF" };
        var r = new Renderer(s, [Device("a", 2), Device("b", 1), Device("c", 1)], new Dictionary<string, DeviceSetup> { ["c"] = new() { Off = true } });
        r.Frame(0, Live, 1);
        Assert.Equal(new byte[] { 255, 0, 0, 0, 0, 255 }, r.Targets[0].Seen);
        Assert.Equal(new byte[] { 0, 255, 0 }, r.Targets[1].Seen);
        Assert.Equal(new byte[3], r.Targets[2].Seen);
        r.Frame(0, Live, 0);
        Assert.All(r.Targets, t => Assert.All(t.Seen, v => Assert.Equal(0, v)));
    }
    [Fact]
    public void ChangingAColorDoesNotRestartTheAnimation()
    {
        var l = new Layer { Effect = "comet", Speed = 1 };
        var a = new Renderer(Of(l), [Device("a", 30)], new Dictionary<string, DeviceSetup>()); a.Frame(1.234, Live, 1);
        var b = new Renderer(Of(l with { }), [Device("a", 30)], new Dictionary<string, DeviceSetup>(), a); b.Frame(0, Live, 1);
        Assert.Equal(a.Targets[0].Seen, b.Targets[0].Seen);
    }
    [Fact]
    public void DrawingAllocatesNothing()
    {
        foreach (var e in Effects.All)
        {
            var r = new Renderer(Of(new() { Effect = e.Id, Colors = [.. e.Colors], Source = "x" }), [Device("a", 200)], new Dictionary<string, DeviceSetup>());
            for (var i = 0; i < 50; i++) r.Frame(.016, Live, 1);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 200; i++) r.Frame(.016, Live, 1);
            Assert.True(GC.GetAllocatedBytesForCurrentThread() == before, $"{e.Id} allocated {GC.GetAllocatedBytesForCurrentThread() - before} bytes");
        }
    }
    [Fact] public void EveryPresetIsValid() => Assert.All(Presets.Make(), SettingsStore.Validate);
}
