using MkRgb.App;
using MkRgb.Hardware;

namespace MkRgb.Tests;

public class ComfortTests
{
    [Theory]
    [InlineData("Ctrl+Alt+M", 3u, 0x4Du), InlineData("ctrl + shift + F5", 6u, 0x74u), InlineData("Win+Alt+Up", 9u, 0x26u), InlineData("F13", 0u, 0x7Cu), InlineData("Alt+7", 1u, 0x37u)]
    public void ShortcutsAreRead(string text, uint modifiers, uint key) => Assert.Equal((modifiers, key), Shortcuts.Parse(text));
    [Theory]
    [InlineData(""), InlineData("M"), InlineData("Shift+M"), InlineData("Ctrl"), InlineData("Ctrl+A+B"), InlineData("Ctrl+F99"), InlineData("Ctrl+Nope")]
    public void UnusableShortcutsAreRefused(string text) => Assert.Null(Shortcuts.Parse(text));

    [Theory]
    [InlineData("v1.2.0", "1.1.9", true), InlineData("1.1.0", "1.1.0", false), InlineData("v0.9", "1.0.0", false), InlineData("v1.10.0", "1.9.0", true), InlineData("v2.0.0-beta", "1.0.0", true), InlineData("nightly", "1.0.0", false)]
    public void OnlyANewerReleaseIsAnUpdate(string tag, string current, bool newer) => Assert.Equal(newer, Updates.Read($$"""{"tag_name":"{{tag}}"}""", current).Newer);

    [Fact]
    public void OnlyChangesNobodyCanSeeAreHeldBack()
    {
        Assert.True(Lights.Alike([10, 0, 255], [11, 1, 252]));
        Assert.False(Lights.Alike([10, 0, 255], [12, 0, 255]));
        Assert.False(Lights.Alike([0, 0, 0], [0, 0, 2]));
        Assert.False(Lights.Alike([200, 0, 0], [204, 0, 0]));
    }
    [Fact]
    public void QuickSensorReadsKeepEverySensor()
    {
        // Runs on whatever hardware is there. Skipping the slow readings must never lose a sensor or a temperature.
        using var s = new Sensors { SlowEvery = TimeSpan.Zero, DrivesEvery = TimeSpan.Zero };
        s.Read();
        var full = s.Read();
        s.SlowEvery = s.DrivesEvery = TimeSpan.FromHours(1);
        var quick = s.Read();
        Assert.Equal(full.Sensors.Select(x => x.Id), quick.Sensors.Select(x => x.Id));
        foreach (var (a, b) in full.Sensors.Zip(quick.Sensors).Where(x => x.First.Kind is Core.SensorKind.Temperature or Core.SensorKind.Fan or Core.SensorKind.Power)) Assert.Equal(a.Value is null, b.Value is null);
    }
}
