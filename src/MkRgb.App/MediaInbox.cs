using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Text.Json;
using MkRgb.Core;

namespace MkRgb.App;

/// <summary>
/// Pictures, GIFs, videos and shared screens on their way in. The interface hands a file over in pieces, looks at it,
/// and then keeps it or lets it go. Everything stays in the app's own folder.
/// </summary>
public sealed class MediaInbox(string folder) : IDisposable
{
    const long Largest = 2L << 30;
    static readonly string[] videos = [".mp4", ".m4v", ".mov", ".avi", ".wmv", ".mkv", ".webm", ".mpg", ".mpeg", ".ts", ".3gp"];
    sealed class Coming(string path, long size) { public readonly string Path = path; public readonly long Size = size; public long Got; public VideoFile? Video; public readonly CancellationTokenSource Stop = new(); }
    readonly ConcurrentDictionary<string, Coming> all = [];
    public sealed record About(string Kind, int Width, int Height, double Seconds);

    public string Begin(string name, long size)
    {
        if (size is < 1 or > Largest) throw new InvalidOperationException("That file is too big. Use one of up to 2 GB.");
        Directory.CreateDirectory(folder);
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace < size + (300L << 20)) throw new InvalidOperationException("There is not enough free space on this drive for that file.");
        if (all.Count >= 4) throw new InvalidOperationException("Other files are still being added.");
        var id = Layer.NewId(); var ending = Path.GetExtension(name).ToLowerInvariant();
        var path = Path.Combine(folder, id + ".part" + (videos.Contains(ending) ? ending : ""));
        File.WriteAllBytes(path, []);
        all[id] = new(path, size);
        return id;
    }
    Coming Get(string id) => all.TryGetValue(id, out var c) ? c : throw new InvalidOperationException("That file is no longer there. Choose it again.");
    public void Add(string id, string data)
    {
        var c = Get(id); var bytes = Convert.FromBase64String(data);
        lock (c)
        {
            if (c.Got + bytes.Length > c.Size) throw new InvalidOperationException("That file changed while it was read. Choose it again.");
            using var f = new FileStream(c.Path, FileMode.Append); f.Write(bytes); c.Got += bytes.Length;
        }
    }
    public About Look(string id)
    {
        var c = Get(id);
        lock (c)
        {
            if (c.Got != c.Size) throw new InvalidOperationException("That file did not arrive completely. Choose it again.");
            if (ScreenMedia.Kind(c.Path) is { Length: > 0 })
            {
                if (c.Size > 60 << 20) throw new InvalidOperationException("That picture is too big. Use one of up to 60 MB.");
                using var m = new ScreenMedia(c.Path); return new("picture", m.Width, m.Height, m.Seconds);
            }
            if (Path.GetExtension(c.Path) == ".part") throw new InvalidOperationException("MK RGB can't show that kind of file. Use a picture, a GIF or a video such as MP4.");
            c.Video ??= new(c.Path);
            return new("video", c.Video.Width, c.Video.Height, c.Video.Seconds);
        }
    }
    /// <summary>One small picture out of a video, to choose where a clip starts.</summary>
    public string Peek(string id, double at)
    {
        var c = Get(id); Look(id);
        lock (c)
        {
            var v = c.Video ?? throw new InvalidOperationException("That is not a video."); var k = Math.Min(1, 480d / Math.Max(v.Width, v.Height));
            using var b = new Bitmap(Math.Max(1, (int)(v.Width * k)), Math.Max(1, (int)(v.Height * k)), PixelFormat.Format24bppRgb); using var jpeg = new Jpeg();
            v.Seek(at); var any = false;
            // Videos start at some of their pictures, so read on to the wanted one, but not for longer than you would wait.
            for (var end = Environment.TickCount64 + 700; v.Next() is { } now; any = true) if (now >= at - .02 || Environment.TickCount64 > end) { any = true; break; }
            if (any) v.Draw(b);
            return Convert.ToBase64String(jpeg.Make(b, 82));
        }
    }
    /// <summary>Keeps it for good and returns the name it got.</summary>
    public string Keep(string id, double start, double length, int width, int height, Action<double> progress)
    {
        var what = Look(id); var c = Get(id); string name;
        lock (c)
        {
            if (what.Kind == "picture") { name = Layer.NewId() + ScreenMedia.Kind(c.Path); File.Move(c.Path, Path.Combine(folder, name)); }
            else
            {
                c.Video?.Dispose(); c.Video = null; name = Layer.NewId() + ".clip";
                Clip.Make(c.Path, Path.Combine(folder, name), start, length, width, height, progress, c.Stop.Token);
            }
        }
        Drop(id);
        return name;
    }
    public void Drop(string id)
    {
        if (!all.TryRemove(id, out var c)) return;
        c.Stop.Cancel();
        lock (c) { c.Video?.Dispose(); try { File.Delete(c.Path); } catch (IOException) { } }
    }
    /// <summary>Removes files nothing uses any more. New ones are left alone, because taking a picture away can be undone.</summary>
    public static void Tidy(string folder, HashSet<string> used, TimeSpan age)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles())
            if (!used.Contains(f.Name) && DateTime.UtcNow - f.LastWriteTimeUtc > age)
                try { f.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Sharing ----
    const string Page = "screen.json";
    public static void Export(ScreenDesign d, string folder, string to)
    {
        File.Delete(to);
        using var zip = ZipFile.Open(to, ZipArchiveMode.Create);
        using (var w = new StreamWriter(zip.CreateEntry(Page).Open())) w.Write(JsonSerializer.Serialize(d, Json.File));
        foreach (var f in Files(d)) if (File.Exists(Path.Combine(folder, f))) zip.CreateEntryFromFile(Path.Combine(folder, f), f, CompressionLevel.NoCompression);
    }
    public static IEnumerable<string> Files(ScreenDesign d) => d.Items.Where(i => i.Kind == "picture" && i.File != "").Select(i => i.File).Distinct();
    /// <summary>Reads a shared screen. It can come from anybody, so everything in it is checked and gets a new name.</summary>
    public ScreenDesign Import(string id)
    {
        var c = Get(id); List<string> made = [];
        lock (c)
            try
            {
                if (c.Got != c.Size) throw new InvalidOperationException("That file did not arrive completely. Choose it again.");
                using var zip = ZipFile.OpenRead(c.Path);
                var page = zip.GetEntry(Page) ?? throw new InvalidDataException(); if (page.Length > 2_000_000) throw new InvalidDataException();
                using var reader = new StreamReader(page.Open()); var text = new char[2_000_001]; var n = reader.ReadBlock(text, 0, text.Length); if (n > 2_000_000) throw new InvalidDataException();
                var d = JsonSerializer.Deserialize<ScreenDesign>(new string(text, 0, n), Json.Ui) ?? throw new InvalidDataException();
                ScreenDesigns.Validate(d);
                Dictionary<string, string> names = []; long total = 0;
                foreach (var f in Files(d))
                {
                    var ending = Path.GetExtension(f); if (ending is not (".png" or ".jpg" or ".gif" or ".bmp" or ".clip") || zip.GetEntry(f) is not { } entry) { names[f] = ""; continue; }
                    var name = Layer.NewId() + ending; var path = Path.Combine(folder, name); made.Add(path);
                    using (var from = entry.Open()) using (var to = File.Create(path)) Copy(from, to, ref total);
                    // It has to be what it says it is.
                    if (ending != ".clip" && ScreenMedia.Kind(path) != ending) throw new InvalidDataException();
                    using (new ScreenMedia(path)) { }
                    names[f] = name;
                }
                d.Id = Layer.NewId();
                foreach (var i in d.Items) { i.Id = Layer.NewId(); if (i.File != "") i.File = names.GetValueOrDefault(i.File, ""); }
                made.Clear();
                return d;
            }
            catch (Exception e) when (ScreenMedia.Unreadable(e) || e is JsonException or NotSupportedException or FormatException) { throw new InvalidOperationException("That file is not a screen MK RGB can use."); }
            finally { foreach (var f in made) try { File.Delete(f); } catch (IOException) { } Drop(id); }
    }
    static void Copy(Stream from, Stream to, ref long total)
    {
        var buffer = new byte[1 << 16]; int n;
        // The sizes written in a file like this can lie, so what really comes out is counted.
        while ((n = from.Read(buffer)) > 0) { total += n; if (total > 600L << 20) throw new InvalidDataException(); to.Write(buffer, 0, n); }
    }
    public void Dispose() { foreach (var id in all.Keys) Drop(id); }
}
