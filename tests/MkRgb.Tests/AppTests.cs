using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using MkRgb.App;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

public sealed class SettingsTests : IDisposable
{
    readonly string folder = Directory.CreateTempSubdirectory("mk-rgb-settings-").FullName;
    public void Dispose() => Directory.Delete(folder, true);
    [Fact]
    public void ScenePicturesMatchWhatTheLightsWouldShow()
    {
        var scenes = new SettingsStore(folder).Load().Scenes;
        Device[] devices = [new("a", "A", "", Capability.Rgb, 12, [], "", true, 0), new("b", "B", "", Capability.Rgb, 4, [], "", true, 1)];
        var setup = new Dictionary<string, DeviceSetup>();
        var strip = new SceneStrip(scenes, devices, setup, null);
        var picture = strip.Draw(0, new Signals());
        Assert.Equal(scenes.Count * 16 * 3, picture.Length);
        for (var i = 0; i < scenes.Count; i++)
        {
            var r = new Renderer(scenes[i], devices, setup);
            if (r.NeedsAudio || r.NeedsScreen || scenes[i].Layers.Any(l => l.Effect is "sensor" or "game")) continue;
            r.Frame(0, new Signals(), 1);
            Assert.Equal(r.Targets.SelectMany(t => t.Seen).ToArray(), picture[(i * 48)..(i * 48 + 48)]);
        }
        Assert.Equal(picture.Length, new SceneStrip(scenes, devices, setup, strip).Draw(.03, new Signals()).Length);
    }
    [Fact]
    public void AnEffectSavedWithoutColorsGetsItsOwnBack()
    {
        foreach (var e in Effects.All)
        {
            var l = new Layer { Id = "a", Effect = e.Id, Colors = [] };
            SettingsStore.Validate(l);
            Assert.Equal(e.Colors, l.Colors);
        }
        var heat = new Layer { Id = "a", Effect = "sensor", Source = "health" };
        SettingsStore.Validate(heat);
        Assert.Equal("cpu", heat.Source);
    }
    [Fact]
    public void AFreshStartHasScenesAndASavedOneComesBackTheSame()
    {
        var store = new SettingsStore(folder);
        var s = store.Load();
        Assert.True(s.Scenes.Count > 5);
        s.Scenes[0].Paint["x"] = new() { [3] = "#010203" };
        store.Save(s);
        Assert.Equal(JsonSerializer.Serialize(s, Json.Ui), JsonSerializer.Serialize(new SettingsStore(folder).Load(), Json.Ui));
    }
    [Fact]
    public void ALookThatIsGoneCostsNothingElse()
    {
        var store = new SettingsStore(folder); var s = store.Load(); s.Brightness = .42; s.Screens["a"] = new() { Look = "reactor", Turn = 90 };
        s.Designs = [new() { Id = "d", Name = "Mine", Items = [new() { Kind = "look", Look = "reactor" }, new() { Kind = "text", Text = "Hello" }] }]; store.Save(s);
        var file = Path.Combine(folder, "studio.json"); File.WriteAllText(file, File.ReadAllText(file).Replace("\"reactor\"", "\"lava\""));
        var again = new SettingsStore(folder); var b = again.Load();
        Assert.Null(again.Problem); Assert.Equal(.42, b.Brightness); Assert.Equal(("", 90), (b.Screens["a"].Look, b.Screens["a"].Turn)); Assert.Equal(2, b.Designs[0].Items.Count); Assert.NotNull(ScreenLooks.Find(b.Designs[0].Items[0].Look)); again.Save(b);
    }
    [Fact]
    public void ADamagedFileIsKeptAndReported()
    {
        File.WriteAllText(Path.Combine(folder, "studio.json"), "{ not json");
        var store = new SettingsStore(folder);
        Assert.NotEmpty(store.Load().Scenes);
        Assert.NotNull(store.Problem);
        Assert.Contains(Directory.GetFiles(folder), f => File.ReadAllText(f) == "{ not json");
    }
    public static TheoryData<string> Bad => new(
        """{"layers":[]}""", """{"layers":[{"effect":"nope"}]}""", """{"layers":[{"effect":"wave","colors":["red"]}]}""",
        """{"layers":[{"effect":"wave","speed":1e99}]}""", """{"layers":[{"effect":"wave","maskStart":2}]}""", """{"name":""}""", "[]", "null", "", "{");
    [Theory]
    [MemberData(nameof(Bad))]
    public void BadSceneFilesAreRefused(string json) => Assert.ThrowsAny<Exception>(() => SettingsStore.ImportScene(json));
    [Fact]
    public void ImportedScenesGetTheirOwnId()
    {
        var s = Presets.Make()[0];
        Assert.NotEqual(s.Id, SettingsStore.ImportScene(JsonSerializer.Serialize(s, Json.File)).Id);
    }
    [Fact]
    public void RulesUseTheFirstMatch()
    {
        var c = new AutomationContext(DateTimeOffset.Now, new(StringComparer.OrdinalIgnoreCase) { "game" }, [], 100, true, []);
        Assert.Equal("one", Automations.Select([new() { Source = "other", SceneId = "zero" }, new() { Source = "game.exe", SceneId = "one" }, new() { Source = "game", SceneId = "two" }], c));
    }
    [Theory]
    [InlineData(1, true)]
    [InlineData(23, true)]
    [InlineData(12, false)]
    public void OvernightSchedulesWork(int hour, bool on)
    {
        var day = new DateTime(2026, 10, 24, hour, 0, 0);
        Assert.Equal(on, Automations.Match(new() { Trigger = TriggerKind.Schedule, Start = "22:00", End = "06:00" }, new(new(day, TimeZoneInfo.Local.GetUtcOffset(day)), [], [], 0, true, [])));
    }
}

public class LightsTests
{
    static async Task Until(Func<bool> done) { for (var i = 0; i < 250 && !done(); i++) await Task.Delay(20); Assert.True(done()); }
    static Renderer Make(string effect, string color, int leds = 20) => new(new() { Layers = [new() { Effect = effect, Colors = [color], Speed = 1 }] }, [new("a", "a", "", Capability.Rgb, leds, [], "", true, 0)], new Dictionary<string, DeviceSetup>());
    [Fact]
    public async Task AStillPictureIsSentOnceAndThenNothingRuns()
    {
        var hub = new SimulatedRgb([new("a", "a", "", Capability.Rgb, 20, [])]) { NeedsDiscovery = false };
        var live = new Signals();
        using var inputs = new Inputs(live);
        using var lights = new Lights(hub, live, inputs);
        lights.Show(Make("solid", "#FF0000"), false);
        await Until(() => hub.Last.TryGetValue("a", out var p) && p[0] == 255);
        await Task.Delay(300);
        long drawn = lights.FramesDrawn, sent = lights.FramesSent;
        await Task.Delay(1500);
        Assert.Equal(drawn, lights.FramesDrawn);
        Assert.Equal(sent, lights.FramesSent);
    }
    [Fact]
    public async Task TheLastOfManyFastChangesAlwaysWins()
    {
        var hub = new SimulatedRgb([new("a", "a", "", Capability.Rgb, 20, [])]) { NeedsDiscovery = false };
        var live = new Signals();
        using var inputs = new Inputs(live);
        using var lights = new Lights(hub, live, inputs) { Watching = true };
        byte[]? shown = null;
        lights.Picture += p => shown = [.. p];
        for (var i = 1; i <= 60; i++)
        {
            for (var k = 0; k < 20; k++) lights.Show(Make("solid", $"#{i:X2}00{k:X2}"), k % 3 == 0);
            lights.Show(Make("solid", $"#{i:X2}FF{i:X2}"), i % 2 == 0);
            var want = (byte)i;
            await Until(() => hub.Last.TryGetValue("a", out var p) && p[0] == want && p[1] == 255 && shown is { } s && s[0] == want && s[1] == 255);
        }
    }
    [Fact]
    public async Task AGraphicsCardGetsFewerPicturesButAlwaysTheLastOne()
    {
        Device card = new("card", "card", "", Capability.Rgb, 4, [], "", true, 2), mouse = new("mouse", "mouse", "", Capability.Rgb, 4, [], "", true, 6);
        var counts = new Dictionary<string, int>();
        var hub = new SimulatedRgb([card, mouse]) { NeedsDiscovery = false, Written = id => counts[id] = counts.GetValueOrDefault(id) + 1 };
        var live = new Signals();
        using var inputs = new Inputs(live);
        using var lights = new Lights(hub, live, inputs);
        Renderer Both(string effect, string color) => new(new() { Layers = [new() { Effect = effect, Colors = [color], Speed = 1 }] }, [card, mouse], new Dictionary<string, DeviceSetup>());
        lights.Show(Both("comet", "#FF0000"), false);
        await Task.Delay(3000);
        lights.Show(Both("solid", "#0000FF"), false);
        await Until(() => hub.Last["card"] is [0, 0, 255, ..] && hub.Last["mouse"] is [0, 0, 255, ..]);
        Assert.InRange(counts["card"], 10, 95);
        Assert.True(counts["mouse"] > counts["card"] * 1.3, $"{counts["mouse"]} {counts["card"]}");
    }
    [Fact]
    public async Task AReopenedInterfaceGetsTheStillPictureAgain()
    {
        var hub = new SimulatedRgb([new("a", "a", "", Capability.Rgb, 20, [])]) { NeedsDiscovery = false };
        var live = new Signals();
        using var inputs = new Inputs(live);
        using var lights = new Lights(hub, live, inputs) { Watching = true };
        var pictures = 0;
        lights.Picture += _ => Interlocked.Increment(ref pictures);
        lights.Show(Make("solid", "#FF0000"), false);
        await Task.Delay(1500);
        var before = pictures;
        lights.Repeat();
        await Until(() => pictures == before + 1);
    }
    [Fact]
    public async Task SwitchingSoundAndScreenOnAndOffNeverFreezesTheLights()
    {
        var hub = new SimulatedRgb([new("a", "a", "", Capability.Rgb, 20, [])]) { NeedsDiscovery = false };
        var live = new Signals();
        using var inputs = new Inputs(live);
        using var lights = new Lights(hub, live, inputs);
        for (var i = 0; i < 12; i++)
        {
            lights.Show(Make(i % 2 == 0 ? "music" : "screen", "#FFFFFF"), true);
            await Task.Delay(i * 25);
            lights.Show(Make("solid", $"#0000{i + 1:X2}"), false);
            var want = (byte)(i + 1);
            await Until(() => hub.Last.TryGetValue("a", out var p) && p[0] == 0 && p[2] == want);
        }
    }
}

public class ApiTests
{
    const string Key = "0123456789ABCDEF0123456789ABCDEF";
    static async Task<int> Ask(int port, string request)
    {
        using var c = new TcpClient();
        await c.ConnectAsync("127.0.0.1", port);
        await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes(request));
        using var r = new StreamReader(c.GetStream());
        var line = await r.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
        return int.Parse(line!.Split(' ')[1]);
    }
    static string Post(string path, string body, string token = Key, string host = "127.0.0.1") => $"POST {path} HTTP/1.1\r\nHost: {host}\r\nAuthorization: Bearer {token}\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
    [Fact]
    public async Task OnlyValidRequestsWithTheKeyGetThrough()
    {
        var got = new System.Collections.Concurrent.ConcurrentDictionary<string, double>();
        var scene = "";
        var api = new EventApi(() => Key, (n, v) => got[n] = v, s => scene = s == "missing" ? throw new InvalidOperationException() : s);
        using var server = new MiniServer(0, api.Handle);
        var p = server.Port;
        Assert.Equal(200, await Ask(p, Post("/v1/events", """{"name":"health","value":75}""")));
        Assert.Equal(75, got["health"]);
        Assert.Equal(401, await Ask(p, Post("/v1/events", """{"name":"armor","value":1}""", "wrong")));
        Assert.Equal(401, await Ask(p, Post("/v1/events", "{}", "")));
        Assert.Equal(403, await Ask(p, Post("/v1/events", """{"name":"armor","value":1}""", host: "evil.example")));
        Assert.Equal(400, await Ask(p, Post("/v1/events", "not json")));
        Assert.Equal(400, await Ask(p, Post("/v1/events", """{"name":"x","value":"y"}""")));
        // Valid numbers, but far too large to draw anything with.
        Assert.Equal(400, await Ask(p, Post("/v1/events", """{"name":"armor","value":1e999}""")));
        Assert.Equal(200, await Ask(p, Post("/v1/cs2", "{\"auth\":{\"token\":\"" + Key + "\"},\"player\":{\"state\":{\"armor\":-1e999}}}")));
        Assert.Equal(200, await Ask(p, Post("/v1/scenes/My%20scene", "")));
        Assert.Equal("My scene", scene);
        Assert.Equal(404, await Ask(p, Post("/v1/scenes/missing", "")));
        Assert.Equal(404, await Ask(p, Post("/v1/fans", "")));
        Assert.Equal(404, await Ask(p, "GET /v1/events HTTP/1.1\r\nHost: localhost\r\n\r\n"));
        Assert.Equal(400, await Ask(p, "nonsense\r\n\r\n"));
        Assert.Equal(413, await Ask(p, "POST /v1/events HTTP/1.1\r\nHost: localhost\r\nContent-Length: 99999999\r\n\r\n"));
        Assert.Equal(431, await Ask(p, "POST / HTTP/1.1\r\nX: " + new string('a', 20000)));
        Assert.Equal(200, await Ask(p, Post("/v1/cs2", "{\"auth\":{\"token\":\"" + Key + "\"},\"player\":{\"state\":{\"health\":33}}}")));
        Assert.Equal(33, got["health"]);
        Assert.Equal(401, await Ask(p, Post("/v1/cs2", """{"auth":{"token":"no"},"player":{"state":{"health":1}}}""")));
        Assert.False(got.ContainsKey("armor"));
    }
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("short")]
    public async Task AWeakKeyOpensNothing(string? key)
    {
        using var server = new MiniServer(0, new EventApi(() => key!, (_, _) => Assert.Fail("It got in"), _ => Assert.Fail("It got in")).Handle);
        foreach (var given in new[] { "", "short", key ?? "null" }) Assert.Equal(401, await Ask(server.Port, Post("/v1/events", """{"name":"health","value":1}""", given)));
        Assert.Equal(401, await Ask(server.Port, "POST /v1/events HTTP/1.1\r\nHost: localhost\r\nContent-Length: 2\r\n\r\n{}"));
        Assert.Equal(401, await Ask(server.Port, Post("/v1/cs2", """{"player":{"state":{"health":1}}}""")));
        Assert.Equal(401, await Ask(server.Port, Post("/v1/cs2", """{"auth":{"token":""},"player":{"state":{"health":1}}}""")));
    }
}
