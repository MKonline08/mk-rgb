using Microsoft.Win32;

namespace MkRgb.App;

/// <summary>The tray icon, its menu and the global shortcuts. This is all that stays loaded while the window is closed.</summary>
public sealed class Tray : ApplicationContext
{
    readonly Studio studio;
    readonly NotifyIcon icon;
    readonly Shortcuts keys;
    readonly Control ui = new();
    readonly RegisteredWaitHandle wait;
    StudioWindow? window;
    public Tray(Studio studio, EventWaitHandle open, bool show)
    {
        this.studio = studio;
        _ = ui.Handle;
        var menu = new ContextMenuStrip { RenderMode = ToolStripRenderMode.System };
        menu.Opening += (_, e) => { Fill(menu); e.Cancel = false; };
        icon = new() { Icon = Program.Icon, Text = "MK RGB", Visible = true, ContextMenuStrip = menu };
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Open(); };
        studio.Notify += text => ui.BeginInvoke(() => icon.ShowBalloonTip(5000, "MK RGB", text, ToolTipIcon.Info));
        // Read only when the mouse is on the icon, so it costs nothing the rest of the time.
        icon.MouseMove += (_, _) => { var text = studio.Summary; if (icon.Text != text) icon.Text = text; };
        keys = new(studio.Shortcut);
        studio.ShortcutsChanged += Bind;
        Bind();
        // Starting MK RGB a second time opens the window of the first one.
        wait = ThreadPool.RegisterWaitForSingleObject(open, (_, _) => ui.BeginInvoke(Open), null, -1, false);
        SystemEvents.SessionEnded += Leave;
        if (show) Open();
    }
    /// <summary>Windows shuts down, or a new version is about to be installed. There may be no time for anything after saving.</summary>
    void Leave(object? sender, SessionEndedEventArgs e) { studio.Save(); window?.Close(); ExitThread(); }
    void Bind() => ui.BeginInvoke(() => studio.ShortcutsTaken = keys.Use(studio.Shortcuts));
    void Fill(ContextMenuStrip menu)
    {
        menu.Items.Clear();
        menu.Items.Add("Open MK RGB", null, (_, _) => Open()).Font = new(menu.Font, FontStyle.Bold);
        ((ToolStripMenuItem)menu.Items.Add("Lights on\t" + studio.Shortcuts.GetValueOrDefault("toggle"), null, (_, _) => studio.Toggle())).Checked = studio.LightsOn;
        var bright = (ToolStripMenuItem)menu.Items.Add("Brightness");
        foreach (var step in new[] { 100, 75, 50, 25, 10 })
            ((ToolStripMenuItem)bright.DropDownItems.Add(step + "%", null, (_, _) => studio.SetBrightness(step / 100d))).Checked = Math.Abs(studio.Brightness - step / 100d) < .005;
        menu.Items.Add("Next scene\t" + studio.Shortcuts.GetValueOrDefault("next"), null, (_, _) => studio.NextScene());
        menu.Items.Add(new ToolStripSeparator());
        foreach (var (id, name, active) in studio.Scenes.Take(20))
            ((ToolStripMenuItem)menu.Items.Add(name.Replace("&", "&&"), null, (_, _) => studio.Activate(id))).Checked = active;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => { window?.Close(); ExitThread(); });
    }
    void Open()
    {
        if (window is null)
        {
            window = new(studio);
            window.FormClosed += (_, _) => { window = null; ui.BeginInvoke(() => GC.Collect(2, GCCollectionMode.Aggressive, true, true)); };
        }
        window.Reveal();
    }
    protected override void ExitThreadCore()
    {
        SystemEvents.SessionEnded -= Leave;
        wait.Unregister(null);
        icon.Visible = false;
        icon.Dispose();
        studio.ShortcutsChanged -= Bind;
        keys.Dispose();
        base.ExitThreadCore();
    }
}
