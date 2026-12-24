using System.Buffers.Binary;
using System.Diagnostics;

namespace MkRgb.Hardware;

// Written from public notes and open source programs for these coolers; docs/cooler-screens.md lists them.
// On most of them the same connection could also change the pump. So every message goes through OnlyThese,
// which refuses whatever is not on that cooler's short list.

/// <summary>Short messages to and from a device. The first byte is the number of the message where the device uses numbers.</summary>
public interface IReports : IDisposable
{
    void Write(ReadOnlySpan<byte> report);
    /// <summary>Changes a setting of the device.</summary>
    void Feature(ReadOnlySpan<byte> report);
    /// <summary>The next message from the device, or null when none came in time.</summary>
    byte[]? Read(int milliseconds);
}
/// <summary>The wide connection some coolers have for pictures.</summary>
public interface IPipe : IDisposable
{
    /// <summary>Sends everything as one transfer.</summary>
    void Write(ReadOnlyMemory<byte> data);
    byte[]? Read(int length, int milliseconds);
}
/// <summary>Lets only the listed messages through.</summary>
public sealed class OnlyThese(IReports inner, params byte[][] safe) : IReports
{
    void Check(ReadOnlySpan<byte> report)
    {
        foreach (var s in safe) if (report.StartsWith(s)) return;
        throw new InvalidOperationException("This message is not on the list of safe ones, so it was not sent.");
    }
    public void Write(ReadOnlySpan<byte> report) { Check(report); inner.Write(report); }
    public void Feature(ReadOnlySpan<byte> report) { Check(report); inner.Feature(report); }
    public byte[]? Read(int milliseconds) => inner.Read(milliseconds);
    public void Dispose() => inner.Dispose();
    /// <summary>Waits for an answer and skips what the device says on its own in between.</summary>
    public byte[]? Answer(int milliseconds, Func<byte[], bool> fits)
    {
        var time = Stopwatch.StartNew();
        while (milliseconds - (int)time.ElapsedMilliseconds is > 0 and var left)
            if (Read(left) is { } r && fits(r)) return r;
        return null;
    }
}

/// <summary>Corsair's round screens. They are a USB device of their own, so nothing here can reach the pump.</summary>
public sealed class CorsairScreen(IReports reports, byte kind) : IScreenLink
{
    const int Piece = 1016;
    readonly OnlyThese reports = new(reports, [2, 5], [3, 0x1E, 1, 1], [3, 0x1D, 0, 1]);
    readonly byte[] report = new byte[1024];
    public ScreenFormat Format => ScreenFormat.Jpeg;
    public (int Width, int Height) Size => (480, 480);
    public int MaxFps => 15;
    public double Repeat => 1;
    public int MaxBytes => 255 * Piece;
    public void Show(byte[] picture)
    {
        var count = (picture.Length + Piece - 1) / Piece;
        for (var i = 0; i < count; i++)
        {
            var part = picture.AsSpan(i * Piece, Math.Min(Piece, picture.Length - i * Piece));
            Array.Clear(report);
            // The third byte is 1 on the newer Link screens. Other values are known to lock up some of these.
            (report[0], report[1], report[2], report[3]) = (2, 5, kind, (byte)(i == count - 1 ? 1 : 0));
            BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(4), (ushort)i);
            BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(6), (ushort)part.Length);
            part.CopyTo(report.AsSpan(8));
            reports.Write(report);
        }
    }
    public void Leave() { reports.Feature([3, 0x1E, 1, 1]); reports.Feature([3, 0x1D, 0, 1]); }
    public void Dispose() => reports.Dispose();
}

/// <summary>The ASUS ROG Ryujin II and III. Pictures go straight to the screen; nothing is saved in the cooler.</summary>
public sealed class RyujinScreen : IScreenLink
{
    const int Bytes = 320 * 240 * 3, Piece = 4096;
    // The length of one picture is part of the message.
    static readonly byte[] picture = [0xEC, 0x7F, 3, 0x00, 0x84, 0x03], mode = [0xEC, 0x51, 0x20], firmware = [0xEC, 0x82], wake = [0xEC, 0x5C, 0x10], own = [0xEC, 0x51, 0x14];
    readonly OnlyThese reports;
    readonly IPipe pipe;
    readonly bool announces;
    int shown;
    public ScreenFormat Format => ScreenFormat.Bgr888;
    public (int Width, int Height) Size => (320, 240);
    public int MaxFps => 15;
    // It goes back to its own animation as soon as pictures stay away.
    public double Repeat => .2;
    /// <param name="announces">The Ryujin II wants to hear about each picture before it comes.</param>
    public RyujinScreen(IReports reports, IPipe pipe, bool announces)
    {
        this.reports = new(reports, picture, mode, firmware, wake, own); this.pipe = pipe; this.announces = announces;
        this.reports.Write(firmware);
        if (this.reports.Answer(800, r => r.Length > 2 && r[0] == 0xEC && r[1] == 2) is null) throw new IOException("The cooler gave no answer.");
        if (!announces) { this.reports.Write(wake); Thread.Sleep(50); }
        this.reports.Write(mode); Thread.Sleep(100);
        if (announces) { this.reports.Write(picture); Thread.Sleep(100); }
    }
    public void Show(byte[] data)
    {
        if (data.Length != Bytes) throw new ArgumentException("A picture for this screen has a fixed size.");
        // Now and then it falls out of this mode by itself.
        if (!announces && ++shown % 12 == 0) reports.Write(mode);
        // Windows refuses it in one go.
        for (var i = 0; i < Bytes; i += Piece) pipe.Write(data.AsMemory(i, Math.Min(Piece, Bytes - i)));
        reports.Write(picture);
    }
    // The Ryujin III does this by itself once no pictures come.
    public void Leave() { if (announces) reports.Write(own); }
    public void Dispose() { reports.Dispose(); pipe.Dispose(); }
}

public enum KrakenModel { Kraken2023, Elite2023, Elite2024, Plus }

/// <summary>NZXT's Kraken with a screen. The first firmware of the 2023 models can only save pictures in the cooler, so that one is left alone.</summary>
public sealed class KrakenScreen : IScreenLink
{
    const int Piece = 245760;
    static readonly byte[] firmware = [0x10, 1], info = [0x30, 1], begin = [0x36, 1, 0, 1], end = [0x36, 2], cancel = [0x36, 3], own = [0x38, 1, 2, 0];
    readonly OnlyThese reports;
    readonly IPipe pipe;
    readonly KrakenModel model;
    readonly int mounted;
    bool first = true;
    bool Small => model is KrakenModel.Kraken2023 or KrakenModel.Plus;
    public ScreenFormat Format => model switch { KrakenModel.Elite2024 => ScreenFormat.Q565, KrakenModel.Elite2023 => ScreenFormat.Bgr888, _ => ScreenFormat.Rgb565Swapped };
    public (int Width, int Height) Size => Small ? (240, 240) : (640, 640);
    public int MaxFps => 15;
    public double Repeat => 1;
    // What NZXT's program was told about how it is mounted only turns the cooler's own pictures.
    public int Angle(int turn) => (turn + 360 - mounted * 90) % 360;

    public KrakenScreen(IReports reports, IPipe pipe, KrakenModel model)
    {
        this.reports = new(reports, firmware, info, begin, end, cancel, own); this.pipe = pipe; this.model = model;
        var version = Ask(firmware, 1000) ?? throw new IOException("The cooler gave no answer.");
        if (model is KrakenModel.Kraken2023 or KrakenModel.Elite2023 && (version.Length <= 0x11 || version[0x11] < 2))
            throw new ScreenRefused("This Kraken needs firmware 2 or newer to show live pictures. NZXT CAM can update it.");
        if (Ask(info, 1000) is { Length: > 0x1A } i && i[0x1A] < 4) mounted = i[0x1A];
    }
    byte[]? Ask(ReadOnlySpan<byte> message, int milliseconds)
    {
        byte a = message[0], b = message[1];
        reports.Write(message);
        // Some answers only repeat the question behind FF.
        return reports.Answer(milliseconds, r => r.Length > 15 && (r[0] == a + 1 && r[1] == b || r[0] == 0xFF && r[14] == a && r[15] == b));
    }
    public void Show(byte[] picture)
    {
        Send(picture);
        // The small screens keep two pictures and swap them, so the first one has to reach both.
        if (first && Small) Send(picture);
        first = false;
    }
    void Send(byte[] picture)
    {
        var kind = (byte)(model switch { KrakenModel.Elite2024 => 8, KrakenModel.Elite2023 => 9, _ => 6 });
        try
        {
            if (Ask([.. begin, kind], 500) is null) throw new IOException("The cooler was not ready for a picture.");
            var header = new byte[20];
            byte[] start = [0x12, 0xFA, 0x01, 0xE8, 0xAB, 0xCD, 0xEF, 0x98, 0x76, 0x54, 0x32, 0x10, kind];
            start.CopyTo(header, 0);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), picture.Length);
            pipe.Write(header);
            for (var i = 0; i < picture.Length; i += Piece) pipe.Write(picture.AsMemory(i, Math.Min(Piece, picture.Length - i)));
            // Without this pause the screen shows half of the new picture and half of the old one.
            if (Small) Thread.Sleep(30);
            if (Ask(end, 2000) is null) throw new IOException("The cooler did not take the picture.");
        }
        catch (Exception e) when (e is IOException or TimeoutException) { reports.Write(cancel); throw; }
    }
    public void Leave() => reports.Write(own);
    public void Dispose() { reports.Dispose(); pipe.Dispose(); }
}

/// <summary>What a Thermalright screen says about itself, turned into what it wants.</summary>
/// <param name="Base">How far its picture is turned by default.</param>
public record ThermalrightModel(int Width, int Height, ScreenFormat Format, int Base)
{
    const ScreenFormat Jpeg = ScreenFormat.Jpeg, Low = ScreenFormat.Rgb565, High = ScreenFormat.Rgb565Swapped;
    /// <summary>The size for the models both kinds of connection share.</summary>
    static (int, int)? Known(int model) => model switch
    {
        9 or 11 or 20 => (854, 480), 10 or 16 => (960, 540), 12 => (800, 480), 13 or 17 or 18 => (960, 320), 15 => (640, 172),
        63 or 64 => (1600, 720), 65 or 66 => (1920, 462), 68 => (1280, 480), 69 => (1920, 440), _ => null
    };
    static int Turned((int, int) size, int sub) => size switch
    {
        (1600, 720) => sub == 3 ? 0 : 180,
        (1280, 480) => sub == 2 ? 90 : 0,
        (960, 320) => sub <= 4 ? 0 : 180,
        (960, 540) => sub is 5 or 7 ? 180 : 0,
        (1920, 462) or (1920, 440) => sub is 2 or 3 or 4 ? 0 : 180,
        _ => 0
    };
    static ThermalrightModel Wide((int Width, int Height) size, int sub) => new(size.Width, size.Height, Jpeg, Turned(size, sub));
    static int Renamed(int model, int sub) => model == 1 && sub == 48 ? 64 : model == 1 && sub == 49 ? 65 : model;

    /// <summary>For the ones that take short messages. Null when the model is unknown.</summary>
    public static ThermalrightModel? Reports(int model, int sub)
    {
        model = Renamed(model, sub);
        if (Known(model) is { } size) return Wide(size, sub);
        return model switch
        {
            7 or 14 or 64 => new(640, 480, Low, 90),
            5 or 50 or 51 or 52 or 53 or 58 => new(320, 240, Low, 90),
            49 => new(320, 240, High, 90),
            32 or 100 or 101 or 102 => new(320, 320, High, 0),
            36 or 37 => new(240, 240, Low, 0),
            54 => new(360, 360, sub == 4 ? Low : Jpeg, 0),
            59 => new(640, 172, Low, 90),
            60 => new(320, 176, Low, 90),
            72 or 129 => new(480, 480, Low, 0),
            114 => Wide((1600, 720), sub),
            128 => Wide((1280, 480), sub),
            192 => Wide((1920, 462), sub),
            224 => Wide((854, 480), sub),
            _ => null
        };
    }
    /// <summary>For the ones with a wide connection. Every model without a size of its own is 480 by 480.</summary>
    public static ThermalrightModel Pipe(int model, int sub)
    {
        model = Renamed(model, sub);
        if (Known(model) is { } size) return Wide(size, sub);
        return model switch { 5 => new(320, 240, Jpeg, 0), 50 => new(320, 240, High, 0), 7 or 14 => new(640, 480, Jpeg, 0), 32 => new(320, 320, High, 0), 6 => new(480, 480, Jpeg, 180), _ => new(480, 480, Jpeg, 0) };
    }
}
/// <summary>Thermalright's screens that take pictures in short messages.</summary>
public sealed class ThermalrightReports : IScreenLink
{
    const int Piece = 512;
    static readonly byte[] magic = [0xDA, 0xDB, 0xDC, 0xDD];
    readonly IReports reports;
    readonly ThermalrightModel model;
    public ScreenFormat Format => model.Format;
    public (int Width, int Height) Size => (model.Width, model.Height);
    public int MaxFps => 12;
    public double Repeat => .25;
    public int Angle(int turn) => (model.Base + turn) % 360;
    public ThermalrightReports(IReports reports)
    {
        this.reports = reports;
        var hello = new byte[Piece];
        magic.CopyTo(hello, 0);
        hello[12] = 1;
        for (var tries = 0; tries < 3; tries++)
        {
            reports.Write(hello);
            Thread.Sleep(50);
            // Other devices share this USB number, so the answer has to be the right one.
            if (reports.Read(2000) is not { Length: > 12 } r || !r.AsSpan().StartsWith(magic) || r[12] != 1 || r[5] == 0) continue;
            model = ThermalrightModel.Reports(r[5], r[4]) ?? throw new ScreenRefused($"MK RGB doesn't know this Thermalright screen yet (model {r[5]}-{r[4]}).");
            return;
        }
        throw new IOException("The cooler gave no answer.");
    }
    public void Show(byte[] picture)
    {
        var jpeg = Format == ScreenFormat.Jpeg;
        var all = new byte[(20 + picture.Length + Piece - 1) / Piece * Piece];
        magic.CopyTo(all, 0);
        (all[4], all[6], all[12]) = (2, (byte)(jpeg ? 0 : 1), 2);
        // For pictures that are not JPEG it wants these fixed numbers, whatever its size is.
        BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(8), (ushort)(jpeg ? model.Width : 240));
        BinaryPrimitives.WriteUInt16LittleEndian(all.AsSpan(10), (ushort)(jpeg ? model.Height : 320));
        BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(16), picture.Length);
        picture.CopyTo(all, 20);
        for (var i = 0; i < all.Length; i += Piece) reports.Write(all.AsSpan(i, Piece));
    }
    /// <summary>It shows its own logo again when no pictures come.</summary>
    public void Leave() { }
    public void Dispose() => reports.Dispose();
}
/// <summary>Thermalright's screens with a wide connection for pictures.</summary>
public sealed class ThermalrightPipe : IScreenLink
{
    const int Piece = 16384;
    static readonly byte[] magic = [0x12, 0x34, 0x56, 0x78];
    readonly IPipe pipe;
    readonly ThermalrightModel model;
    public ScreenFormat Format => model.Format;
    public (int Width, int Height) Size => (model.Width, model.Height);
    public int MaxFps => 15;
    public double Repeat => .25;
    public int MaxBytes => 450_000;
    public int Angle(int turn) => (model.Base + turn) % 360;
    public ThermalrightPipe(IPipe pipe)
    {
        this.pipe = pipe;
        var hello = new byte[64];
        magic.CopyTo(hello, 0);
        hello[56] = 1;
        pipe.Write(hello);
        if (pipe.Read(1024, 1000) is not { Length: > 40 } r || r[24] == 0) throw new IOException("The cooler gave no answer.");
        model = ThermalrightModel.Pipe(r[24], r[36]);
    }
    public void Show(byte[] picture)
    {
        var all = new byte[64 + picture.Length];
        magic.CopyTo(all, 0);
        void Put(int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(at), value);
        Put(4, Format == ScreenFormat.Jpeg ? 2 : 3); Put(8, model.Width); Put(12, model.Height); Put(56, 2); Put(60, picture.Length);
        picture.CopyTo(all, 64);
        for (var i = 0; i < all.Length; i += Piece) pipe.Write(all.AsMemory(i, Math.Min(Piece, all.Length - i)));
        // An empty transfer marks the end when the last one was full.
        if (all.Length % 512 == 0) pipe.Write(default);
    }
    /// <summary>It shows its own logo again a few seconds after the last picture.</summary>
    public void Leave() { }
    public void Dispose() => pipe.Dispose();
}
