using System.Runtime.InteropServices;

namespace MkRgb.App;

/// <summary>Tells whether any part of a window can be seen. A web view is told when it is minimized, but not when other windows lie over it.</summary>
public static class Sight
{
    /// <summary>True when the windows above leave nothing of this one on any screen.</summary>
    public static bool Covered(Rectangle window, IEnumerable<Rectangle> screens, IEnumerable<Rectangle> above)
    {
        List<Rectangle> left = [.. screens.Select(s => Rectangle.Intersect(s, window)).Where(r => r is { Width: > 0, Height: > 0 })];
        foreach (var a in above)
        {
            if (left.Count == 0) break;
            left = [.. left.SelectMany(r => Minus(r, a))];
        }
        return left.Count == 0;
    }
    static IEnumerable<Rectangle> Minus(Rectangle r, Rectangle a)
    {
        var cut = Rectangle.Intersect(r, a);
        if (cut.Width <= 0 || cut.Height <= 0) { yield return r; yield break; }
        if (cut.Top > r.Top) yield return Rectangle.FromLTRB(r.Left, r.Top, r.Right, cut.Top);
        if (cut.Bottom < r.Bottom) yield return Rectangle.FromLTRB(r.Left, cut.Bottom, r.Right, r.Bottom);
        if (cut.Left > r.Left) yield return Rectangle.FromLTRB(r.Left, cut.Top, cut.Left, cut.Bottom);
        if (cut.Right < r.Right) yield return Rectangle.FromLTRB(cut.Right, cut.Top, r.Right, cut.Bottom);
    }
    public static bool Covered(nint window)
    {
        if (Cloaked(window)) return true; // On another virtual desktop.
        return Bounds(window) is { } place && Covered(place, Screen.AllScreens.Select(s => s.Bounds), Above(window));
    }
    /// <summary>The solid windows in front of this one. When in doubt a window is left out, so the picture never stops while you can see it.</summary>
    static List<Rectangle> Above(nint window)
    {
        List<Rectangle> found = [];
        // Windows are listed from front to back.
        EnumWindows((w, _) =>
        {
            if (w == window) return false;
            if (IsWindowVisible(w) && !IsIconic(w) && Solid(w) && !Cloaked(w) && Bounds(w) is { } r) found.Add(r);
            return true;
        }, 0);
        return found;
    }
    static bool Solid(nint w)
    {
        const int Transparent = 0x20, Tool = 0x80, Layered = 0x80000;
        var style = GetWindowLongW(w, -20);
        if ((style & Transparent) != 0) return false; // Overlays that let clicks through.
        // Floating tools are often larger than what they show. The taskbar is one too, but it is solid.
        if ((style & Tool) != 0) { var name = new char[32]; if (new string(name, 0, GetClassNameW(w, name, name.Length)) is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd")) return false; }
        if ((style & Layered) != 0 && (!GetLayeredWindowAttributes(w, out _, out var alpha, out var flags) || (flags & 1) != 0 || (flags & 2) != 0 && alpha < 255)) return false;
        var shape = CreateRectRgn(0, 0, 0, 0);
        try { return GetWindowRgn(w, shape) != 3; } // Cut into another shape.
        finally { DeleteObject(shape); }
    }
    static bool Cloaked(nint w) => DwmGetWindowAttribute(w, 14, out int hidden, 4) == 0 && hidden != 0;
    /// <summary>The part you see, without the invisible border around a window.</summary>
    static Rectangle? Bounds(nint w) => DwmGetWindowAttribute(w, 9, out Rect r, 16) == 0 ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;

    struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool Each(nint window, nint arg);
    [DllImport("user32")] static extern bool EnumWindows(Each each, nint arg);
    [DllImport("user32")] static extern bool IsWindowVisible(nint w);
    [DllImport("user32")] static extern bool IsIconic(nint w);
    [DllImport("user32")] static extern int GetWindowLongW(nint w, int index);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassNameW(nint w, [Out] char[] name, int size);
    [DllImport("user32")] static extern bool GetLayeredWindowAttributes(nint w, out uint color, out byte alpha, out uint flags);
    [DllImport("user32")] static extern int GetWindowRgn(nint w, nint region);
    [DllImport("gdi32")] static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint w, int a, out int v, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint w, int a, out Rect v, int size);
}
