using System.Diagnostics;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

public class RgbAppsTests
{
    /// <summary>A harmless program under a made-up name, so no real app is ever touched.</summary>
    static (RgbApp App, Process Process, string File) Pretend(string name)
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory("mk-rgb-app-").FullName, name + ".exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), file);
        return (new(name, name, false, name), Process.Start(new ProcessStartInfo(file, "-n 60 127.0.0.1") { CreateNoWindow = true })!, file);
    }
    [Fact]
    public async Task OnlyTheChosenAppIsClosed()
    {
        var (closing, a, fileA) = Pretend("mkrgb-test-light");
        var (staying, b, fileB) = Pretend("mkrgb-test-keep");
        try
        {
            Assert.Equal([closing, staying], RgbApps.Open([closing, staying]));
            var (closed, stuck) = await RgbApps.CloseAsync([closing], TimeSpan.FromSeconds(1), default);
            Assert.Equal([closing.Name], closed);
            Assert.Empty(stuck);
            Assert.True(a.HasExited);
            Assert.False(b.HasExited);
            Assert.Equal([staying], RgbApps.Open([closing, staying]));
        }
        finally { foreach (var (p, f) in new[] { (a, fileA), (b, fileB) }) { if (!p.HasExited) p.Kill(); p.WaitForExit(); File.Delete(f); Directory.Delete(Path.GetDirectoryName(f)!); } }
    }
    [Fact]
    public async Task NothingOpenMeansNothingToDo()
    {
        var (closed, stuck) = await RgbApps.CloseAsync([new("none", "none", false, "mkrgb-not-there")], TimeSpan.FromSeconds(1), default);
        Assert.Empty(closed); Assert.Empty(stuck);
    }
    [Fact]
    public void AppsThatCanRunFansAreKeptUntilChosen()
    {
        Assert.Equal(RgbApps.KeptAtFirst.Order(), new AppSettings().KeepOpen.Order());
        Assert.True(new AppSettings().CloseOthers);
        Assert.Equal(RgbApps.All.Count, RgbApps.All.Select(a => a.Id).Distinct().Count());
        // Fan tools, Windows services and MK RGB's own OpenRGB must never be on the list.
        Assert.DoesNotContain(RgbApps.All.SelectMany(a => a.Processes), n => n.Contains("FanControl", StringComparison.OrdinalIgnoreCase) || n.Contains("Service", StringComparison.OrdinalIgnoreCase) || n.Equals("OpenRGB", StringComparison.OrdinalIgnoreCase));
    }
}
