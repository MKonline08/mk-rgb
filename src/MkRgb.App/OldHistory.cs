using System.Runtime.InteropServices;
using MkRgb.Core;

namespace MkRgb.App;

/// <summary>Copies readings from the version 0.1 database, which is opened read-only, using the SQLite built into Windows.</summary>
public static class OldHistory
{
    public static long Import(string database, string folder, History history, CancellationToken token)
    {
        var temporary = folder + ".import";
        if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
        long rows = 0;
        try
        {
            Check(sqlite3_open_v2(database, out var db, 1, null), "open");
            try
            {
                Check(sqlite3_prepare_v2(db, "SELECT at,sensor,value FROM samples INDEXED BY by_time ORDER BY at", -1, out var q, 0), "read");
                using var into = new History(temporary);
                List<string> ids = []; List<float> values = [];
                long at = 0;
                int step;
                while ((step = sqlite3_step(q)) == 100)
                {
                    var t = sqlite3_column_int64(q, 0);
                    if (t != at)
                    {
                        if (ids.Count > 0) into.Add(at, ids, CollectionsMarshal.AsSpan(values));
                        ids.Clear(); values.Clear();
                        at = t;
                        token.ThrowIfCancellationRequested();
                    }
                    ids.Add(Marshal.PtrToStringUTF8(sqlite3_column_text(q, 1)) ?? "");
                    values.Add((float)sqlite3_column_double(q, 2));
                    rows++;
                }
                _ = sqlite3_finalize(q);
                if (step != 101) throw new InvalidDataException("The old database stopped early (code " + step + ").");
                if (ids.Count > 0) into.Add(at, ids, CollectionsMarshal.AsSpan(values));
                into.Finish();
            }
            finally { _ = sqlite3_close_v2(db); }
            history.Merge(temporary);
            return rows;
        }
        finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
    }
    static void Check(int code, string what) { if (code != 0) throw new InvalidDataException($"Could not {what} the old database (code {code})."); }
    const string Lib = "winsqlite3";
    [DllImport(Lib)] static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string file, out nint db, int flags, string? vfs);
    [DllImport(Lib)] static extern int sqlite3_prepare_v2(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int size, out nint query, nint tail);
    [DllImport(Lib)] static extern int sqlite3_step(nint q);
    [DllImport(Lib)] static extern long sqlite3_column_int64(nint q, int i);
    [DllImport(Lib)] static extern nint sqlite3_column_text(nint q, int i);
    [DllImport(Lib)] static extern double sqlite3_column_double(nint q, int i);
    [DllImport(Lib)] static extern int sqlite3_finalize(nint q);
    [DllImport(Lib)] static extern int sqlite3_close_v2(nint db);
}
