using System.Numerics;
using System.Runtime.InteropServices;
using MkRgb.Core;
using NAudio.Dsp;
using Complex = NAudio.Dsp.Complex;
using NAudio.Wave;

namespace MkRgb.App;

/// <summary>Sound and screen capture. Each runs only while an effect that needs it is on.</summary>
public sealed class Inputs(Signals live) : IDisposable
{
    const int Window = 1024;
    volatile WasapiLoopbackCapture? audio;
    volatile bool audioLost;
    int switching;
    readonly float[] samples = new float[Window], goal = new float[Signals.Bands];
    readonly Complex[] fft = new Complex[Window];
    int filled;
    float loudest = .02f, bassGoal;
    long heard, retryAudio;
    Thread? screen;
    volatile bool screenOn;
    volatile bool forLights, forScreen;
    public string? Problem { get; private set; }

    /// <summary>The screen of a cooler shows music. It has its own thread, because the lights may be asleep.</summary>
    public void Hear(bool on, float dt)
    {
        forScreen = on;
        if (forLights) return;
        Sound(on);
        if (on) Smooth(dt);
    }
    /// <summary>Called every frame by the render thread, so it must never wait: Windows can take long to open or close sound.</summary>
    public void Want(bool sound, bool picture)
    {
        if (picture && screen is null) { screenOn = true; screen = new(Capture) { IsBackground = true, Name = "Screen colors", Priority = ThreadPriority.BelowNormal }; screen.Start(); }
        if (!picture && screen != null) { screenOn = false; screen = null; }
        forLights = sound;
        Sound(sound || forScreen);
    }
    void Sound(bool sound)
    {
        var on = audio != null;
        if (sound == on && !(on && audioLost)) return;
        if (sound && !on && Environment.TickCount64 < retryAudio) return;
        if (Interlocked.Exchange(ref switching, 1) != 0) return;
        Task.Run(() => { try { if (audio != null) StopAudio(); else StartAudio(); } finally { Volatile.Write(ref switching, 0); } });
    }
    void StartAudio()
    {
        WasapiLoopbackCapture? a = null;
        try
        {
            a = new();
            a.DataAvailable += (_, e) => Hear(a.WaveFormat, e.Buffer.AsSpan(0, e.BytesRecorded));
            // The device was unplugged or changed. Only a flag is set here, because closing waits for this very thread.
            a.RecordingStopped += (_, _) => audioLost = true;
            audioLost = false;
            a.StartRecording();
            audio = a;
            Problem = null;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or NAudio.MmException)
        {
            a?.Dispose();
            Problem = "MK RGB can't hear any sound: no speakers or headphones are active.";
            retryAudio = Environment.TickCount64 + 3000;
        }
    }
    void StopAudio()
    {
        var a = audio;
        if (audioLost) retryAudio = Environment.TickCount64 + 1000;
        try { a?.StopRecording(); a?.Dispose(); }
        catch (Exception e) when (e is COMException or InvalidOperationException or NAudio.MmException) { } // It went away by itself.
        audio = null;
        Array.Clear(goal);
        bassGoal = 0;
    }
    void Hear(WaveFormat format, ReadOnlySpan<byte> data)
    {
        if (format.BitsPerSample != 32) return; // Shared-mode mixes are always 32-bit float.
        var all = MemoryMarshal.Cast<byte, float>(data);
        for (var i = 0; i + format.Channels <= all.Length; i += format.Channels)
        {
            var v = format.Channels > 1 ? (all[i] + all[i + 1]) / 2 : all[i];
            samples[filled++] = float.IsFinite(v) ? v : 0;
            if (filled < Window) continue;
            Analyze(format.SampleRate);
            // Half overlap doubles the update rate without losing bass detail.
            Array.Copy(samples, Window / 2, samples, 0, Window / 2);
            filled = Window / 2;
        }
    }
    void Analyze(int rate)
    {
        for (var i = 0; i < Window; i++) { fft[i].X = samples[i] * (float)FastFourierTransform.HannWindow(i, Window); fft[i].Y = 0; }
        FastFourierTransform.FFT(true, 10, fft);
        float bass = 0, top = 0;
        for (var b = 0; b < Signals.Bands; b++)
        {
            // 40 Hz to 14 kHz in equal musical steps.
            double Bin(double k) => 40 * Math.Pow(350, k / Signals.Bands) / rate * Window;
            int from = Math.Max(1, (int)Bin(b)), to = Math.Max(from + 1, (int)Bin(b + 1));
            float peak = 0;
            for (var k = from; k < to && k < Window / 2; k++) peak = MathF.Max(peak, MathF.Sqrt(fft[k].X * fft[k].X + fft[k].Y * fft[k].Y));
            peak *= 1 + b * .09f; // Treble carries less energy.
            goal[b] = peak;
            top = MathF.Max(top, peak);
            if (b < 6) bass = MathF.Max(bass, peak);
        }
        // Follow the volume, so quiet music still fills the lights.
        loudest = MathF.Max(MathF.Max(top, loudest * .9985f), .004f);
        for (var b = 0; b < goal.Length; b++) goal[b] = MathF.Pow(goal[b] / loudest, .8f);
        bassGoal = MathF.Pow(bass / loudest, 1.5f);
        heard = Environment.TickCount64;
    }
    /// <summary>Fast rise, soft fall. Windows sends nothing at all during silence, so this also fades out.</summary>
    public void Smooth(float dt)
    {
        var quiet = Environment.TickCount64 - heard > 150;
        float up = 1 - MathF.Exp(-dt * 45), down = 1 - MathF.Exp(-dt * 7);
        for (var i = 0; i < goal.Length; i++) { var g = quiet ? 0 : goal[i]; live.Spectrum[i] += (g - live.Spectrum[i]) * (g > live.Spectrum[i] ? up : down); }
        var x = quiet ? 0 : bassGoal;
        live.Bass += (x - live.Bass) * (x > live.Bass ? up : down);
    }

    /// <summary>
    /// Windows shrinks the desktop to a strip of 32 by 8 pixels for us, so only 1 KB is ever read back per frame.
    /// </summary>
    void Capture()
    {
        const int W = Signals.ScreenZones, H = 8;
        var desktop = GetDC(0);
        var memory = CreateCompatibleDC(desktop);
        var info = new BitmapInfo { Size = 40, Width = W, Height = -H, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(memory, ref info, 0, out var bits, 0, 0);
        var old = SelectObject(memory, bitmap);
        SetStretchBltMode(memory, 4);
        try
        {
            while (screenOn)
            {
                StretchBlt(memory, 0, 0, W, H, desktop, 0, 0, GetSystemMetrics(0), GetSystemMetrics(1), 0x00CC0020);
                GdiFlush();
                unsafe
                {
                    var p = (byte*)bits;
                    for (var x = 0; x < W; x++)
                    {
                        float r = 0, g = 0, b = 0, w = .0001f;
                        for (var y = 0; y < H; y++)
                        {
                            var q = p + (y * W + x) * 4;
                            // Colorful pixels count for more, or everything averages out to grey.
                            var k = 8 + Math.Max(q[0], Math.Max(q[1], q[2])) - Math.Min(q[0], Math.Min(q[1], q[2]));
                            b += q[0] * k; g += q[1] * k; r += q[2] * k; w += k;
                        }
                        live.Screen[x] = Vector3.Lerp(live.Screen[x], new Vector3(r, g, b) / w / 255, .35f);
                    }
                }
                Thread.Sleep(33);
            }
        }
        finally
        {
            SelectObject(memory, old); DeleteObject(bitmap); DeleteDC(memory); _ = ReleaseDC(0, desktop);
            Array.Clear(live.Screen);
        }
    }
    public void Dispose() { forScreen = false; Want(false, false); }

    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important, Colors; }
    [DllImport("user32")] static extern nint GetDC(nint w);
    [DllImport("user32")] static extern int ReleaseDC(nint w, nint dc);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32")] static extern bool GdiFlush();
    [DllImport("gdi32")] static extern bool StretchBlt(nint to, int x, int y, int w, int h, nint from, int sx, int sy, int sw, int sh, uint op);
}
