using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MkRgb.Core;

namespace MkRgb.App;

public sealed record Request(string Method, string Path, Dictionary<string, string> Headers, byte[] Body, NetworkStream Stream);
public sealed record Reply(int Status, string Body = "", string Type = "application/json", byte[]? Bytes = null);

/// <summary>A very small HTTP server that only listens to this PC. Replaces the whole ASP.NET runtime.</summary>
public sealed class MiniServer : IDisposable
{
    const int MostBody = 65536, MostHeader = 16384;
    readonly TcpListener listener;
    readonly CancellationTokenSource life = new();
    readonly SemaphoreSlim slots = new(32);
    readonly Func<Request, Task<Reply?>> handle;
    public MiniServer(int port, Func<Request, Task<Reply?>> handle)
    {
        this.handle = handle;
        listener = new(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
        listener.Start();
        _ = Accept();
    }
    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    async Task Accept()
    {
        while (!life.IsCancellationRequested)
            try
            {
                await slots.WaitAsync(life.Token);
                var c = await listener.AcceptTcpClientAsync(life.Token);
                _ = Task.Run(async () => { try { await Serve(c); } catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { } finally { c.Dispose(); slots.Release(); } });
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { slots.Release(); }
    }
    async Task Serve(TcpClient c)
    {
        c.NoDelay = true;
        var s = c.GetStream();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(life.Token);
        limit.CancelAfter(5000);
        var buffer = new byte[MostHeader];
        int have = 0, end;
        while ((end = buffer.AsSpan(0, have).IndexOf("\r\n\r\n"u8)) < 0)
        {
            if (have == buffer.Length) { await Refuse(c, s, 431); return; }
            var n = await s.ReadAsync(buffer.AsMemory(have), limit.Token);
            if (n == 0) return;
            have += n;
        }
        var lines = Encoding.ASCII.GetString(buffer, 0, end).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) { await Refuse(c, s, 400); return; }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1)) { var k = l.IndexOf(':'); if (k > 0) headers[l[..k].Trim()] = l[(k + 1)..].Trim(); }
        // A web page that points its own name at this PC would send that name here.
        var host = headers.GetValueOrDefault("Host", "").Split(':')[0];
        if (host is not ("127.0.0.1" or "localhost")) { await Refuse(c, s, 403); return; }
        var length = 0;
        if (headers.ContainsKey("Transfer-Encoding") || headers.TryGetValue("Content-Length", out var given) && (!int.TryParse(given, out length) || length is < 0 or > MostBody)) { await Refuse(c, s, 413); return; }
        var body = new byte[length];
        var got = Math.Min(length, have - end - 4);
        Array.Copy(buffer, end + 4, body, 0, got);
        await s.ReadExactlyAsync(body.AsMemory(got), limit.Token);
        Reply? reply;
        try { reply = await handle(new(first[0], first[1].Split('?')[0], headers, body, s)); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or DecoderFallbackException) { reply = new(400); }
        if (reply != null) await Answer(s, reply);
    }
    /// <summary>Answers a request that wasn't read to its end. Closing with unread data would make Windows throw the answer away.</summary>
    static async Task Refuse(TcpClient c, Stream s, int status)
    {
        await Answer(s, new(status));
        c.Client.Shutdown(SocketShutdown.Send);
        using var brief = new CancellationTokenSource(500);
        var rest = new byte[4096];
        try { for (var i = 0; i < 64 && await s.ReadAsync(rest, brief.Token) > 0; i++) { } } catch (OperationCanceledException) { }
    }
    static async Task Answer(Stream s, Reply r)
    {
        var body = r.Bytes ?? Encoding.UTF8.GetBytes(r.Body);
        await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {r.Status} {(HttpStatusCode)r.Status}\r\nContent-Type: {r.Type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n"));
        await s.WriteAsync(body);
    }
    public void Dispose() { life.Cancel(); listener.Dispose(); }
}

/// <summary>Lets games and scripts on this PC drive the lights. Needs the secret token; can never touch fans.</summary>
public sealed class EventApi(Func<string> token, Action<string, double> publish, Action<string> useScene)
{
    // A key that is missing or short enough to guess opens nothing.
    bool Allowed(string? given) => given != null && token() is { Length: >= 32 } key && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(key));
    /// <summary>A number such as 1e999 is valid text but means endless, and lights can't be drawn with that.</summary>
    static double? Number(JsonElement? e) => e is { ValueKind: JsonValueKind.Number } n && n.TryGetDouble(out var v) && double.IsFinite(v) ? v : null;
    public Task<Reply?> Handle(Request q)
    {
        if (q.Method != "POST") return Done(404);
        var bearer = q.Headers.GetValueOrDefault("Authorization", "").Replace("Bearer ", "", StringComparison.Ordinal);
        if (q.Path == "/v1/cs2") return Cs2(q);
        if (!Allowed(bearer)) return Done(401);
        if (q.Path == "/v1/events")
        {
            using var d = JsonDocument.Parse(q.Body);
            var name = d.RootElement.GetProperty2("name")?.GetString();
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || Number(d.RootElement.GetProperty2("value")) is not { } v) return Done(400);
            publish(name, v);
            return Done(200);
        }
        foreach (var start in new[] { "/v1/scenes/", "/v1/profiles/" })
            if (q.Path.StartsWith(start))
                try { useScene(Uri.UnescapeDataString(q.Path[start.Length..])); return Done(200); }
                catch (InvalidOperationException) { return Done(404); }
        return Done(404);
    }
    Task<Reply?> Cs2(Request q)
    {
        using var d = JsonDocument.Parse(q.Body);
        var root = d.RootElement;
        if (!Allowed(root.GetProperty2("auth")?.GetProperty2("token")?.GetString())) return Done(401);
        if (root.GetProperty2("player") is { } player)
        {
            foreach (var name in new[] { "health", "armor", "flashed", "burning" })
                if (Number(player.GetProperty2("state")?.GetProperty2(name)) is { } n) publish(name, n);
            if (player.GetProperty2("weapons") is { ValueKind: JsonValueKind.Object } weapons)
                foreach (var w in weapons.EnumerateObject())
                    if (w.Value.GetProperty2("state")?.GetString() == "active" && Number(w.Value.GetProperty2("ammo_clip")) is { } ammo) publish("ammo", ammo);
        }
        if (root.GetProperty2("round")?.GetProperty2("phase") is { } phase) publish("round_live", phase.GetString() == "live" ? 100 : 0);
        return Done(200);
    }
    static Task<Reply?> Done(int status) => Task.FromResult<Reply?>(new(status, "{}"));
    public static string Cs2Config(AppSettings s) => $$"""
        "MK RGB"
        {
          "uri" "http://127.0.0.1:{{s.ApiPort}}/v1/cs2"
          "timeout" "5.0"
          "buffer" "0.1"
          "throttle" "0.1"
          "heartbeat" "10.0"
          "auth" { "token" "{{s.ApiToken}}" }
          "data" { "provider" "1" "player_id" "1" "player_state" "1" "player_weapons" "1" "round" "1" }
        }
        """;
}
static class JsonExtensions
{
    /// <summary>The property, or null when it is missing or this is not an object.</summary>
    public static JsonElement? GetProperty2(this JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;
}
