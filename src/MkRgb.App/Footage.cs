using MkRgb.Core;

namespace MkRgb.App;

/// <summary>
/// The videos that come with the app. They are stored small, so each is made ready for the cooler the first time it is chosen.
/// Until that is done, its little moving picture from the list stands in for it.
/// </summary>
public static class Footage
{
    /// <summary>Ready ones that are kept. More would only fill the drive, and making one again takes seconds.</summary>
    const int Most = 5;
    static readonly string home = Path.Combine(AppContext.BaseDirectory, "footage");
    static readonly List<string> wanted = [];
    static readonly HashSet<string> broken = [];
    static bool working;
    // A host that owns a temporary data folder must wait for the last cache write before removing it.
    public static bool IsPreparing { get { lock (wanted) return working; } }
    static int version;
    /// <summary>Goes up when a video became ready or failed, so whoever still shows a stand-in asks again.</summary>
    public static int Version => Volatile.Read(ref version);
    static string Kept => Path.Combine(Paths.UserData, "screens", "footage");
    public static string Small(string id) => Path.Combine(home, id + ".clip");
    public static string Video(string id) => Path.Combine(home, id + ".mp4");
    /// <summary>The best file there is right now. It asks for the good one if that is missing.</summary>
    public static string Find(string id)
    {
        var from = new FileInfo(Video(id)); if (!from.Exists) return Small(id);
        var good = Good(from);
        if (File.Exists(good)) { try { File.SetLastWriteTimeUtc(good, DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } return good; }
        lock (wanted)
        {
            if (broken.Contains(id)) return Small(id);
            wanted.Remove(id); wanted.Add(id);
            if (!working) { working = true; new Thread(Work) { IsBackground = true, Name = "Video for the cooler", Priority = ThreadPriority.BelowNormal }.Start(); }
        }
        return Small(id);
    }
    /// <summary>The size in the name notices when an update brought another version of the video.</summary>
    static string Good(FileInfo from) => Path.Combine(Kept, $"{Path.GetFileNameWithoutExtension(from.Name)}-{from.Length:x}.clip");
    static void Work()
    {
        while (true)
        {
            string id;
            // Somebody clicking through the list only waits for the last one. What else is still on a screen asks again after it.
            lock (wanted) { if (wanted.Count == 0) { working = false; return; } id = wanted[^1]; wanted.Clear(); }
            try
            {
                var from = new FileInfo(Video(id)); var good = Good(from); if (File.Exists(good)) continue;
                Directory.CreateDirectory(Kept); Clip.Make(from.FullName, good, 0, Clip.Longest, 4096, 4096);
                foreach (var old in new DirectoryInfo(Kept).EnumerateFiles().OrderByDescending(f => f.LastWriteTimeUtc).Skip(Most)) old.Delete();
            }
            // What failed isn't tried again and again. The stand-in keeps moving.
            catch (Exception e) when (ScreenMedia.Unreadable(e) || e is InvalidOperationException or DllNotFoundException or NotSupportedException) { if (!File.Exists(Good(new(Video(id))))) lock (wanted) broken.Add(id); }
            Interlocked.Increment(ref version);
        }
    }
}
