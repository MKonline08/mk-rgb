using System.Text.Json;
using System.Text.Json.Nodes;
using MkRgb.App;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

// Studio temporarily changes a process-wide path shared by the video and settings code.
[CollectionDefinition("Studio data", DisableParallelization = true)]
public sealed class StudioDataCollection { }

/// <summary>The whole engine with pretend lights, asked the way the interface asks it.</summary>
[Collection("Studio data")]
public sealed class StudioTests : IDisposable
{
    readonly string previousFolder = Paths.UserData;
    readonly string folder = Paths.UserData = Directory.CreateTempSubdirectory("mk-rgb-studio-").FullName;
    readonly Studio studio;
    readonly SimulatedRgb hub = new([new("a", "A", "", Capability.Rgb, 12, [new("0", "Ring", 0, 12)], "", true, 0)]);
    public StudioTests() => studio = new(hub, "0B05:1AA2");
    public void Dispose()
    {
        try
        {
            studio.Dispose();
            Assert.True(SpinWait.SpinUntil(() => !Footage.IsPreparing, TimeSpan.FromSeconds(60)), "Video preparation did not finish");
            Directory.Delete(folder, true);
        }
        finally { Paths.UserData = previousFolder; }
    }
    string Saved => Path.Combine(folder, "studio.json");
    static async Task Until(Func<bool> done, string what) { for (var i = 0; i < 300 && !done(); i++) await Task.Delay(20); Assert.True(done(), what); }
    async Task<JsonNode> Raw(string m, object? a) => JsonNode.Parse((await studio.Call(JsonSerializer.Serialize(new { id = 5, m, a = a ?? new { } }, Json.Reply)))[1..])!;
    async Task<JsonNode?> Ask(string m, object? a = null) { var r = await Raw(m, a); Assert.True(r["e"] is null, $"{m}: {r["e"]}"); return r["r"]; }
    async Task<string> Refused(string m, object? a = null) => (string?)(await Raw(m, a))["e"] ?? throw new InvalidOperationException(m + " was accepted");
    async Task<JsonNode> Settings() => JsonNode.Parse((string)(await Ask("state"))!)!["settings"]!;

    [Fact]
    public async Task ADeletedSceneComesBackCompletely()
    {
        var scenes = (await Settings())["scenes"]!.AsArray(); var id = (string)scenes[2]!["id"]!; var next = (string)scenes[3]!["id"]!;
        await Ask("set", new { playlist = new[] { next, id, (string)scenes[0]!["id"]! }, rules = new[] { new AutomationRule { Id = "r1", Source = "game.exe", SceneId = id }, new AutomationRule { Id = "r2", Source = "other.exe", SceneId = next } } });
        await Ask("scene.use", new { id }); var before = await Settings();
        await Ask("scene.remove", new { id }); var without = await Settings();
        Assert.Equal(scenes.Count - 1, without["scenes"]!.AsArray().Count); Assert.Equal("", (string)without["rules"]![0]!["sceneId"]!); Assert.NotEqual(id, (string)without["sceneId"]!);
        await Ask("scene.return", new { id });
        Assert.Equal(before.ToJsonString(), (await Settings()).ToJsonString());
        // A second click on Undo must not make a twin.
        Assert.Contains("brought back", await Refused("scene.return", new { id }));
        Assert.Equal(before.ToJsonString(), (await Settings()).ToJsonString());
    }
    [Fact]
    public async Task ABadSceneIsRefusedAndSavingGoesOn()
    {
        var scene = (await Settings())["scenes"]![0]!;
        Assert.Contains("80", await Refused("scene.add", new { scene, name = new string('A', 200) }));
        Assert.Contains("not an MK RGB scene", await Refused("scene.add", new { scene = "hello" }));
        var id = (string)(await Ask("scene.add", new { scene, name = "Copy" }))!;
        await Until(() => File.Exists(Saved) && File.ReadAllText(Saved).Contains(id), "the scene was saved");
        Assert.False(File.Exists(Path.Combine(folder, "last-error.txt")));
    }
    [Fact]
    public async Task AFullDriveOrALockedFileIsToldOnceAndNothingGetsLost()
    {
        await Ask("set", new { brightness = .9 }); await Until(() => File.Exists(Saved), "saved");
        var told = new List<string>(); studio.Notify += told.Add;
        using (new FileStream(Saved, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            foreach (var b in new[] { .8, .7, .6 }) { await Ask("set", new { brightness = b }); await Task.Delay(600); }
            Assert.Contains("could not be saved", Assert.Single(told));
        }
        studio.Save();
        Assert.Equal(.6, new SettingsStore(folder).Load().Brightness);
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }
    [Fact]
    public async Task ABackupKeepsTheKeyAndAWrongFileChangesNothing()
    {
        var key = (string)(await Ask("token"))!; var before = await Settings();
        foreach (var text in new[] { "", "{}", "[]", "hello", "{\"scenes\":5}", "{\"name\":\"other\",\"version\":\"1.0.0\"}", "\0" }) Assert.Equal("That file is not an MK RGB backup.", await Refused("restore", new { text }));
        Assert.Equal(before.ToJsonString(), (await Settings()).ToJsonString());
        var backup = before.DeepClone(); backup["apiToken"] = ""; backup["brightness"] = .5; backup["scenes"]!.AsArray().Add(new JsonObject { ["name"] = "Odd", ["layers"] = new JsonArray(new JsonObject { ["effect"] = "hologram" }) });
        Assert.Equal(1, (int)(await Ask("restore", new { text = backup.ToJsonString() }))!);
        var after = await Settings(); Assert.Equal(.5, (double)after["brightness"]!); Assert.Equal(before["scenes"]!.ToJsonString(), after["scenes"]!.ToJsonString());
        Assert.Equal(key, (string)(await Ask("token"))!);
        var made = (string)(await Ask("token.new"))!; Assert.NotEqual(key, made); Assert.Equal(64, made.Length); Assert.Equal(made, (string)(await Ask("token"))!);
        Assert.DoesNotContain(made, await studio.Call("""{"id":1,"m":"state"}""")); Assert.DoesNotContain(made, (await Ask("support"))!.ToString());
    }
    /// <summary>Every request the interface can make, with everything that could be wrong with it. The page never does this, but an update or a damaged file might.</summary>
    [Fact]
    public async Task NoRequestCanBreakTheEngine()
    {
        const string Requests = """
            nonsense: | previews: on scenes calm cooler looks editor | scene.save: scene | screen: look colors match speed brightness turn picture design | design.save: design | design.remove: id | design.hold: id | design.draw: design turned
            design.ready: look colors turned | design.export: id | design.import: id | media.begin: name size | media.add: id data | media.look: id | media.peek: id at | media.keep: id start length tall | media.drop: id
            scene.use: id | scene.add: scene name | scene.remove: id | scene.return: id | scene.export: id | scene.order: ids | others: | identify: id | device: id name colorOrder off | device.order: ids | zone: id zone count fans
            history: id hours points | history.export: | fans.apply: policies | fans.test: channelId rpmSensorId temperatureSensorId isPump confirmed | backup: | restore: text | cs2: | token: | watch: on | support: | performance: | url: url | window: do
            set: brightness lightsOn fps lightsOffWhenLocked retentionDays playlist playlistMinutes playlistOn rules alerts sensorNames pinned recentColors awayMinutes shortcuts keepOpen apiEnabled apiPort apiToken version scenes startWithWindows
            """;
        string[] odd = ["null", "true", "-1", "0", "1e300", "1e999", "3000000000", "\"\"", "\"x\"", "\"..\\\\x\"", "\"\\u0000\"", "[]", "[null]", "[[]]", "{}", "{\"a\":null}", "\"" + new string('A', 5000) + "\""];
        foreach (var request in Requests.Split(['|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var m = request.Split(':')[0]; var keys = request.Split(':')[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var text in new[] { $"{{\"m\":\"{m}\"}}", $"{{\"id\":1,\"m\":\"{m}\",\"a\":[]}}", $"{{\"id\":\"x\",\"m\":\"{m}\"}}" }) Assert.StartsWith("R", await studio.Call(text));
            foreach (var value in odd)
            {
                Assert.StartsWith("R", await studio.Call($"{{\"id\":1,\"m\":\"{m}\",\"a\":{{{string.Join(',', keys.Select(k => $"\"{k}\":{value}"))}}}}}"));
                foreach (var k in keys)
                {
                    Assert.StartsWith("R", await studio.Call($"{{\"id\":1,\"m\":\"{m}\",\"a\":{{{(k == "id" ? "" : "\"id\":\"a\",")}\"{k}\":{value}}}}}"));
                    Assert.True((await Raw("state", null))["e"] is null, $"{m} with {k} = {value[..Math.Min(40, value.Length)]} breaks the interface: {(File.Exists(Path.Combine(folder, "last-error.txt")) ? File.ReadAllText(Path.Combine(folder, "last-error.txt")) : "")}");
                }
            }
        }
        foreach (var text in new[] { "", "null", "[]", "5", "{", "{\"id\":{}}" }) Assert.StartsWith("R", await studio.Call(text));
        // Whatever got through can be saved, read again and drawn.
        studio.Save(); var store = new SettingsStore(folder); var s = store.Load(); Assert.Null(store.Problem); Assert.NotEmpty(s.Scenes);
        await Ask("scene.add", new { name = "Still here" }); Assert.Contains("Still here", (await Settings())["scenes"]!.ToJsonString());
    }
}
