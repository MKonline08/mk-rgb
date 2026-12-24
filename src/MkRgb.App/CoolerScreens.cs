using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.App;

/// <summary>
/// Keeps the screen on the cooler moving, also while the window is closed. It sends nothing until a look was chosen,
/// and it never touches the pump or the fans.
/// </summary>
public sealed class CoolerScreens : IDisposable
{
    /// <summary>What to show. A new one replaces the old one whole, so the thread never sees half a change.</summary>
    public sealed record Order(Cooler? Cooler, ScreenSetup Setup, IReadOnlyList<string> Colors, string? Picture, bool Dark, ScreenDesign? Design = null, string? Folder = null)
    {
        /// <summary>All screens you made yourself, for the list.</summary>
        public IReadOnlyList<ScreenDesign> Designs { get; init; } = [];
    }
    static readonly Order nothing = new(null, new(), [], null, false);
    readonly Signals live;
    readonly Inputs inputs;
    readonly Func<ScreenFacts> facts;
    readonly Func<Cooler, IScreenLink?> open;
    readonly Thread thread;
    readonly AutoResetEvent wake = new(false);
    readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    volatile Order order = nothing;
    volatile bool stop, preview, gallery, again, resting, editing;
    volatile string? problem, hold;
    public long Sent;
    /// <summary>A small JPEG of what the cooler shows, for the interface.</summary>
    public event Action<byte[]>? Picture;
    /// <summary>Every look in one JPEG: four in a row, in the order of the list.</summary>
    public event Action<byte[]>? Gallery;
    public event Action? Changed;
    /// <summary>Why the screen can't be used right now.</summary>
    public string? Problem => problem;
    /// <summary>The cooler that is connected and what its screen really measures.</summary>
    public Measured? Real => real;
    public sealed record Measured(string Id, int Width, int Height);
    volatile Measured? real;
    public const int Tile = 132, Across = 4;

    public CoolerScreens(Signals live, Inputs inputs, Func<ScreenFacts> facts, Func<Cooler, IScreenLink?>? open = null)
    {
        this.live = live; this.inputs = inputs; this.facts = facts; this.open = open ?? ScreenLinks.Open;
        thread = new(Run) { IsBackground = true, Name = "Cooler screen", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }
    public void Show(Order next)
    {
        if (Same(order, next)) return;
        order = next;
        wake.Set();
    }
    static bool Same(Order a, Order b) => a.Cooler == b.Cooler && a.Dark == b.Dark && a.Picture == b.Picture && a.Folder == b.Folder && ReferenceEquals(a.Design, b.Design) && a.Designs.SequenceEqual(b.Designs, ReferenceEqualityComparer.Instance) && a.Colors.SequenceEqual(b.Colors) && a.Setup with { Colors = b.Setup.Colors } == b.Setup;
    /// <summary>Whether somebody looks at the 3D view, and at the list of looks.</summary>
    /// <param name="edit">The picture is being worked on, so it is sent large and right after every change.</param>
    public void Watch(bool picture, bool all, bool edit = false)
    {
        if (preview == picture && gallery == all && editing == edit) return;
        if (picture && !preview || edit != editing) again = true;
        preview = picture; gallery = all; editing = edit;
        wake.Set();
    }
    /// <summary>The thing being dragged in the editor stays where the mouse is.</summary>
    public void Hold(string? item) { hold = item; wake.Set(); }
    /// <summary>The PC slept or the cooler was unplugged, so the connection has to be made again.</summary>
    public void Reopen() { again = true; resting = true; wake.Set(); }

    // ---- Everything below runs on the one thread ----
    readonly Jpeg jpeg = new();
    readonly Dictionary<string, ScreenPainter> tiles = [];
    ScreenPainter? painter;
    (int, int) size;
    IScreenLink? link;
    string linked = "";
    string? shown;
    byte[] sent = [];
    double retry, due, previewDue, galleryDue, sentAt, sendDue, drawnAt, before;
    Order? drawn;
    int turnOf;
    Bitmap? sheet, small;
    bool listening;

    void Run()
    {
        while (!stop)
        {
            var o = order;
            var now = clock.Elapsed.TotalSeconds;
            var look = Look(o);
            var wanted = o.Cooler?.Screen?.Driver != null && look != null;
            Connect(o, wanted, now);
            Listen(link != null && Hears(o, look), now);
            // A screen nobody took over yet still gets a stand-in for the 3D view, so it isn't empty there.
            var draws = o.Cooler?.Screen != null && (link != null || preview);
            // Every change is drawn at once, not when the next picture was due anyway. For a black screen that would be a second.
            var changed = !ReferenceEquals(o, drawn); if (changed) due = Math.Min(due, drawnAt + 1 / 40d);
            if (draws && now >= due - .002)
            {
                // Some screens go back to their own picture so quickly that even a clock has to be sent more often.
                var fps = Math.Max(Math.Min(look?.Fps ?? 10, link?.MaxFps ?? 12), 1 / (link?.Repeat ?? 1));
                due = Math.Max(due + 1 / fps, now); drawnAt = now; drawn = o;
                try { Draw(o, look, now, changed); }
                catch (Exception e) when (Broken(e))
                {
                    if (link != null) Say("The connection to the screen was lost. Trying again…");
                    Disconnect(false);
                    retry = now + 3;
                }
            }
            else if (!draws && painter != null)
            {
                painter.Dispose(); small?.Dispose();
                painter = null; small = null; shown = null;
            }
            if (gallery && now >= galleryDue - .002)
            {
                galleryDue = now + 1 / 12d;
                try { DrawGallery(o, now); }
                catch (Exception e) when (Broken(e)) { }
            }
            else if (!gallery) DropGallery();

            var next = draws ? due : double.PositiveInfinity;
            if (gallery) next = Math.Min(next, galleryDue);
            if (wanted && link is null) next = Math.Min(next, retry);
            if (double.IsInfinity(next)) { wake.WaitOne(); continue; }
            var wait = (int)Math.Ceiling((next - clock.Elapsed.TotalSeconds) * 1000);
            if (wait > 0) wake.WaitOne(wait);
        }
        Disconnect(true);
        Listen(false, 0);
        DropGallery();
        painter?.Dispose(); small?.Dispose(); jpeg.Dispose();
    }
    ScreenLook? Look(Order o)
    {
        var id = o.Dark && !editing && o.Setup.Look != "" ? "off" : o.Setup.Look;
        return id == ScreenLooks.Own.Id ? ScreenLooks.Own with { Fps = o.Design is null ? 1 : ScreenDesigns.Fps(o.Design) } : ScreenLooks.Find(id);
    }
    static bool Hears(Order o, ScreenLook? look) => look?.Id == "music" || look?.Id == ScreenLooks.Own.Id && o.Design != null && ScreenDesigns.Hears(o.Design);
    void Connect(Order o, bool wanted, double now)
    {
        if (resting) { resting = false; Disconnect(false); retry = now + 2.5; }
        if (link != null && (!wanted || linked != o.Cooler!.Id)) Disconnect(true);
        if (!wanted) { Say(null); retry = Math.Min(retry, now); return; }
        if (link != null || now < retry) return;
        string? why = null;
        try { link = open(o.Cooler!); linked = o.Cooler!.Id; }
        catch (ScreenRefused e) { why = e.Message; }
        catch (Exception e) when (Broken(e)) { }
        if (link is { Size: var (w, h) })
        {
            var before = real;
            real = new(linked, w, h);
            Say(null);
            if (before != real) Changed?.Invoke();
            return;
        }
        retry = now + (why is null ? 10 : 60);
        Say(why ?? "The screen didn't answer. If another program shows something on it, close that program.");
    }
    void Disconnect(bool handBack)
    {
        if (link is null) return;
        try { if (handBack) link.Leave(); }
        catch (Exception e) when (Broken(e)) { }
        link.Dispose();
        link = null; linked = ""; sent = [];
    }
    void Listen(bool on, double now)
    {
        if (on || listening) inputs.Hear(on, (float)Math.Clamp(now - before, 0, .1));
        listening = on;
        before = now;
    }
    void Say(string? text)
    {
        if (text == problem) return;
        problem = text;
        Changed?.Invoke();
    }
    void Draw(Order o, ScreenLook? look, double now, bool changed)
    {
        var screen = o.Cooler!.Screen!;
        var turned = o.Setup.Turn is 90 or 270;
        var (w, h) = link?.Size ?? (screen.Width, screen.Height);
        if (turned) (w, h) = (h, w);
        if (painter is null || size != (w, h)) { painter?.Dispose(); painter = new(w, h); size = (w, h); }
        var f = facts();
        if (link is null && Hears(o, look)) f = Pretend(f, now);
        var stand = ScreenLooks.Find("gauge")!;
        var picture = look is null ? painter.Draw(new() { Look = stand.Id }, stand.Colors, f, now) : painter.Draw(o.Setup with { Look = look.Id }, o.Colors, f, now, look.Id == ScreenLooks.Own.Id ? o.Folder : o.Picture, o.Design, hold);
        if (preview && (editing || changed || now >= previewDue - .002)) { previewDue = now + 1 / 12d; Preview(picture); }
        if (link is null) return;
        // The editor can draw faster than the cooler may be fed. What it missed follows right after.
        if (now < sendDue - .002) { due = Math.Min(due, sendDue); return; }
        sendDue = now + 1d / link.MaxFps;
        var data = Encode(picture, link.Angle(o.Setup.Turn), link.Format, jpeg, link.MaxBytes);
        // Most screens go back to their own picture when they hear nothing for a while.
        if (now - sentAt < link.Repeat && data.AsSpan().SequenceEqual(sent)) return;
        link.Show(data);
        sent = data; sentAt = now;
        Sent++;
    }
    void Preview(Bitmap picture)
    {
        var k = editing ? Math.Min(1, 640f / Math.Max(picture.Width, picture.Height)) : 256f / Math.Max(picture.Width, picture.Height);
        int w = (int)(picture.Width * k), h = (int)(picture.Height * k);
        if (small?.Width != w || small.Height != h) { small?.Dispose(); small = new(w, h, PixelFormat.Format24bppRgb); }
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(picture, 0, 0, w, h);
        }
        var data = jpeg.Make(small, editing ? 90 : 78);
        var code = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(data));
        if (!again && code == shown) return;
        again = false; shown = code;
        Picture?.Invoke(data);
    }
    void DrawGallery(Order o, double now)
    {
        var all = ScreenLooks.All; var own = o.Designs;
        int tall = Tile * ((all.Length + own.Count + Across - 1) / Across);
        if (sheet?.Height != tall)
        {
            var old = sheet; sheet = new(Tile * Across, tall, PixelFormat.Format24bppRgb);
            if (old != null) { using var copy = Graphics.FromImage(sheet); copy.DrawImageUnscaled(old, 0, 0); old.Dispose(); }
        }
        var f = Pretend(facts(), now);
        using (var g = Graphics.FromImage(sheet))
        {
            for (var i = 0; i < all.Length; i++)
            {
                if (!tiles.TryGetValue(all[i].Id, out var p)) tiles[all[i].Id] = p = new(Tile, Tile) { Sketch = true };
                // Each starts at its own moment, so they don't all move alike.
                g.DrawImageUnscaled(p.Draw(new() { Look = all[i].Id }, all[i].Colors, f, now + i * 3.1, all[i].Id == "picture" ? o.Picture : null), i % Across * Tile, i / Across * Tile);
            }
            // Your own screens can hold anything, videos too, so they take turns.
            var (sw, sh) = o.Cooler?.Screen is { } s ? (s.Width, s.Height) : (1, 1); if (o.Setup.Turn is 90 or 270) (sw, sh) = (sh, sw);
            var k = (double)Tile / Math.Max(sw, sh); int w = Math.Max(8, (int)(sw * k)), h = Math.Max(8, (int)(sh * k)); using var black = new SolidBrush(Color.Black);
            for (var n = 0; n < Math.Min(6, own.Count); n++)
            {
                var d = own[turnOf++ % own.Count]; var at = all.Length + (turnOf - 1) % own.Count; var key = "own:" + d.Id;
                if (tiles.TryGetValue(key, out var p) && p.Size != (w, h)) { p.Dispose(); p = null; }
                if (p is null) tiles[key] = p = new(w, h) { Sketch = true };
                int x = at % Across * Tile, y = at / Across * Tile; g.FillRectangle(black, x, y, Tile, Tile);
                g.DrawImageUnscaled(p.Draw(new() { Look = ScreenLooks.Own.Id }, o.Setup.Look == ScreenLooks.Own.Id ? o.Colors : [], f, now, o.Folder, d), x + (Tile - w) / 2, y + (Tile - h) / 2);
            }
        }
        foreach (var key in tiles.Keys.Where(t => t.StartsWith("own:") && !own.Any(d => t == "own:" + d.Id)).ToList()) { tiles[key].Dispose(); tiles.Remove(key); }
        Gallery?.Invoke(jpeg.Make(sheet, 80));
    }
    void DropGallery()
    {
        if (sheet is null) return;
        foreach (var p in tiles.Values) p.Dispose();
        tiles.Clear();
        sheet.Dispose();
        sheet = null;
    }
    /// <summary>An error nobody expected, for the log.</summary>
    public event Action<Exception>? Trouble;
    /// <summary>What a cooler or Windows' drawing can throw. None of it, and nothing else either, may stop the lights.</summary>
    bool Broken(Exception e)
    {
        if (e is not (ArgumentException or IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException or ExternalException or NotSupportedException or OutOfMemoryException)) Trouble?.Invoke(e);
        return true;
    }
    /// <summary>In the list, music has to be seen to be chosen, so it plays a short demo.</summary>
    static ScreenFacts Pretend(ScreenFacts f, double time) => f with { Sound = [.. Enumerable.Range(0, Signals.Bands).Select(i => (float)Math.Pow(Math.Abs(Math.Sin(time * (2.1 + i % 5 * .7) + i * 1.3)), 2) * (1 - i / 60f))], Bass = (float)Math.Pow(Math.Abs(Math.Sin(time * 2.6)), 4) };

    /// <summary>The picture as the cooler wants it: turned the way it is mounted, then packed.</summary>
    public static byte[] Encode(Bitmap picture, int turn, ScreenFormat format, Jpeg jpeg, int most = int.MaxValue)
    {
        Bitmap? turned = null;
        try
        {
            if (turn != 0)
            {
                turned = (Bitmap)picture.Clone();
                turned.RotateFlip(turn switch { 90 => RotateFlipType.Rotate90FlipNone, 180 => RotateFlipType.Rotate180FlipNone, _ => RotateFlipType.Rotate270FlipNone });
                picture = turned;
            }
            if (format == ScreenFormat.Jpeg)
            {
                var quality = 85;
                var data = jpeg.Make(picture, quality);
                while (data.Length > most && quality > 25) data = jpeg.Make(picture, quality -= 20);
                return data;
            }
            var d = picture.LockBits(new(0, 0, picture.Width, picture.Height), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int row = picture.Width * 3, size = row * picture.Height;
                var all = System.Buffers.ArrayPool<byte>.Shared.Rent(size);
                for (var y = 0; y < picture.Height; y++) Marshal.Copy(d.Scan0 + y * d.Stride, all, y * row, row);
                var packed = ScreenPixels.Pack(all.AsSpan(0, size), picture.Width, format);
                System.Buffers.ArrayPool<byte>.Shared.Return(all);
                return packed;
            }
            finally { picture.UnlockBits(d); }
        }
        finally { turned?.Dispose(); }
    }
    public void Dispose() { stop = true; wake.Set(); thread.Join(3000); }
}
/// <summary>Packs pictures as JPEG without making a new buffer every time.</summary>
public sealed class Jpeg : IDisposable
{
    static readonly ImageCodecInfo codec = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
    readonly MemoryStream stream = new(64 * 1024);
    readonly EncoderParameters settings = new(1);
    public byte[] Make(Bitmap b, int quality) { settings.Param[0]?.Dispose(); settings.Param[0] = new(Encoder.Quality, (long)quality); stream.SetLength(0); b.Save(stream, codec, settings); return stream.ToArray(); }
    public void Dispose() { settings.Dispose(); stream.Dispose(); }
}
