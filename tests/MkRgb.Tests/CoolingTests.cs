using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

/// <summary>Fan safety. These carry over from the first version unchanged.</summary>
public class CoolingTests
{
    static SensorSample Temperature(double? t, DateTimeOffset now) => new("cpu", "CPU", SensorKind.Temperature, t, "°C", now, "test");
    [Fact]
    public void ValidatedStopDoesNotLingerBelowMinimumRunningDuty()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { ChannelId = "fan", AllowStop = true, Calibrated = true, Hysteresis = 0, Minimum = 30, StartDuty = 45, FallPerSecond = 10, Sources = [new() { SensorId = "cpu", Points = [new(30, 0), new(50, 40), new(85, 100)] }] };
        var engine = new CoolingEngine();
        Assert.Equal(45, engine.Evaluate(p, [Temperature(50, now)], now));
        Assert.Equal(35, engine.Evaluate(p, [Temperature(30, now.AddSeconds(1))], now.AddSeconds(1)));
        Assert.Equal(0, engine.Evaluate(p, [Temperature(30, now.AddSeconds(2))], now.AddSeconds(2)));
        Assert.Equal(45, engine.Evaluate(p, [Temperature(50, now.AddSeconds(3))], now.AddSeconds(3)));
    }
    [Fact]
    public void PumpNeverStopsEvenWithImportedStopFlag()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { Pump = true, AllowStop = true, Calibrated = true, Minimum = 70, StartDuty = 85, Sources = [new() { SensorId = "cpu", Points = [new(30, 0), new(85, 100)] }] };
        Assert.Equal(85, new CoolingEngine().Evaluate(p, [Temperature(20, now)], now));
    }
    [Fact]
    public void FutureSensorTimestampTriggersFallback()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(100, new CoolingEngine().Evaluate(new()
        {
            Sources = [new() { SensorId = "cpu" }]
        }, [Temperature(30, now.AddSeconds(5))], now));
    }
    [Theory]
    [InlineData(20, 30)]
    [InlineData(40, 40)]
    [InlineData(60, 60)]
    [InlineData(90, 100)]
    public void CurveInterpolates(double temperature, double expected) => Assert.Equal(expected, CoolingEngine.Interpolate([new(30, 30), new(50, 50), new(80, 80), new(90, 100)], temperature));
    [Fact] public void DuplicateTemperaturesAreRejected() => Assert.Throws<InvalidDataException>(() => CoolingEngine.Interpolate([new(30, 30), new(30, 70)], 40));
    [Fact]
    public void StaleSensorImmediatelyForcesFullCooling()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { ChannelId = "f", Sources = [new() { SensorId = "cpu" }] };
        var engine = new CoolingEngine();
        _ = engine.Evaluate(p, [Temperature(30, now)], now);
        Assert.Equal(100, engine.Evaluate(p, [Temperature(30, now.AddSeconds(-10))], now.AddSeconds(1)));
    }
    [Fact]
    public void ManualModeRetainsTemperatureProtection()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { Manual = true, ManualDuty = 30, Sources = [new() { SensorId = "cpu" }] };
        Assert.Equal(100, new CoolingEngine().Evaluate(p, [Temperature(95, now)], now));
    }
    [Fact]
    public void CoolingRampLimitsDownwardChanges()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { ChannelId = "f", FallPerSecond = 5, Sources = [new() { SensorId = "cpu" }] };
        var engine = new CoolingEngine();
        Assert.Equal(100, engine.Evaluate(p, [Temperature(90, now)], now));
        Assert.Equal(95, engine.Evaluate(p, [Temperature(30, now.AddSeconds(1))], now.AddSeconds(1)));
    }
    [Fact]
    public void HysteresisPreventsSmallDownwardOscillation()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { ChannelId = "f", Hysteresis = 3, Sources = [new() { SensorId = "cpu" }] };
        var e = new CoolingEngine();
        var initial = e.Evaluate(p, [Temperature(60, now)], now);
        Assert.Equal(initial, e.Evaluate(p, [Temperature(59, now.AddSeconds(1))], now.AddSeconds(1)));
    }
    [Fact]
    public void HysteresisStillLowersDutyWhenCoolingSlowly()
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { ChannelId = "f", Hysteresis = 3, Sources = [new() { SensorId = "cpu" }] };
        var e = new CoolingEngine();
        var initial = e.Evaluate(p, [Temperature(70, now)], now);
        var duty = initial;
        // Cool by 0.5 °C per second: every single step is inside the 3 °C band.
        for (var i = 1; i <= 40; i++)
            duty = e.Evaluate(p, [Temperature(70 - i * .5, now.AddSeconds(i))], now.AddSeconds(i));
        Assert.True(duty < initial, $"Duty stayed at {duty}% after cooling from 70 °C to 50 °C.");
    }
    [Theory]
    [InlineData(MixMode.Maximum, 70)]
    [InlineData(MixMode.Average, 50)]
    public void MixCombinesCurveOutputs(MixMode mix, double expected)
    {
        var now = DateTimeOffset.UtcNow;
        var p = new FanPolicy { Mix = mix, Sources = [new() { SensorId = "cpu", Points = [new(0, 30), new(100, 30)] }, new() { SensorId = "gpu", Points = [new(0, 70), new(100, 70)] }] };
        Assert.Equal(expected, new CoolingEngine().Evaluate(p, [Temperature(40, now), new("gpu", "GPU", SensorKind.Temperature, 40, "°C", now, "gpu")], now));
    }
    [Fact]
    public async Task FramingRejectsOversizedMessages()
    {
        using var stream = new MemoryStream(BitConverter.GetBytes(4_000_001));
        await Assert.ThrowsAsync<InvalidDataException>(() => Framing.Read(stream, CancellationToken.None));
    }
    [Fact]
    public async Task FramingRoundTripsUnicode()
    {
        using var stream = new MemoryStream();
        await Framing.Write(stream, "温度 · 40 °C", CancellationToken.None);
        stream.Position = 0;
        Assert.Equal("温度 · 40 °C", await Framing.Read(stream, CancellationToken.None));
    }
}
