using System.Drawing;
using System.IO.Compression;
using System.Text.Json;
using MkRgb.App;
using MkRgb.Core;

namespace MkRgb.Tests;

public sealed class DesignTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mkrgb").FullName;
    public void Dispose() => Directory.Delete(folder, true);
    static readonly ScreenFacts Facts = new ScreenFacts(61, 48, 42, 77, new(2026, 1, 2, 10, 9, 36), false, new float[Signals.Bands], 0)
    {
        Sensor = id => id == "fan" ? new(1234, SensorKind.Fan, "RPM") : Reading.None, Trail = (_, n) => [.. Enumerable.Range(0, n).Select(i => 50f + 20 * MathF.Sin(i * .3f))],
    };
    static ScreenDesign With(params ScreenItem[] items) => new() { Items = [.. items] };
    Bitmap Draw(ScreenDesign d, int w = 240, int h = 240, double time = 5, IReadOnlyList<string>? lights = null, string? hold = null)
    {
        ScreenDesigns.Validate(d);
        using var p = new ScreenPainter(w, h);
        return new(p.Draw(new() { Look = "own" }, lights ?? [], Facts, time, folder, d, hold));
    }
    static int Lit(Bitmap b) { var n = 0; for (var y = 0; y < b.Height; y += 2) for (var x = 0; x < b.Width; x += 2) { var c = b.GetPixel(x, y); if (c.R + c.G + c.B > 90) n++; } return n; }
    static string Code(Bitmap b) { using var m = new MemoryStream(); b.Save(m, System.Drawing.Imaging.ImageFormat.Bmp); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(m.ToArray())); }
    string Picture(string name, Color color, int w = 40, int h = 40) { using var b = new Bitmap(w, h); using (var g = Graphics.FromImage(b)) g.Clear(color); b.Save(Path.Combine(folder, name)); return name; }

    [Fact]
    public void EveryKindInEveryVariantAndMovementDraws()
    {
        Picture("p.png", Color.Orange);
        foreach (var (kind, styles) in ScreenDesigns.Kinds)
            foreach (var style in styles)
                foreach (var (w, h) in new[] { (240, 240), (320, 240), (120, 480) })
                {
                    using var b = Draw(With(new ScreenItem { Kind = kind, Style = style, Text = "Hello", File = "p.png", Look = kind == "look" ? "reactor" : "", W = 300, H = 200, Back = "#303030" }), w, h);
                    Assert.True(Lit(b) > 12, $"{kind} {style} is empty at {w}x{h}");
                }
        foreach (var motion in ScreenDesigns.Motions) for (var t = 0; t < 4; t++) using (Draw(With(new ScreenItem { Text = "Hi", Motion = motion }), time: t * 1.7)) { }
    }
    [Fact]
    public void TheEmptiestAndMostExtremeItemsAreHarmless()
    {
        foreach (var (kind, styles) in ScreenDesigns.Kinds)
            foreach (var style in styles)
                foreach (var i in new[]
                {
                    new ScreenItem { W = 1, H = 1 }, new ScreenItem { W = 4000, H = 1, Thick = 1, Round = 1, Glow = 1, Outline = 1 }, new ScreenItem { W = 1, H = 4000, Thick = 0 }, new ScreenItem { X = 4000, Y = -4000 },
                    new ScreenItem { Colors = [], Source = "gone", Font = "No such font", Text = "\n\n" }, new ScreenItem { Low = 5, High = 5, Sweep = 5, Zoom = .1, PanX = 1, Flip = true }, new ScreenItem { Low = 90, High = 10, Sweep = 360, Zoom = 10, Glow = 1, ByValue = true },
                })
                    using (Draw(With(i with { Kind = kind, Style = style, Look = kind == "look" ? "gauge" : "", File = "missing.png", Text = i.Text }), 160, 160)) { }
    }
    [Fact]
    public void WhatStaysTheSameIsKeptAndLooksJustLikeDrawnAnew()
    {
        var designs = ScreenLooks.All.Where(l => l.Ready).Select(l => ReadyScreens.Make(l, 240, 240)).Append(With(new ScreenItem { Kind = "shape", Style = "glow", W = 400, H = 300 }, new ScreenItem { Kind = "look", Look = "reactor", W = 200, H = 200, Opacity = .5 },
            new ScreenItem { Text = "Hello", Glow = .7, Outline = .4, Opacity = .6, Angle = 20, Colors = ["#FF0000", "#00FF00"] }, new ScreenItem { Kind = "shape", Style = "star", Round = 0, Thick = .1, Back = "#203040", Opacity = .5, Y = 90 }));
        foreach (var d in designs)
        {
            using var p = new ScreenPainter(320, 320) { Sketch = true }; Bitmap Next(ScreenFacts f) => new(p.Draw(new() { Look = "own" }, [], f, 5, folder, d));
            using var first = Next(Facts); using var second = Next(Facts); using var third = Next(Facts); Assert.InRange(Apart(first, second), 0, 3); Assert.Equal(Code(second), Code(third));
            // A new number or minute shows at once, and so does the old one when it is back.
            var later = Facts with { Cpu = 88, Gpu = 11, CpuLoad = 97, GpuLoad = 3, Now = Facts.Now.AddMinutes(71).AddDays(3) }; using var fourth = Next(later); using var q = new ScreenPainter(320, 320) { Sketch = true }; using var anew = new Bitmap(q.Draw(new() { Look = "own" }, [], later, 5, folder, d));
            Assert.InRange(Apart(fourth, anew), 0, 3); using var fifth = Next(Facts); Assert.InRange(Apart(fifth, first), 0, 3);
        }
        static int Apart(Bitmap a, Bitmap b) { var most = 0; for (var y = 0; y < a.Height; y++) for (var x = 0; x < a.Width; x++) { Color c = a.GetPixel(x, y), e = b.GetPixel(x, y); most = Math.Max(most, Math.Max(Math.Abs(c.R - e.R), Math.Max(Math.Abs(c.G - e.G), Math.Abs(c.B - e.B)))); } return most; }
    }
    [Fact]
    public void ThingsLieOnTopOfEachOtherInTheOrderOfTheList()
    {
        ScreenItem red = new() { Kind = "shape", Full = true, Colors = ["#FF0000"], Thick = 0 }, blue = new() { Kind = "shape", Full = true, Colors = ["#0000FF"], Thick = 0 };
        using var a = Draw(With(red, blue)); using var b = Draw(With(blue, red)); using var c = Draw(With(red, blue with { Hidden = true })); using var half = Draw(With(red, blue with { Opacity = .5 }));
        Assert.True(a.GetPixel(120, 120).B > 200); Assert.True(b.GetPixel(120, 120).R > 200); Assert.True(c.GetPixel(120, 120).R > 200);
        Assert.InRange(half.GetPixel(120, 120).R, 110, 145); Assert.InRange(half.GetPixel(120, 120).B, 110, 145);
    }
    [Fact]
    public void PlaceSizeAndTurnAreWhatTheySay()
    {
        // On a screen of 240 points, one point is two units.
        using var b = Draw(With(new ScreenItem { Kind = "shape", X = 120, Y = -60, W = 80, H = 40, Thick = 0, Colors = ["#FFFFFF"] }));
        Assert.True(b.GetPixel(180, 90).R > 240); Assert.True(b.GetPixel(162, 90).R > 240); Assert.True(b.GetPixel(157, 90).R < 20); Assert.True(b.GetPixel(180, 78).R < 20);
        using var turned = Draw(With(new ScreenItem { Kind = "shape", X = 120, Y = -60, W = 80, H = 40, Angle = 90, Thick = 0, Colors = ["#FFFFFF"] }));
        Assert.True(turned.GetPixel(162, 90).R < 20); Assert.True(turned.GetPixel(180, 74).R > 240);
    }
    [Fact]
    public void WordsFitTheirBox()
    {
        foreach (var text in new[] { "Hi", "A much longer line of words", "Two\nlines", "Wg|" })
        {
            using var b = Draw(With(new ScreenItem { Text = text, W = 240, H = 100 })); int left = 240, right = 0, top = 240, bottom = 0;
            for (var y = 0; y < 240; y++) for (var x = 0; x < 240; x++) if (b.GetPixel(x, y).R > 60) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
            Assert.True(right > left, text); Assert.InRange(left, 58, 120); Assert.InRange(right, 120, 182); Assert.InRange(top, 93, 120); Assert.InRange(bottom, 118, 147);
        }
    }
    [Fact]
    public void AReadingCanPickTheColorAndTheLightsToo()
    {
        ScreenItem ring = new() { Kind = "ring", W = 400, H = 400, Thick = .4, Start = -90, Sweep = 360, Colors = ["#0000FF", "#FF0000"], ByValue = true, Low = 0, High = 100 };
        double Red(ScreenItem i, IReadOnlyList<string>? lights = null) { using var b = Draw(With(i), lights: lights); long r = 0, l = 0; for (var y = 0; y < 240; y += 2) for (var x = 0; x < 240; x += 2) { r += b.GetPixel(x, y).R; l += b.GetPixel(x, y).B; } return r / (double)(r + l + 1); }
        Assert.True(Red(ring with { Source = "gpu-load" }) > Red(ring with { Source = "cpu-load" }) + .15);
        Assert.True(Red(ring with { Match = true, ByValue = false }, ["#FF0000"]) > .95);
        using var none = Draw(With(ring with { Source = "gone" })); Assert.Equal(0, Lit(none));
    }
    [Theory]
    [InlineData(SensorKind.Temperature, "", 61.4, false, 0, "61", "°C")]
    [InlineData(SensorKind.Temperature, "", 61.4, true, 1, "142.5", "°F")]
    [InlineData(SensorKind.Load, "", 7.55, false, 1, "7.5", "%")]
    [InlineData(SensorKind.Fan, "RPM", 1234.4, true, 0, "1234", " RPM")]
    [InlineData(SensorKind.Other, "Throughput", 2_500_000, false, 1, "2.5", " MB/s")]
    [InlineData(SensorKind.Other, "Data", double.NaN, false, 0, "–", " GB")]
    public void ReadingsAreWrittenTheWayPeopleReadThem(SensorKind kind, string unit, double value, bool fahrenheit, int decimals, string number, string after)
        => Assert.Equal((number, after), new Reading(value, kind, unit).Write(fahrenheit, decimals));
    [Fact]
    public void OnlyWhatMovesIsDrawnOften()
    {
        Assert.Equal(1, ScreenDesigns.Fps(With(new ScreenItem { Text = "Hi" }, new ScreenItem { Kind = "picture", File = "a.png" })));
        Assert.Equal(1, ScreenDesigns.Fps(With(new ScreenItem { Kind = "time", Style = "hour" }, new ScreenItem { Kind = "picture", File = "a.clip", Hidden = true })));
        Assert.Equal(10, ScreenDesigns.Fps(With(new ScreenItem { Kind = "ring" }, new ScreenItem { Kind = "reading" })));
        Assert.Equal(24, ScreenDesigns.Fps(With(new ScreenItem { Kind = "picture", File = "a.clip" }))); Assert.Equal(24, ScreenDesigns.Fps(With(new ScreenItem { Motion = "spin" })));
        Assert.True(ScreenDesigns.Hears(With(new ScreenItem { Kind = "look", Look = "music" })));
    }
    [Fact]
    public void AnItemThatMovesStaysStillWhileItIsDragged()
    {
        var i = new ScreenItem { Kind = "shape", W = 60, H = 60, Motion = "bounce", Thick = 0 }; var d = With(i);
        using var a = Draw(d, time: 1); using var b = Draw(d, time: 3); using var held = Draw(d, time: 1, hold: i.Id); using var held2 = Draw(d, time: 3, hold: i.Id);
        Assert.NotEqual(Code(a), Code(b)); Assert.Equal(Code(held), Code(held2)); Assert.True(held.GetPixel(120, 120).R > 240);
    }
    [Fact]
    public void ALayerCanLetThroughWhatIsBehindIt()
    {
        ScreenItem back = new() { Kind = "shape", Full = true, Colors = ["#00FF00"], Thick = 0 }, look = new() { Kind = "look", Look = "code", Full = true, Colors = ["#FF0000"] };
        long Green(bool clear) { using var b = Draw(With(back, look with { Clear = clear })); long n = 0; for (var y = 0; y < 240; y += 4) for (var x = 0; x < 240; x += 4) n += b.GetPixel(x, y).G; return n; }
        Assert.True(Green(true) > Green(false) * 3 + 1000);
    }
    [Fact]
    public void PicturesFillFitOrStretch()
    {
        Picture("wide.png", Color.White, 80, 20); ScreenItem i = new() { Kind = "picture", File = "wide.png", W = 200, H = 200 };
        int Count(ScreenItem x) { using var b = Draw(With(x)); return Lit(b); }
        int fill = Count(i), whole = Count(i with { Style = "whole" }), stretch = Count(i with { Style = "stretch" });
        Assert.InRange(fill, 2400, 2700); Assert.InRange(stretch, 2400, 2700); Assert.InRange(whole, 550, 750);
        Assert.True(Count(i with { Round = 1 }) < fill * .85); Assert.True(Count(i with { Style = "whole", Zoom = 2 }) > whole * 1.8);
    }

    // ---- What may be stored ----
    public static TheoryData<string> Wrong => [
        """{"kind":"nonsense"}""", """{"style":"nonsense"}""", """{"motion":"nonsense"}""", """{"align":"nonsense"}""", """{"kind":"look","look":"nonsense"}""", """{"kind":"look","look":"own"}""", """{"kind":"look","look":"picture"}""",
        """{"file":"../settings.json"}""", """{"file":"C:\\a.png"}""", """{"file":"C:a.png"}""", """{"file":"a/b.png"}""", """{"w":0}""", """{"h":99999}""", """{"x":99999}""", """{"opacity":2}""", """{"sweep":0}""", """{"span":100000}""", """{"decimals":9}""",
        """{"colors":["red"]}""", """{"colors":["#1","#2"]}""", """{"back":"red"}""", """{"colors":["#000000","#000000","#000000","#000000","#000000","#000000","#000000"]}""", """{"font":null}""", """{"colors":null}""", """{"id":""}""", """{"zoom":0}"""];
    [Theory, MemberData(nameof(Wrong))]
    public void WrongItemsAreRefused(string item) => Assert.ThrowsAny<Exception>(() => ScreenDesigns.Validate(With(JsonSerializer.Deserialize<ScreenItem>(item, Json.Ui)!)));
    [Fact]
    public void DesignsSurviveBeingSavedAndTooManyAreRefused()
    {
        var store = new SettingsStore(folder); var s = store.Load(); var d = With(new ScreenItem { Kind = "ring", Source = "fan", Colors = ["#112233", "#445566"], Angle = 12.5 }); d.Name = "Mine"; s.Designs.Add(d); s.Screens["0000:0001"] = new() { Look = "own", Design = d.Id };
        store.Save(s); var back = new SettingsStore(folder).Load();
        Assert.Equal(JsonSerializer.Serialize(d, Json.Ui), JsonSerializer.Serialize(back.Designs.Single(), Json.Ui)); Assert.Equal(d.Id, back.Screens["0000:0001"].Design);
        var i = d.Items[0]; Assert.ThrowsAny<Exception>(() => ScreenDesigns.Validate(With(i, i)));
        Assert.ThrowsAny<Exception>(() => ScreenDesigns.Validate(With([.. Enumerable.Range(0, ScreenDesigns.MostItems + 1).Select(_ => new ScreenItem())])));
        s.Designs = [.. Enumerable.Range(0, ScreenDesigns.Most + 1).Select(_ => With())]; Assert.ThrowsAny<Exception>(() => SettingsStore.Validate(s));
    }

    // ---- Files ----
    string Bring(MediaInbox inbox, string name, byte[] data)
    {
        var id = inbox.Begin(name, data.Length); foreach (var part in data.Chunk(1500)) inbox.Add(id, Convert.ToBase64String(part)); return id;
    }
    static bool NoVideo() => !File.Exists(Path.Combine(Environment.SystemDirectory, "mfreadwrite.dll")); // Some editions of Windows, and servers, have none.
    static byte[] Media(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Media", name));
    [Fact]
    public void AVideoBecomesAClip()
    {
        if (NoVideo()) return;
        using var inbox = new MediaInbox(folder); var id = Bring(inbox, "x.mp4", Media("two-colors.mp4")); var about = inbox.Look(id);
        Assert.Equal(("video", 100, 54), (about.Kind, about.Width, about.Height)); Assert.InRange(about.Seconds, 1.9, 2.1);
        using (var peek = new Bitmap(new MemoryStream(Convert.FromBase64String(inbox.Peek(id, 1.5))))) Assert.True(peek.GetPixel(50, 25).B > 200);
        var parts = new List<double>(); var name = inbox.Keep(id, 0, 60, 480, 480, parts.Add);
        Assert.EndsWith(".clip", name); Assert.Equal([name], Directory.GetFiles(folder).Select(Path.GetFileName)); Assert.True(parts.Count > 10 && parts.SequenceEqual(parts.Order()));
        using var m = new ScreenMedia(Path.Combine(folder, name)); Assert.Equal((100, 54), (m.Width, m.Height)); Assert.InRange(m.Seconds, 1.95, 2.05);
        Color At(double t) => ((Bitmap)m.At(t)).GetPixel(50, 25);
        Assert.True(At(.5).R > 200 && At(.5).B < 60); Assert.True(At(1.5).B > 200 && At(1.5).R < 60); Assert.True(At(2.5).R > 200); // It starts over.
    }
    [Fact]
    public void PartOfAVideoAndASmallScreen()
    {
        if (NoVideo()) return;
        using var inbox = new MediaInbox(folder); var id = Bring(inbox, "x.mp4", Media("two-colors.mp4")); var name = inbox.Keep(id, 1.25, .5, 50, 20, _ => { });
        using var m = new ScreenMedia(Path.Combine(folder, name)); Assert.Equal((50, 27), (m.Width, m.Height)); Assert.InRange(m.Seconds, .45, .55); Assert.True(((Bitmap)m.At(0)).GetPixel(25, 13).B > 200);
        id = Bring(inbox, "x.mp4", Media("two-colors.mp4")); Assert.ThrowsAny<InvalidOperationException>(() => inbox.Keep(id, 50, 5, 50, 20, _ => { }));
    }
    [Fact]
    public void AVideoFromAPhoneStandsUpright()
    {
        if (NoVideo()) return;
        using var inbox = new MediaInbox(folder); var id = Bring(inbox, "x.mp4", Media("turned.mp4")); var a = inbox.Look(id); Assert.Equal((64, 128), (a.Width, a.Height));
        using var peek = new Bitmap(new MemoryStream(Convert.FromBase64String(inbox.Peek(id, 0)))); Assert.True(peek.GetPixel(32, 16).G > 200); Assert.True(peek.GetPixel(32, 112).R > 200);
    }
    [Fact]
    public void FilesThatAreNotWhatTheySayAreRefusedAndLeaveNothingBehind()
    {
        using (var inbox = new MediaInbox(folder))
        {
            foreach (var name in new[] { "a.png", "a.mp4", "a.exe", "a" }) { var id = Bring(inbox, name, [1, 2, 3, 4, 5, 6, 7, 8]); if (name != "a.mp4" || !NoVideo()) Assert.ThrowsAny<InvalidOperationException>(() => inbox.Look(id)); inbox.Drop(id); }
            var half = inbox.Begin("a.png", 100); inbox.Add(half, Convert.ToBase64String(new byte[50])); Assert.ThrowsAny<InvalidOperationException>(() => inbox.Look(half)); Assert.ThrowsAny<InvalidOperationException>(() => inbox.Add(half, Convert.ToBase64String(new byte[51])));
            Assert.ThrowsAny<InvalidOperationException>(() => inbox.Begin("a.mp4", 1L << 50)); Assert.ThrowsAny<InvalidOperationException>(() => inbox.Look("nonsense"));
        }
        Assert.Empty(Directory.GetFiles(folder));
        // A clip that lies about itself.
        foreach (var bad in new byte[][] { [], new byte[10], [.. BitConverter.GetBytes(Clip.Mark), .. BitConverter.GetBytes(10), .. BitConverter.GetBytes(10), .. BitConverter.GetBytes(24d), .. BitConverter.GetBytes(3), .. BitConverter.GetBytes(int.MaxValue), 1, 2] })
        {
            var path = Path.Combine(folder, "x.clip"); File.WriteAllBytes(path, bad); Assert.True(ScreenMedia.Unreadable(Assert.ThrowsAny<Exception>(() => new ScreenMedia(path)))); using (Draw(With(new ScreenItem { Kind = "picture", File = "x.clip", Full = true }))) { } File.Delete(path);
        }
    }
    [Fact]
    public void ASharedScreenArrivesWholeWithNewNames()
    {
        Picture("mine.png", Color.Red); var d = With(new ScreenItem { Kind = "picture", File = "mine.png", Full = true }, new ScreenItem { Text = "Hi" }, new ScreenItem { Kind = "picture", File = "mine.png" }, new ScreenItem { Kind = "picture", File = "lost.png" }); d.Name = "Shared";
        var zip = Path.Combine(folder, "out.mkscreen"); MediaInbox.Export(d, folder, zip); MediaInbox.Export(d, folder, zip); // Saving over an older one works.
        using var inbox = new MediaInbox(folder); var got = inbox.Import(Bring(inbox, "a.mkscreen", File.ReadAllBytes(zip)));
        Assert.Equal("Shared", got.Name); Assert.NotEqual(d.Id, got.Id); Assert.Equal(4, got.Items.Count); Assert.Empty(got.Items.Select(i => i.Id).Intersect(d.Items.Select(i => i.Id)));
        Assert.NotEqual("mine.png", got.Items[0].File); Assert.Equal(got.Items[0].File, got.Items[2].File); Assert.Equal("", got.Items[3].File); Assert.Equal(File.ReadAllBytes(Path.Combine(folder, "mine.png")), File.ReadAllBytes(Path.Combine(folder, got.Items[0].File)));
        ScreenDesigns.Validate(got);
    }
    [Theory]
    [InlineData("""{"name":"x","items":[{"kind":"picture","file":"..\\evil.png"}]}""", "..\\evil.png")]
    [InlineData("""{"name":"x","items":[{"kind":"picture","file":"evil.png"}]}""", "evil.png")]
    [InlineData("""{"name":"x","items":[{"kind":"nonsense"}]}""", null)]
    [InlineData("""not a screen""", null)]
    public void AHarmfulSharedScreenIsRefused(string page, string? file)
    {
        var zip = Path.Combine(folder, "bad.mkscreen");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) { using (var w = new StreamWriter(z.CreateEntry("screen.json").Open())) w.Write(page); if (file != null) using (var w = new StreamWriter(z.CreateEntry(file).Open())) w.Write("not a picture"); }
        using var inbox = new MediaInbox(folder); Assert.ThrowsAny<InvalidOperationException>(() => inbox.Import(Bring(inbox, "bad.mkscreen", File.ReadAllBytes(zip))));
        Assert.Equal(["bad.mkscreen"], Directory.GetFiles(folder).Select(Path.GetFileName)); Assert.False(File.Exists(Path.Combine(folder, "..", "evil.png")));
    }
    [Fact]
    public void OnlyOldFilesNobodyUsesAreCleanedUp()
    {
        foreach (var n in new[] { "used.png", "old.png", "new.png" }) Picture(n, Color.Red); foreach (var n in new[] { "used.png", "old.png" }) File.SetLastWriteTimeUtc(Path.Combine(folder, n), DateTime.UtcNow.AddDays(-3));
        MediaInbox.Tidy(folder, ["used.png"], TimeSpan.FromDays(1)); Assert.Equal(["new.png", "used.png"], Directory.GetFiles(folder).Select(Path.GetFileName).Order()); MediaInbox.Tidy(Path.Combine(folder, "none"), [], TimeSpan.Zero);
    }
}
