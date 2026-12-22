using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using MkRgb.Core;

namespace MkRgb.App;

/// <summary>The interface. It is created when opened and completely removed when closed to the tray.</summary>
public sealed class StudioWindow : Form, IHost
{
    const string Address = "mkrgb.example";
    static readonly Color Back = Color.FromArgb(12, 11, 13);
    readonly Studio studio;
    readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Back };
    string? picture, preview, scenes;
    bool resting;
    int pictureQueued, previewQueued, scenesQueued;
    public StudioWindow(Studio studio)
    {
        this.studio = studio;
        Text = "MK RGB";
        BackColor = Back;
        Icon = Program.Icon;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var scale = DeviceDpi / 96f;
        MinimumSize = new((int)(900 * scale), (int)(620 * scale));
        Size = new(Math.Min(area.Width - 40, (int)(1360 * scale)), Math.Min(area.Height - 40, (int)(860 * scale)));
        // Back where it was, unless that screen is gone.
        if (studio.WindowPlace is [var x, var y, var w, var h, var full] && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new(x + 60, y, Math.Max(1, w - 120), 40))))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = new(x, y, Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
            if (full == 1) WindowState = FormWindowState.Maximized;
        }
        Controls.Add(view);
        studio.Host = this;
    }
    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        var dark = 1; var round = 2;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        _ = DwmSetWindowAttribute(Handle, 33, ref round, 4);
        try
        {
            var options = new CoreWebView2EnvironmentOptions("--disable-features=Translate,msSmartScreenProtection --disable-background-networking");
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.UserData, "WebView"), options);
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;
            var s = core.Settings;
            s.AreDefaultContextMenusEnabled = s.AreDevToolsEnabled = s.IsStatusBarEnabled = s.IsZoomControlEnabled = s.AreBrowserAcceleratorKeysEnabled = false;
            s.IsPasswordAutosaveEnabled = s.IsGeneralAutofillEnabled = s.IsSwipeNavigationEnabled = false;
            s.IsNonClientRegionSupportEnabled = true;
            core.SetVirtualHostNameToFolderMapping(Address, Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
            core.NavigationStarting += (_, a) => a.Cancel = !a.Uri.StartsWith($"https://{Address}/");
            core.NewWindowRequested += (_, a) => a.Handled = true;
            core.ProcessFailed += (_, a) => { if (a.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) core.Reload(); };
            core.WebMessageReceived += async (_, a) =>
            {
                if (!a.Source.StartsWith($"https://{Address}/")) return;
                var reply = await studio.Call(a.TryGetWebMessageAsString());
                if (!IsDisposed && view.CoreWebView2 != null) view.CoreWebView2.PostWebMessageAsString(reply);
            };
            studio.Push += Post;
            studio.Watch(WindowState != FormWindowState.Minimized);
            core.Navigate($"https://{Address}/index.html");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "MK RGB needs Microsoft Edge WebView2, which is normally part of Windows. Install it from microsoft.com/edge/webview2, then open MK RGB again. Your lights keep running.", "MK RGB");
            Close();
        }
    }
    void Post(string text)
    {
        if (!IsHandleCreated || IsDisposed) return;
        void Send(string? s) { if (!IsDisposed && s != null) view.CoreWebView2?.PostWebMessageAsString(s); }
        try
        {
            // Pictures are replaced many times a second. Only the newest one waits, so they never pile up and the last one always arrives.
            switch (text[0])
            {
                case 'F':
                    Volatile.Write(ref picture, text);
                    if (Interlocked.Exchange(ref pictureQueued, 1) == 0) BeginInvoke(() => { Interlocked.Exchange(ref pictureQueued, 0); Send(Volatile.Read(ref picture)); });
                    break;
                case 'P':
                    Volatile.Write(ref preview, text);
                    if (Interlocked.Exchange(ref previewQueued, 1) == 0) BeginInvoke(() => { Interlocked.Exchange(ref previewQueued, 0); Send(Volatile.Read(ref preview)); });
                    break;
                case 'N':
                    Volatile.Write(ref scenes, text);
                    if (Interlocked.Exchange(ref scenesQueued, 1) == 0) BeginInvoke(() => { Interlocked.Exchange(ref scenesQueued, 0); Send(Volatile.Read(ref scenes)); });
                    break;
                default: BeginInvoke(() => Send(text)); break;
            }
        }
        catch (InvalidOperationException) { } // Closing.
    }
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        studio?.Watch(WindowState != FormWindowState.Minimized);
        _ = Rest(WindowState == FormWindowState.Minimized);
    }
    /// <summary>A minimized window sleeps completely and hands back what memory it can.</summary>
    async Task Rest(bool on)
    {
        if (view?.CoreWebView2 is not { } core || resting == on) return;
        resting = on;
        view.Visible = !on;
        core.MemoryUsageTargetLevel = on ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        try { if (on) await core.TrySuspendAsync(); else core.Resume(); } catch (Exception e) when (e is COMException or InvalidOperationException) { }
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        studio.WindowPlace = [b.X, b.Y, b.Width, b.Height, WindowState == FormWindowState.Maximized ? 1 : 0];
        base.OnFormClosing(e);
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        studio.Push -= Post;
        studio.Watch(false);
        if (studio.Host == this) studio.Host = null;
        view.Dispose();
        base.OnFormClosed(e);
    }
    public string? PickSave(string name, string filter) => Invoke(() => { using var d = new SaveFileDialog { FileName = name, Filter = filter }; return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null; });
    public void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    public void Window(string command) => BeginInvoke(() =>
    {
        switch (command)
        {
            case "min": WindowState = FormWindowState.Minimized; break;
            case "max": WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case "close": Close(); break;
        }
    });
    public void Reveal() { if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Show(); Activate(); SetForegroundWindow(Handle); }

    /// <summary>Removes the title bar but keeps the real window frame, so snapping, shadows and resizing still work.</summary>
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x83 && m.WParam != 0)
        {
            var before = Marshal.PtrToStructure<Rect>(m.LParam);
            base.WndProc(ref m);
            var r = Marshal.PtrToStructure<Rect>(m.LParam);
            r.Top = before.Top + (IsZoomed(Handle) ? GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi) : 1);
            Marshal.StructureToPtr(r, m.LParam, false);
            m.Result = 0;
            return;
        }
        base.WndProc(ref m);
    }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool IsZoomed(nint w);
    [DllImport("user32")] static extern int GetSystemMetricsForDpi(int i, uint dpi);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint w);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint w, int a, ref int v, int size);
}
