using System.Diagnostics;
using MkRgb.Core;
using MkRgb.Hardware;

namespace MkRgb.Tests;

/// <summary>Runs the real service program next to the installed one, in the mode where it cannot change fans.</summary>
public class ServiceTests
{
    static string Program => Environment.GetEnvironmentVariable("MKRGB_SERVICE") ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/MkRgb.Service/bin/Release/net10.0-windows/MkRgb.Service.exe"));
    [Fact]
    public async Task TheServiceAnswersAndRefusesUnsafeRequests()
    {
        var folder = Directory.CreateTempSubdirectory("mk-rgb-service-").FullName;
        PipeClient.Name = "MkRgb.Hardware.v1.check";
        using var p = Process.Start(new ProcessStartInfo(Program, $"--check \"{folder}\"") { CreateNoWindow = true })!;
        try
        {
            HardwareSnapshot? s = null;
            for (var i = 0; i < 60 && (s is null || s.Sensors.Count == 0); i++)
                try { s = await PipeClient.Call<HardwareSnapshot>("snapshot"); await Task.Delay(100); }
                catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException) { await Task.Delay(200); }
            Assert.True(s?.Sensors.Count > 0);
            var v = await PipeClient.Call<SensorValues>("values", s.Catalog());
            Assert.Equal(s.Catalog(), v.Catalog);
            Assert.Equal(s.Sensors.Count, v.Values.Length);
            Assert.Empty((await PipeClient.Call<SensorValues>("values", "old list")).Values);
            Assert.True(await PipeClient.Call<bool>("watch"));
            Assert.Empty(await PipeClient.Call<Dictionary<string, CalibrationResult>>("calibrations"));
            var policy = new FanPolicy { ChannelId = "/made/up", Enabled = true, Sources = [new() { SensorId = "cpu" }] };
            await Assert.ThrowsAsync<InvalidOperationException>(() => PipeClient.Call<bool>("apply", new[] { policy }));
            await Assert.ThrowsAsync<InvalidOperationException>(() => PipeClient.Call<CalibrationResult>("calibrate", new CalibrationRequest("x", "y", "z", false, false)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => PipeClient.Call<bool>("format"));
            Assert.True(await PipeClient.Call<bool>("apply", Array.Empty<FanPolicy>()));
        }
        finally { p.Kill(); await p.WaitForExitAsync(); Directory.Delete(folder, true); }
    }
}
