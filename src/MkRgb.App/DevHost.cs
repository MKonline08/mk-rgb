using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using MkRgb.Core;

namespace MkRgb.App;

/// <summary>Serves the interface to a normal browser during development. Never started by the installed app.</summary>
sealed class DevHost : IDisposable, IHost
{
    readonly MiniServer server;
    readonly Studio studio;
    readonly string folder = Path.Combine(AppContext.BaseDirectory, "ui");
    public DevHost(Studio studio, int port) { this.studio = studio; studio.Host = this; server = new(port, Handle); }
    async Task<Reply?> Handle(Request q)
    {
        if (q.Path == "/ws")
        {
            if (q.Headers.GetValueOrDefault("Origin") != $"http://localhost:{server.Port}") return new(403);
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(q.Headers["Sec-WebSocket-Key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await q.Stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"));
            using var socket = WebSocket.CreateFromStream(q.Stream, true, null, TimeSpan.FromSeconds(30));
            await Talk(socket);
            return null;
        }
        var path = Path.GetFullPath(Path.Combine(folder, q.Path == "/" ? "index.html" : q.Path.TrimStart('/')));
        if (!path.StartsWith(folder + Path.DirectorySeparatorChar) || !File.Exists(path)) return new(404);
        var type = Path.GetExtension(path) switch { ".html" => "text/html; charset=utf-8", ".js" => "text/javascript; charset=utf-8", ".css" => "text/css; charset=utf-8", ".svg" => "image/svg+xml", _ => "application/octet-stream" };
        var bytes = await File.ReadAllBytesAsync(path);
        // The real window talks to the app without any connection, so its page doesn't allow one.
        if (path.EndsWith("index.html")) bytes = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("connect-src 'self'", $"connect-src 'self' ws://localhost:{server.Port}"));
        return new(200, Type: type, Bytes: bytes);
    }
    async Task Talk(WebSocket socket)
    {
        var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest });
        void Post(string s) => queue.Writer.TryWrite(s);
        studio.Push += Post;
        studio.Watch(true);
        var sender = Task.Run(async () => { await foreach (var s in queue.Reader.ReadAllAsync()) await socket.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, default); });
        try
        {
            var buffer = new byte[4 << 20];
            while (true)
            {
                var n = 0;
                ValueWebSocketReceiveResult r;
                do { if (n == buffer.Length) return; r = await socket.ReceiveAsync(buffer.AsMemory(n), default); n += r.Count; } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) return;
                var text = Encoding.UTF8.GetString(buffer, 0, n);
                _ = Task.Run(async () => Post(await studio.Call(text)));
            }
        }
        catch (WebSocketException) { }
        finally { studio.Push -= Post; studio.Watch(false); queue.Writer.TryComplete(); try { await sender; } catch (Exception e) when (e is WebSocketException or IOException) { } }
    }
    public string? PickSave(string name, string filter) { var d = Directory.CreateDirectory(Path.Combine(Paths.UserData, "exports")); return Path.Combine(d.FullName, name); }
    public void Window(string command) { }
    public void OpenUrl(string url) { }
    public void Dispose() => server.Dispose();
}
