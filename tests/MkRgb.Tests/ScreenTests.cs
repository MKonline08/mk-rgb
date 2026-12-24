using System.Drawing;
using MkRgb.App;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

public class ScreenTests
{
    static readonly ScreenFacts Facts = new(61, 48, 42, 77, new(2026, 1, 2, 10, 9, 36), false, [.. Enumerable.Repeat(.6f, Signals.Bands)], .5f);
    static readonly Cooler Elite = new("0000:0001", "Test cooler", true, new(320, 320, true, "test"));

    static (int Bright, HashSet<int> Colors) Look(Bitmap b)
    {
        var bright = 0; HashSet<int> colors = [];
        for (var y = 0; y < b.Height; y += 5) for (var x = 0; x < b.Width; x += 5) { var c = b.GetPixel(x, y); bright = Math.Max(bright, Math.Max(c.R, Math.Max(c.G, c.B))); colors.Add(c.ToArgb()); }
        return (bright, colors);
    }
    [Theory]
    [InlineData(480, 480)]
    [InlineData(640, 480)]
    [InlineData(480, 640)]
    [InlineData(132, 132)]
    public void EveryLookDrawsAPictureOnEveryKindOfScreen(int width, int height)
    {
        foreach (var look in ScreenLooks.All)
        {
            using var p = new ScreenPainter(width, height) { Sketch = true };
            for (var i = 0; i < 20; i++) p.Draw(new() { Look = look.Id }, look.Colors, Facts, 5 + i * .1);
            var b = p.Draw(new() { Look = look.Id }, look.Colors, Facts, 7.1);
            Assert.Equal((width, height), (b.Width, b.Height));
            var (bright, colors) = Look(b);
            if (look.Id == "off") Assert.Equal(0, bright);
            else { Assert.True(bright > 90, $"{look.Id} is dark"); Assert.True(colors.Count > 2, $"{look.Id} is empty"); }
        }
    }
    [Fact]
    public void PaintersOnDifferentThreadsDoNotDisturbEachOther()
    {
        // The editor asks for pictures while the cooler gets its own.
        string All()
        {
            var sums = new System.Text.StringBuilder(); using var p = new ScreenPainter(240, 240) { Sketch = true };
            foreach (var look in ScreenLooks.All) { using var m = new MemoryStream(); p.Draw(new() { Look = look.Id }, look.Colors, Facts, 5).Save(m, System.Drawing.Imaging.ImageFormat.Bmp); sums.AppendLine(look.Id + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(m.ToArray()))); }
            return sums.ToString();
        }
        var alone = All(); var together = new string[24]; Parallel.For(0, together.Length, new() { MaxDegreeOfParallelism = 6 }, n => together[n] = All()); Assert.All(together, x => Assert.Equal(alone, x));
    }
    [Fact]
    public void ALookUsesTheColorsItIsGiven()
    {
        foreach (var id in new[] { "reactor", "music" })
        {
            using var p = new ScreenPainter(200, 200);
            long red = 0, blue = 0;
            var b = p.Draw(new() { Look = id }, ["#FF0000", "#C00000"], Facts, 9);
            for (var y = 0; y < 200; y += 4) for (var x = 0; x < 200; x += 4) { red += b.GetPixel(x, y).R; blue += b.GetPixel(x, y).B; }
            Assert.True(red > blue * 2, id);
        }
    }
    [Fact]
    public void MissingReadingsAndABrokenPictureNeverStopTheScreen()
    {
        var none = new ScreenFacts(double.NaN, double.NaN, double.NaN, double.NaN, DateTime.Now, true, new float[Signals.Bands], 0);
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "not a picture");
            using var p = new ScreenPainter(240, 240) { Sketch = true };
            foreach (var look in ScreenLooks.All) for (var t = 0; t < 3; t++) p.Draw(new() { Look = look.Id }, look.Colors, none, t, look.Id == "picture" ? file : null);
        }
        finally { File.Delete(file); }
    }
    [Fact]
    public void AnOwnPictureFillsTheScreenAndAGifMoves()
    {
        // A GIF of two pictures, first red and then blue, 100 ms each.
        const string size = "01000100", pause = "21F904000A000000", at = "2C00000000";
        var gif = Convert.FromHexString("474946383961" + size + "F00000" + "FF0000" + "0000FF" + pause + at + size + "00" + "0202440100" + pause + at + size + "00" + "02024C0100" + "3B");
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(file, gif);
            using var p = new ScreenPainter(160, 120);
            var speed = new ScreenSetup { Look = "picture", Speed = .5 };
            var a = p.Draw(speed, [], Facts, .02, file).GetPixel(80, 60);
            var b = p.Draw(speed, [], Facts, .12, file).GetPixel(80, 60);
            Assert.True(a.R > 200 && a.B < 60, a.ToString());
            Assert.True(b.B > 200 && b.R < 60, b.ToString());
        }
        finally { File.Delete(file); }
    }
    [Fact]
    public void PicturesArePackedTheWayAScreenWants()
    {
        byte[] bgr = [0, 0, 255, 255, 0, 0, 0, 255, 0]; // red, blue, green
        Assert.Equal<byte>([0x00, 0xF8, 0x1F, 0x00, 0xE0, 0x07], ScreenPixels.Pack(bgr, 3, ScreenFormat.Rgb565));
        Assert.Equal<byte>([0xF8, 0x00, 0x00, 0x1F, 0x07, 0xE0], ScreenPixels.Pack(bgr, 3, ScreenFormat.Rgb565Swapped));
        Assert.Equal(bgr, ScreenPixels.Pack(bgr, 3, ScreenFormat.Bgr888));
    }
    [Fact]
    public void ATurnedCoolerGetsATurnedPicture()
    {
        using var b = new Bitmap(4, 2, System.Drawing.Imaging.PixelFormat.Format24bppRgb); b.SetPixel(0, 0, Color.Red);
        using var jpeg = new Jpeg();
        static int Red(byte[] d) => Enumerable.Range(0, d.Length / 3).Single(i => d[i * 3 + 2] == 255);
        Assert.Equal(0, Red(CoolerScreens.Encode(b, 0, ScreenFormat.Bgr888, jpeg)));
        Assert.Equal(1, Red(CoolerScreens.Encode(b, 90, ScreenFormat.Bgr888, jpeg))); // now 2 wide: top right
        Assert.Equal(7, Red(CoolerScreens.Encode(b, 180, ScreenFormat.Bgr888, jpeg)));
        Assert.Equal(6, Red(CoolerScreens.Encode(b, 270, ScreenFormat.Bgr888, jpeg)));
        Assert.Equal(Color.Red.ToArgb(), b.GetPixel(0, 0).ToArgb()); // the picture itself stays as it was
    }
    [Fact]
    public void TheScreenIsLeftAloneUntilALookIsChosenAndGivenBackAfterwards()
    {
        PretendScreen? link = null; var opened = 0;
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => Facts, c => { opened++; return link = new(c.Screen!); });
        void Show(string look, bool dark = false) => screens.Show(new(Elite, new() { Look = look }, ScreenLooks.Find(look)?.Colors ?? [], null, dark));
        Show("");
        screens.Watch(true, false); // Somebody looks at the 3D view, which shows an example.
        Thread.Sleep(400);
        Assert.Equal(0, opened);
        screens.Watch(false, false);
        Show("reactor");
        Assert.True(SpinWait.SpinUntil(() => link?.Shown > 8, 4000)); // It moves although nobody looks at the window.
        var previous = link!.Last;
        Assert.NotNull(ScreenLooks.Find("gauge"));
        Show("gauge");
        Assert.True(SpinWait.SpinUntil(() => !ReferenceEquals(previous, link.Last), 2000));
        Show("reactor", dark: true); // The lights went off.
        Thread.Sleep(300);
        using (var b = new Bitmap(new MemoryStream(link!.Last))) Assert.True(Look(b).Bright < 12);
        Assert.Equal((320, 320), Size(link.Last));
        Show("");
        Assert.True(SpinWait.SpinUntil(() => link.Left, 2000));
        Assert.Equal(1, opened);
    }
    [Fact]
    public void AStillPictureIsOnlyRepeatedAsOftenAsTheCoolerNeeds()
    {
        PretendScreen? link = null;
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => Facts, c => link = new(c.Screen!));
        screens.Show(new(Elite, new() { Look = "off" }, [], null, false));
        Thread.Sleep(2500);
        Assert.InRange(link!.Shown, 2, 4);
    }
    [Fact]
    public void AScreenThatFailsIsTriedAgainWithoutStoppingAnything()
    {
        var tries = 0;
        using var inputs = new Inputs(new());
        using var screens = new CoolerScreens(new(), inputs, () => Facts, c => { tries++; throw new IOException("busy"); });
        screens.Show(new(Elite, new() { Look = "reactor" }, ScreenLooks.Find("reactor")!.Colors, null, false));
        Assert.True(SpinWait.SpinUntil(() => screens.Problem != null, 2000));
        Thread.Sleep(300);
        Assert.Equal(1, tries); // Not again right away.
        screens.Show(new(Elite, new(), [], null, false));
        Assert.True(SpinWait.SpinUntil(() => screens.Problem is null, 2000));
    }
    static (int, int) Size(byte[] jpeg) { using var b = new Bitmap(new MemoryStream(jpeg)); return (b.Width, b.Height); }

    [Fact]
    public void SettingsForAScreenAreChecked()
    {
        SettingsStore.Validate(new ScreenSetup { Look = "core", Colors = ["#112233"], Turn = 270, Picture = "ab12.gif" });
        foreach (var bad in new ScreenSetup[] { new() { Look = "nope" }, new() { Turn = 45 }, new() { Speed = 2 }, new() { Picture = @"..\studio.json" }, new() { Picture = @"C:\x.png" }, new() { Colors = [.. Enumerable.Repeat("#112233", 7)] } })
            Assert.Throws<InvalidDataException>(() => SettingsStore.Validate(bad));
        Assert.Throws<FormatException>(() => SettingsStore.Validate(new ScreenSetup { Colors = ["red"] }));
    }
    [Fact]
    public void AScreenCanFollowTheColorsOfTheLights()
    {
        var scene = new Scene { Layers = [new() { Effect = "wave", Colors = ["#010203", "#040506"] }] };
        Assert.Equal(["#010203", "#040506"], ScreenLooks.Colors(new() { Look = "reactor", Match = true }, scene));
        Assert.Equal(ScreenLooks.Find("reactor")!.Colors, ScreenLooks.Colors(new() { Look = "reactor" }, scene));
        Assert.Equal(["#0A0B0C"], ScreenLooks.Colors(new() { Look = "reactor", Colors = ["#0A0B0C"] }, scene));
        Assert.Empty(ScreenLooks.Colors(new() { Look = "reactor", Match = true }, new() { Layers = [new() { Effect = "rainbow", Colors = [] }] })); // the rainbow itself
    }
}
public class RigTests
{
    static Device Part(string id, string name) => new(id, name, "", Capability.Monitor, 0, []);
    static HardwareSnapshot Pc(params Device[] parts) => new([.. parts], [], [], [], DateTimeOffset.UtcNow);

    [Fact]
    public void ThePartsOfThePcAreRead()
    {
        var rig = Rig.Read(Pc(Part("/motherboard", "ASUS TUF GAMING B650-PLUS WIFI"), Part("/ram", "Total Memory"), Part("/memory/dimm/1", "Stick"), Part("/memory/dimm/3", "Stick"), Part("/gpu-amd/0", "AMD Radeon(TM) Graphics"), Part("/gpu-nvidia/0", "NVIDIA GeForce RTX 3060 Ti")), [], []);
        Assert.Equal("ASUS TUF GAMING B650-PLUS WIFI", rig.Board);
        Assert.Equal("NVIDIA GeForce RTX 3060 Ti", rig.Card);
        Assert.False(rig.NoCard);
        Assert.Equal(2, rig.Sticks);
        Assert.Null(rig.Cooler);
    }
    [Theory]
    [InlineData("/gpu-amd/0", "AMD Radeon(TM) Graphics", true)]
    [InlineData("/gpu-amd/0", "AMD Radeon Graphics", true)]
    [InlineData("/gpu-amd/0", "AMD Radeon 780M Graphics", true)]
    [InlineData("/gpu-amd/0", "Radeon (TM) RX 480 Graphics", false)]
    [InlineData("/gpu-amd/0", "AMD Radeon RX 7900 XT", false)]
    [InlineData("/gpu-nvidia/0", "NVIDIA GeForce GTX 1050", false)]
    public void GraphicsInsideTheProcessorAreNotACard(string id, string name, bool inside) => Assert.Equal(inside, Rig.Read(Pc(Part(id, name)), [], []).NoCard);
    [Fact]
    public void BeforeAnythingIsKnownThe3DViewGetsPlainParts() => Assert.Equal(new Rig(null, null, false, 0, null), Rig.Read(Pc(), [], []));
    [Fact]
    public void UsbNumbersAreReadFromTheListOfWindows()
    {
        Assert.Equal(["0B05:19AF", "1E71:3012"], UsbDevices.Read("USB\\VID_1E71&PID_3012\\ABC\0USB\\VID_1e71&PID_3012&MI_01\\6&1\0USB\\ROOT_HUB30\\5&2\0USB\\VID_0B05&PID_19AF\\9\0\0"));
        Assert.All(UsbDevices.Present(), x => Assert.Matches("^[0-9A-F]{4}:[0-9A-F]{4}$", x));
        // A cooler without an address of its own is opened by this name.
        Assert.All(UsbDevices.Ids(), x => Assert.StartsWith(@"\Device\", UsbDevices.OwnName(x)));
    }
}
