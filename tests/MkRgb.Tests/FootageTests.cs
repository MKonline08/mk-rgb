using System.Drawing;
using System.Runtime.CompilerServices;
using MkRgb.App;
using MkRgb.Core;

namespace MkRgb.Tests;

static class Away
{
    /// <summary>Tests never touch the folder of the app that is installed here.</summary>
    [ModuleInitializer]
    internal static void Go()
    {
        var folder = Path.Combine(Path.GetTempPath(), "mkrgb-tests-" + Guid.NewGuid().ToString("N")); Paths.UserData = folder;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { try { Directory.Delete(folder, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } };
    }
}
public class FootageTests
{
    static readonly ScreenFacts Facts = new(61, 48, 42, 77, new(2026, 1, 2, 10, 9, 36), false, new float[Signals.Bands], 0);
    static IEnumerable<ScreenLook> Ready => ScreenLooks.All.Where(l => l.Ready);

    [Fact]
    public void EveryVideoIsThereHasNoSoundAndNamesItsMaker()
    {
        var videos = ScreenLooks.All.Where(l => l.Video != "" && !l.Ready).ToList(); var notices = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.md"));
        Assert.True(videos.Count > 12); Assert.Equal(ScreenLooks.All.Length, ScreenLooks.All.Select(l => l.Id).Distinct().Count());
        foreach (var v in videos)
        {
            Assert.True(v.Credit.Length > 10, v.Id); Assert.Contains($"`{v.Id}`", notices);
            using var small = new ScreenMedia(Footage.Small(v.Id)); Assert.Equal((132, 132), (small.Width, small.Height)); Assert.InRange(small.Seconds, 3, 10);
            using var film = new VideoFile(Footage.Video(v.Id)); Assert.InRange(film.Seconds, 5, 30); Assert.InRange(film.Height, 480, 720);
            // "soun" is how an MP4 marks a sound track. The music on the originals is not ours to share.
            Assert.DoesNotContain("soun", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(Footage.Video(v.Id))));
        }
        var known = videos.Select(v => v.Id).ToHashSet();
        foreach (var f in Directory.GetFiles(Path.GetDirectoryName(Footage.Video("x"))!)) Assert.Contains(Path.GetFileNameWithoutExtension(f), known);
        foreach (var l in Ready) Assert.True(l.Video == "" || known.Contains(l.Video) && l.Credit != "", l.Id);
    }
    [Fact]
    public void AVideoIsMadeReadyOnceAndTheStandInMovesMeanwhile()
    {
        using var p = new ScreenPainter(320, 320); ScreenSetup s = new() { Look = "pulsar" };
        var first = p.Draw(s, [], Facts, 1); Assert.True(first.GetPixel(160, 20).GetBrightness() > .1);
        Assert.Equal(Footage.Small("pulsar"), Footage.Find("pulsar"));
        // Other tests make other videos ready at the same time, so only this one counts.
        var before = Footage.Version; for (var i = 0; i < 400 && Footage.Find("pulsar") == Footage.Small("pulsar"); i++) Thread.Sleep(100);
        var good = Footage.Find("pulsar"); for (var i = 0; i < 50 && Footage.Version == before; i++) Thread.Sleep(100); Assert.NotEqual(before, Footage.Version); Assert.StartsWith(Paths.UserData, good);
        using var m = new ScreenMedia(good); Assert.Equal((720, 540), (m.Width, m.Height)); Assert.Equal(6.5, m.Seconds, .05);
        p.Draw(s, [], Facts, 2); File.Delete(good); // The painter holds it open, and it must still be possible to clean up.
    }
    [Fact]
    public void ClickingThroughTheListWaitsOnlyForTheLastOne()
    {
        // Let what other tests asked for finish first.
        for (int i = 0, v = -1; i < 20 && v != Footage.Version; i++) { v = Footage.Version; Thread.Sleep(1500); }
        using var p = new ScreenPainter(200, 200); var before = Footage.Version; var t = 1d;
        foreach (var l in ScreenLooks.All.Where(l => l.Video != "" && !l.Ready && l.Id != "jellyfish")) p.Draw(new() { Look = l.Id }, [], Facts, t += .04);
        for (var i = 0; i < 400 && Footage.Find("jellyfish") == Footage.Small("jellyfish"); i++) { p.Draw(new() { Look = "jellyfish" }, [], Facts, t += .04); Thread.Sleep(50); }
        Assert.StartsWith(Paths.UserData, Footage.Find("jellyfish")); Assert.InRange(Footage.Version - before, 1, 2);
        // One screen can hold several videos. All of them become ready, one after the other.
        ScreenDesign d = new() { Items = [new() { Kind = "look", Look = "sunrain" }, new() { Kind = "look", Look = "pulsar" }, new() { Kind = "look", Look = "jupiter" }] };
        bool All() => new[] { "sunrain", "pulsar", "jupiter" }.All(x => Directory.GetFiles(Path.Combine(Paths.UserData, "screens", "footage"), x + "-*.clip").Length == 1);
        for (var i = 0; i < 600 && !All(); i++) { p.Draw(new() { Look = "own" }, [], Facts, t += .04, null, d); Thread.Sleep(50); }
        Assert.True(All());
    }
    [Theory]
    [InlineData(240, 240)]
    [InlineData(360, 240)]
    [InlineData(300, 240)]
    [InlineData(640, 240)]
    [InlineData(240, 400)]
    public void ReadyScreensFitEveryKindOfCooler(double wide, double high)
    {
        foreach (var look in Ready)
        {
            var d = ReadyScreens.Make(look, wide, high); ScreenDesigns.Validate(d);
            foreach (var i in d.Items.Where(i => !i.Full && i.Style != "glow" && i.Kind != "graph"))
            {
                double x = Math.Abs(i.X) + i.W / 2, y = Math.Abs(i.Y) + i.H / 2;
                Assert.True(x <= wide + .5 && y <= high + .5, $"{look.Id}: {i.Kind} {i.Text}{i.Source} leaves a screen of {wide}x{high}");
            }
            using var p = new ScreenPainter((int)wide, (int)high) { Sketch = true }; for (var t = 0; t < 4; t++) p.Draw(new() { Look = look.Id }, look.Colors, Facts, 3 + t * .5);
        }
    }
    [Fact]
    public void ReadyScreensTakeOtherColors()
    {
        foreach (var look in Ready)
        {
            var all = ReadyScreens.Make(look, 240, 240, ["#010203", "#040506", "#070809"]).Items.SelectMany(i => i.Colors).ToHashSet();
            Assert.Contains("#010203", all); Assert.DoesNotContain(look.Colors[0] == "#FFFFFF" ? "#none" : look.Colors[0], all);
        }
    }
}
