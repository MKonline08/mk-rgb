using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Nodes;
using MkRgb.App;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

/// <summary>What a damaged file, a stranger's file or another program can do to the settings.</summary>
public sealed class OddFileTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mk-rgb-odd-").FullName;
    public void Dispose() => Directory.Delete(folder, true);
    static readonly Device[] devices = [new("a", "A", "", Capability.Rgb, 12, [new("0", "Ring", 0, 12)], "", true, 0), new("b", "B", "", Capability.Rgb, 4, [], "", true, 1)];

    /// <summary>Settings with something in every list.</summary>
    static JsonObject Full()
    {
        var scene = new Scene { Id = "first", Name = "First", Layers = [new(), new() { Effect = "sensor", Source = "cpu" }], Own = { ["a"] = new() }, Paint = { ["b"] = new() { [1] = "#010203" } } };
        var s = new AppSettings
        {
            SceneId = "keep", Scenes = [scene, new() { Id = "keep", Name = "Keep me" }], Devices = { ["a"] = new() { Name = "Mine", Zones = { ["1"] = 16 }, Fans = { ["1"] = 2 } } },
            Screens = { ["1E71:3012"] = new() { Look = "gauge", Colors = ["#FF0000"] } }, Designs = [new() { Items = [new() { Text = "Hello" }] }], Rules = [new() { Source = "game.exe", SceneId = "keep" }, new() { Trigger = TriggerKind.Temperature, Source = "cpu", SceneId = "first" }],
            Alerts = [new() { SensorId = "cpu", Below = 5 }], SensorNames = { ["/x"] = "Mine" }, Pinned = ["/x"], RecentColors = ["#010203"], Fans = [new() { ChannelId = "/fan" }], Window = [1, 2, 900, 700, 0], Playlist = ["first", "keep"],
        };
        return JsonSerializer.SerializeToNode(s, Json.Ui)!.AsObject();
    }
    /// <summary>The way to every value: names and numbers.</summary>
    static IEnumerable<string[]> Ways(JsonNode? n) => n switch
    {
        JsonObject o => o.SelectMany(x => Ways(x.Value).Prepend([]).Select(w => (string[])[x.Key, .. w])),
        JsonArray a => a.SelectMany((x, i) => Ways(x).Prepend([]).Select(w => (string[])[i.ToString(), .. w])),
        _ => []
    };
    static void Put(JsonNode n, string[] way, JsonNode? v)
    {
        foreach (var step in way[..^1]) n = n is JsonArray a ? a[int.Parse(step)]! : n[step]!;
        if (n is JsonArray last) last[int.Parse(way[^1])] = v; else n[way[^1]] = v;
    }
    static void Use(AppSettings s)
    {
        foreach (var scene in s.Scenes) { var r = new Renderer(scene, devices, s.Devices); r.Frame(0, new Signals(), 1); r.Frame(3, new Signals(), 1); }
        var now = DateTimeOffset.Now; Dictionary<string, double> sensors = new() { ["cpu"] = 80 };
        _ = Automations.Select(s.Rules, new(now, [], sensors, 50, true, [], new Warmth().Look(s.Rules, sensors, now)));
        foreach (var d in s.Designs) _ = ScreenDesigns.Fps(d);
    }
    [Fact]
    public void OneOddValueNeverCostsTheRest()
    {
        string[] odd = ["null", "\"x\"", "\"\"", "-1", "3000000000", "1e999", "\"NaN\"", "true", "[]", "{}", "[null]", "{\"a\":null}", "[{}]", "{\"a\":{}}", "[[null]]"];
        var ways = Ways(Full()).ToList();
        Assert.True(ways.Count > 200, $"{ways.Count}");
        foreach (var way in ways.Where(w => w is not ["version"]))
            foreach (var value in odd)
            {
                var file = Full(); Put(file, way, JsonNode.Parse(value));
                var what = string.Join(".", way) + " = " + value; AppSettings s;
                try
                {
                    s = SettingsStore.Parse(file.ToJsonString(), out _);
                    SettingsStore.Mend(s);
                    var text = SettingsStore.Text(s);
                    Assert.Equal(text, SettingsStore.Text(SettingsStore.Parse(text, out var lost)));
                    Assert.Equal(0, lost);
                    Use(s);
                }
                catch (Exception e) when (e is not Xunit.Sdk.XunitException) { throw new InvalidOperationException(what, e); }
                Assert.True(s.ApiToken.Length >= 32, what);
                if (way[0] != "scenes" || way is ["scenes", "0", ..]) Assert.True(s.Scenes.Any(x => x.Name == "Keep me"), what);
                if (way[0] != "rules") Assert.True(s.Rules.Count == 2, what);
                if (way[0] != "devices") Assert.True(s.Devices["a"].Zones["1"] == 16, what);
            }
    }
    [Fact]
    public void AFileFromTheFutureOnlyLosesWhatIsNewInIt()
    {
        var file = Full(); file["rules"]![0]!["trigger"] = "fullMoon"; file["scenes"]![0]!["layers"]![0]!["effect"] = "hologram"; file["somethingNew"] = new JsonObject { ["a"] = 1 };
        File.WriteAllText(Path.Combine(folder, "studio.json"), file.ToJsonString());
        var store = new SettingsStore(folder); var s = store.Load();
        Assert.Equal("Keep me", Assert.Single(s.Scenes).Name); Assert.Single(s.Rules); Assert.StartsWith("2 parts", store.Problem);
        Assert.True(File.Exists(Path.Combine(folder, "studio.json.damaged")));
    }
    [Theory]
    [InlineData("null")]
    [InlineData("\"\"")]
    [InlineData("\"short\"")]
    public void AMissingOrWeakKeyIsReplaced(string key)
    {
        var file = Full(); file["apiToken"] = JsonNode.Parse(key); File.WriteAllText(Path.Combine(folder, "studio.json"), file.ToJsonString());
        var s = new SettingsStore(folder).Load();
        Assert.Equal(64, s.ApiToken.Length); Assert.Equal(2, s.Scenes.Count);
    }
    [Fact]
    public async Task AFileInUseIsWaitedForAndNeverReplaced()
    {
        var path = Path.Combine(folder, "studio.json"); File.WriteAllText(path, Full().ToJsonString());
        var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Throws<IOException>(() => new SettingsStore(folder).Load());
        var loading = Task.Run(() => new SettingsStore(folder).Load());
        await Task.Delay(400); held.Dispose();
        Assert.Contains((await loading).Scenes, x => x.Name == "Keep me");
    }
    [Fact]
    public void AStrangersFileGetsAClearAnswer()
    {
        foreach (var text in new[] { "", "[]", "{", "null", "hello", "{\"layers\":5}" })
            Assert.Contains("not an MK RGB scene", Assert.Throws<InvalidDataException>(() => SettingsStore.ImportScene(text)).Message.Replace("That file is empty.", "not an MK RGB scene"));
        Assert.Throws<InvalidDataException>(() => SettingsStore.ImportScene("""{"layers":[null]}"""));
        Assert.Throws<InvalidDataException>(() => SettingsStore.ImportScene("""{"layers":[{"effect":"wave"}],"own":{"a":null}}"""));
    }
    [Fact]
    public void OnlyRealPicturesAreOpened()
    {
        string Make(string name, byte[] bytes) { var p = Path.Combine(folder, name); File.WriteAllBytes(p, bytes); return p; }
        using var b = new Bitmap(4, 4);
        foreach (var (format, ending) in new[] { (ImageFormat.Png, ".png"), (ImageFormat.Jpeg, ".jpg"), (ImageFormat.Gif, ".gif"), (ImageFormat.Bmp, ".bmp") })
        {
            using var m = new MemoryStream(); b.Save(m, format); var p = Make("good" + ending, m.ToArray());
            Assert.Equal(ending, ScreenMedia.Kind(p)); using var ok = new ScreenMedia(p); Assert.Equal(4, ok.Width);
        }
        // A drawing that is a list of commands, and a format nobody asked for.
        using var g = Graphics.FromImage(b); var screen = g.GetHdc(); var emf = new MemoryStream();
        try { using var drawing = new Metafile(emf, screen); using var on = Graphics.FromImage(drawing); on.DrawLine(Pens.Red, 0, 0, 3, 3); } finally { g.ReleaseHdc(screen); }
        using var tiff = new MemoryStream(); b.Save(tiff, ImageFormat.Tiff);
        foreach (var bytes in new[] { emf.ToArray(), tiff.ToArray(), [], [0x42], "BM"u8.ToArray(), [0xFF, 0xD8, 0xFF], "<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray() })
        {
            var p = Make("bad.png", bytes);
            Assert.Equal("", ScreenMedia.Kind(p)); Assert.True(ScreenMedia.Unreadable(Assert.ThrowsAny<Exception>(() => new ScreenMedia(p))));
        }
    }
    [Fact]
    public void AClipOnlyHoldsPhotos()
    {
        byte[] Clip(byte[] frame) { using var m = new MemoryStream(); using var w = new BinaryWriter(m); w.Write(MkRgb.App.Clip.Mark); w.Write(4); w.Write(4); w.Write(24d); w.Write(1); w.Write(frame.Length); w.Write(frame); return m.ToArray(); }
        using var b = new Bitmap(4, 4); using var photo = new MemoryStream(); b.Save(photo, ImageFormat.Jpeg); using var other = new MemoryStream(); b.Save(other, ImageFormat.Png);
        var p = Path.Combine(folder, "a.clip"); File.WriteAllBytes(p, Clip(photo.ToArray()));
        using (var ok = new ScreenMedia(p)) Assert.Equal(4, ok.At(0).Width);
        foreach (var frame in new[] { other.ToArray(), [1, 2, 3], new byte[100] }) { File.WriteAllBytes(p, Clip(frame)); Assert.ThrowsAny<Exception>(() => new ScreenMedia(p)); }
    }
    [Fact]
    public void ASharedScreenCanNotReachOtherFiles()
    {
        using var inbox = new MediaInbox(folder);
        string Send(params (string Name, byte[] Data)[] parts)
        {
            using var m = new MemoryStream();
            using (var zip = new ZipArchive(m, ZipArchiveMode.Create, true)) foreach (var (name, data) in parts) { using var to = zip.CreateEntry(name).Open(); to.Write(data); }
            var id = inbox.Begin("x.mkscreen", m.Length); inbox.Add(id, Convert.ToBase64String(m.ToArray())); return id;
        }
        byte[] Page(string file) => JsonSerializer.SerializeToUtf8Bytes(new { id = "a", name = "A", items = new[] { new { id = "i", kind = "picture", file } } }, Json.Reply);
        foreach (var bad in new[] { "..\\x.png", "../x.png", "C:\\x.png", "a:b.png", "\\\\pc\\x.png" }) Assert.Throws<InvalidOperationException>(() => inbox.Import(Send(("screen.json", Page(bad)), (bad, [1]))));
        // Something else that calls itself a picture.
        Assert.Throws<InvalidOperationException>(() => inbox.Import(Send(("screen.json", Page("x.png")), ("x.png", "MZ not a picture"u8.ToArray()))));
        // A program that nobody asked for just stays inside.
        Assert.Equal("", inbox.Import(Send(("screen.json", Page("x.exe")), ("x.exe", [1]))).Items[0].File);
        Assert.Empty(Directory.GetFiles(folder));
    }
}

/// <summary>Things that happen while the app runs.</summary>
public class RobustTests
{
    [Fact]
    public void ATemperatureRuleDoesNotFlicker()
    {
        var w = new Warmth(); var r = new AutomationRule { Trigger = TriggerKind.Temperature, Source = "cpu", Threshold = 70, SceneId = "hot" }; var at = DateTimeOffset.UnixEpoch;
        bool On(double t, int seconds) { at += TimeSpan.FromSeconds(seconds); Dictionary<string, double> s = new() { ["cpu"] = t }; return Automations.Select([r], new(at, [], s, 0, true, [], w.Look([r], s, at))) == "hot"; }
        Assert.False(On(69.9, 1)); Assert.True(On(70, 1));
        foreach (var t in new[] { 69.5, 71, 68, 67.1, 70.2, 60, 69, 58 }) Assert.True(On(t, 2)); // Up and down all the time.
        Assert.True(On(60, 8)); Assert.False(On(60, 3)); Assert.False(On(69, 1)); Assert.True(On(75, 1));
        r.Enabled = false; Assert.False(On(90, 1)); r.Enabled = true; Assert.False(On(68, 1));
    }
    [Theory]
    [InlineData("https://github.com/MKonline08/mk-rgb", true)]
    [InlineData("https://github.com/MKonline08/mk-rgb/releases/tag/v9.9.9", true)]
    [InlineData("https://pawnio.eu", true)]
    [InlineData("https://github.com/MKonline08/mk-rgb-evil", false)]
    [InlineData("https://github.com/MKonline08/mk-rgb/../../evil/x", false)]
    [InlineData("https://github.com/MKonline08/mk-rgb/%2e%2e/%2e%2e/evil", false)]
    [InlineData("https://github.com@evil.example/MKonline08/mk-rgb", false)]
    [InlineData("https://github.com.evil.example/MKonline08/mk-rgb", false)]
    [InlineData("http://github.com/MKonline08/mk-rgb", false)]
    [InlineData("https://github.com:444/MKonline08/mk-rgb", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("calc.exe", false)]
    [InlineData("", false)]
    public void OnlyTheProjectAndDriverPagesOpen(string url, bool ok) => Assert.Equal(ok, Studio.Link(url) != null);
    [Fact]
    public void ABugReportNamesCoolersThatAreMissingInTheList()
    {
        Assert.Equal(["1E71:9999"], Coolers.Unknown(["1E71:3012", "1E71:9999", "046D:C547"]));
        Assert.Empty(Coolers.Unknown([]));
    }
    [Fact]
    public void AnUnusualAnswerFromGitHubIsNoCrash()
    {
        foreach (var text in new[] { "{}", "[]", "null", "{\"tag_name\":null}", "{\"tag_name\":5}" }) Assert.ThrowsAny<Exception>(() => Updates.Read(text, "1.0.0"));
    }
    /// <summary>The service and OpenRGB have full rights, so nobody may put files in their folder first. Only an administrator can try this out.</summary>
    [Fact]
    public void AFolderSomebodyElsePreparedIsNotUsed()
    {
        using var me = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)) return;
        var root = Directory.CreateTempSubdirectory("mk-rgb-safe-").FullName; var path = Path.Combine(root, "data");
        try
        {
            void Owner(FileSystemInfo x, string sid) { if (x is DirectoryInfo d) { var s = d.GetAccessControl(); s.SetOwner(new SecurityIdentifier(sid)); d.SetAccessControl(s); } else { var f = (FileInfo)x; var s = f.GetAccessControl(); s.SetOwner(new SecurityIdentifier(sid)); f.SetAccessControl(s); } }
            Assert.Null(SafeFolder.Secure(path));
            var rules = new DirectoryInfo(path).GetAccessControl();
            Assert.True(rules.AreAccessRulesProtected); Assert.Equal("S-1-5-32-544", rules.GetOwner(typeof(SecurityIdentifier))!.Value);
            Assert.Equal(["S-1-5-18", "S-1-5-32-544"], rules.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => r.IdentityReference.Value).Distinct().Order());
            var kept = Path.Combine(path, "cooling.json"); File.WriteAllText(kept, "[]"); Owner(new FileInfo(kept), "S-1-5-32-544");
            Assert.Null(SafeFolder.Secure(path)); Assert.True(File.Exists(kept));
            // One file inside that somebody else made is enough.
            Directory.CreateDirectory(Path.Combine(path, "OpenRGB")); Owner(new DirectoryInfo(Path.Combine(path, "OpenRGB")), "S-1-5-32-544");
            var planted = Path.Combine(path, "OpenRGB", "plugin.dll"); File.WriteAllText(planted, "x"); Owner(new FileInfo(planted), me.User!.Value);
            var aside = SafeFolder.Secure(path);
            Assert.True(File.Exists(Path.Combine(aside!, "OpenRGB", "plugin.dll"))); Assert.Empty(Directory.GetFileSystemEntries(path));
            // So is a link that leads somewhere else.
            Directory.Delete(path); Assert.Equal(0, Link(path, aside!));
            var movedLink = SafeFolder.Secure(path);
            Assert.NotNull(movedLink);
            Assert.True(File.GetAttributes(movedLink).HasFlag(FileAttributes.ReparsePoint));
            // Remove the junction itself before recursive cleanup can remove its target.
            Directory.Delete(movedLink);
            Assert.Empty(Directory.GetFileSystemEntries(path));
            Assert.True(File.Exists(Path.Combine(aside!, "OpenRGB", "plugin.dll")));
        }
        finally { Directory.Delete(root, true); }
    }
    static int Link(string from, string to) { using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd", $"/c mklink /J \"{from}\" \"{to}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!; p.WaitForExit(); return p.ExitCode; }
}
