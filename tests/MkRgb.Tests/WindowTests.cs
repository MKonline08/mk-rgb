using System.Drawing;
using MkRgb.App;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

public class WindowTests
{
    static readonly Rectangle[] Screens = [new(0, 0, 2560, 1440), new(2560, 86, 1920, 1080)];
    static readonly Rectangle Window = new(100, 100, 1000, 700);
    static bool Covered(Rectangle window, params Rectangle[] above) => Sight.Covered(window, Screens, above);

    [Fact]
    public void AWindowIsCoveredOnlyWhenNothingOfItIsLeft()
    {
        Assert.False(Covered(Window));
        Assert.True(Covered(Window, Window));
        Assert.True(Covered(Window, Screens[0]));
        Assert.False(Covered(Window, new Rectangle(100, 100, 999, 700)));
        Assert.False(Covered(Window, new Rectangle(100, 101, 1000, 700)));
        Assert.False(Covered(Window, new Rectangle(300, 300, 200, 200)));
        Assert.False(Covered(Window, new Rectangle(1100, 100, 1000, 700)));
        Assert.False(Covered(Window, Rectangle.Empty));
    }
    [Fact]
    public void SeveralWindowsCanCoverItTogether()
    {
        Rectangle left = new(0, 0, 600, 1440), right = new(600, 0, 1960, 1440), middle = new(400, 0, 400, 1440);
        Assert.True(Covered(Window, left, right));
        Assert.False(Covered(Window, left, middle));
        Assert.True(Covered(Window, middle, right, left));
        // Four corners around a hole, and then the hole.
        Rectangle[] corners = [new(0, 0, 590, 440), new(590, 0, 900, 440), new(0, 440, 590, 900), new(610, 440, 900, 900)];
        Assert.False(Covered(Window, corners));
        Assert.True(Covered(Window, [.. corners, new(590, 440, 20, 900)]));
    }
    [Fact]
    public void PartsOutsideTheScreensDoNotCount()
    {
        Assert.True(Covered(new(-900, 100, 1000, 700), new Rectangle(0, 0, 100, 1440)));
        Assert.True(Covered(new(9000, 100, 1000, 700)));
        // Half on each screen: covering one half is not enough.
        Assert.False(Covered(new(2060, 200, 1000, 700), Screens[0]));
        Assert.True(Covered(new(2060, 200, 1000, 700), Screens));
    }
    [Fact]
    public async Task TheLightsKeepMovingWhileNobodySeesTheWindow()
    {
        Device d = new("a", "a", "", Capability.Rgb, 20, [], "", true, 6);
        var hub = new SimulatedRgb([d]) { NeedsDiscovery = false };
        var live = new Signals();
        using var inputs = new Inputs(live);
        using var lights = new Lights(hub, live, inputs) { Watching = true, Previews = true };
        int pictures = 0, previews = 0;
        lights.Picture += _ => pictures++;
        lights.PreviewPicture += _ => previews++;
        lights.Show(new(new() { Layers = [new() { Effect = "rainbow", Speed = 2 }] }, [d], new Dictionary<string, DeviceSetup>()), false);
        for (var i = 0; i < 250 && (pictures < 5 || previews < 3); i++) await Task.Delay(20);
        Assert.True(pictures >= 5 && previews >= 3);
        lights.Watching = false;
        await Task.Delay(150);
        int before = pictures, strips = previews, sent = hub.Writes;
        await Task.Delay(600);
        Assert.Equal(before, pictures);
        Assert.Equal(strips, previews);
        Assert.True(hub.Writes - sent > 10, $"Only {hub.Writes - sent} updates reached the lights");
        // Back again: the page gets a picture right away and what it asked for earlier goes on.
        lights.Watching = true;
        lights.Repeat();
        for (var i = 0; i < 250 && (pictures == before || previews == strips); i++) await Task.Delay(20);
        Assert.True(pictures > before && previews > strips);
    }
}
