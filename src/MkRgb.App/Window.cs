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
    WebView2 view = Blank();
    static WebView2 Blank() => new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Back };
    /// <summary>Nothing before the web part is ready, and nothing after it died.</summary>
    CoreWebView2? Core { get { try { return view.CoreWebView2; } catch (InvalidOperationException) { return null; } } }
    string? picture, preview, scenes;
    readonly System.Windows.Forms.Timer look = new() { Interval = 250 };
    bool resting, seen = true, full, dark;
    nint power;
    readonly Rectangle? back;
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
        if (studio.WindowPlace is [var x, var y, var w, var h, _] && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new(x + 60, y, Math.Max(1, w - 120), 40))))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = new(x, y, Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
            back = new(x, y, w, h);
        }
        Controls.Add(view);
        look.Tick += (_, _) => Look();
        studio.Host = this;
    }
    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // On a screen with another scale than the main one, Windows Forms has just resized the window, a bit more every time.
        if (back is { } b)
        {
            Bounds = new(b.X, b.Y, Math.Max(b.Width, MinimumSize.Width), Math.Max(b.Height, MinimumSize.Height));
            if (studio.WindowPlace[4] == 1) WindowState = FormWindowState.Maximized;
        }
        var dark = 1; var round = 2;
        _ = DwmSetWindowAttribute(Handle, 20, ref dark, 4);
        _ = DwmSetWindowAttribute(Handle, 33, ref round, 4);
        await Begin();
    }
    int tries; long triedAt;
    /// <summary>The web part is a program of its own. When it dies a new one takes its place, unless that keeps happening.</summary>
    async void Renew()
    {
        if (IsDisposed || Disposing) return;
        if (Environment.TickCount64 - triedAt > 60_000) tries = 0;
        triedAt = Environment.TickCount64;
        if (++tries > 3) { Fail("The window of MK RGB keeps closing."); return; }
        var old = view;
        Controls.Add(view = Blank());
        Controls.Remove(old);
        try { old.Dispose(); } catch (Exception e) when (e is COMException or InvalidOperationException) { }
        resting = false;
        await Begin();
    }
    void Fail(string what)
    {
        MessageBox.Show(this, what + " Your lights keep running. If this happens again, restart your PC.", "MK RGB");
        Close();
    }
    /// <summary>Starts the web part and opens the interface in it.</summary>
    async Task Begin()
    {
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
            // The interface needs none of these, so nothing in it can ask for them either.
            core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, a) => a.Cancel = true;
            core.ProcessFailed += (_, a) =>
            {
                if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) BeginInvoke(Renew);
                else if (a.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) core.Reload();
            };
            core.WebMessageReceived += async (_, a) =>
            {
                if (!a.Source.StartsWith($"https://{Address}/")) return;
                var reply = await studio.Call(a.TryGetWebMessageAsString());
                if (!IsDisposed) Core?.PostWebMessageAsString(reply);
            };
            // A page that starts while it is covered or minimized does not know that yet.
            core.NavigationCompleted += (_, _) => Tell();
            studio.Push -= Post;
            studio.Push += Post;
            studio.Watch(true);
            studio.Pause(!seen);
            _ = Rest(WindowState == FormWindowState.Minimized);
            Look();
            look.Start();
            core.Navigate($"https://{Address}/index.html");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "MK RGB needs Microsoft Edge WebView2, which is normally part of Windows. Install it from microsoft.com/edge/webview2, then open MK RGB again. Your lights keep running.", "MK RGB");
            Close();
        }
        catch (Exception e)
        {
            // Closed again before it was ready.
            if (IsDisposed || Disposing) return;
            Program.Log(e);
            Fail("The window of MK RGB could not be opened.");
        }
    }
    void Post(string text)
    {
        if (!IsHandleCreated || IsDisposed) return;
        void Send(string? s) { if (!IsDisposed && s != null) Core?.PostWebMessageAsString(s); }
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
        if (IsHandleCreated && WindowState != FormWindowState.Minimized) full = WindowState == FormWindowState.Maximized;
        _ = Rest(WindowState == FormWindowState.Minimized);
        if (look.Enabled) Look();
    }
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Listen();
        if (look.Enabled) Look();
    }
    /// <summary>Stops all drawing while nobody can see the window. The last picture stays, so there is nothing to notice when it comes back.</summary>
    void Look()
    {
        var now = WindowState != FormWindowState.Minimized && !studio.Locked && !dark && !Sight.Covered(Handle);
        if (now == seen) return;
        seen = now;
        look.Interval = now ? 250 : 100; // Looks more often while covered, to be back right away.
        studio.Pause(!now);
        Tell();
    }
    /// <summary>Gives the page the keyboard back. It loses it when minimized, and then thinks another program is in front.</summary>
    void Listen() { if (view.Visible && ActiveForm == this && !view.ContainsFocus) { ActiveControl = view; view.Focus(); } }
    void Tell() => Core?.PostWebMessageAsString(seen ? "V1" : "V0");
    /// <summary>A minimized window sleeps completely and hands back what memory it can.</summary>
    async Task Rest(bool on)
    {
        if (Core is not { } core || resting == on) return;
        resting = on;
        view.Visible = !on;
        Listen();
        core.MemoryUsageTargetLevel = on ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        try { if (on) await core.TrySuspendAsync(); else core.Resume(); } catch (Exception e) when (e is COMException or InvalidOperationException) { }
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        var b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        studio.WindowPlace = [b.X, b.Y, b.Width, b.Height, full ? 1 : 0];
        base.OnFormClosing(e);
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        look.Dispose();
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
    public void Reveal() { if (WindowState == FormWindowState.Minimized) ShowWindow(Handle, 9); Show(); Activate(); SetForegroundWindow(Handle); }

    static readonly Guid display = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); power = RegisterPowerSettingNotification(Handle, display, 0); }
    protected override void OnHandleDestroyed(EventArgs e) { if (power != 0) UnregisterPowerSettingNotification(power); power = 0; base.OnHandleDestroyed(e); }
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
        // Windows says when the screens go off and on. Nobody sees the window then either.
        if (m.Msg == 0x218 && m.WParam == 0x8013 && Marshal.PtrToStructure<PowerSetting>(m.LParam) is var p && p.What == display)
        {
            dark = p.Value == 0;
            if (look.Enabled) Look();
        }
        base.WndProc(ref m);
    }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PowerSetting { public Guid What; public int Length, Value; }
    [DllImport("user32")] static extern nint RegisterPowerSettingNotification(nint to, in Guid what, int flags);
    [DllImport("user32")] static extern bool UnregisterPowerSettingNotification(nint registration);
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool IsZoomed(nint w);
    [DllImport("user32")] static extern bool ShowWindow(nint w, int how);
    [DllImport("user32")] static extern int GetSystemMetricsForDpi(int i, uint dpi);
    [DllImport("user32")] static extern bool SetForegroundWindow(nint w);
    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint w, int a, ref int v, int size);
}
