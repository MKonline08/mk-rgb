using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using HidSharp;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace MkRgb.Hardware;

/// <summary>Messages over HID, the way keyboards and most cooler screens talk.</summary>
sealed class HidReports : IReports
{
    readonly HidStream stream;
    readonly int output, feature, input;
    /// <summary>The device doesn't number its messages. Windows still wants a zero in front.</summary>
    readonly bool plain;

    HidReports(HidStream stream, int output, int feature, int input, bool plain)
    {
        this.stream = stream; this.output = output; this.feature = feature; this.input = input; this.plain = plain;
        stream.WriteTimeout = 1500;
    }
    /// <param name="number">USB number such as "1B1C:0C39".</param>
    /// <param name="length">How long a message is, which tells the right part of the device from the others.</param>
    public static HidReports? Open(string number, int length)
    {
        var (vendor, product) = Split(number);
        foreach (var d in DeviceList.Local.GetHidDevices(vendor, product))
            try
            {
                var output = d.GetMaxOutputReportLength();
                if (output != length && output != length + 1) continue;
                if (d.TryOpen(out HidStream stream)) return new(stream, output, d.GetMaxFeatureReportLength(), d.GetMaxInputReportLength(), output == length + 1);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException) { }
        return null;
    }
    internal static (int Vendor, int Product) Split(string number) => (int.Parse(number.AsSpan(0, 4), NumberStyles.HexNumber), int.Parse(number.AsSpan(5, 4), NumberStyles.HexNumber));

    byte[] Fill(ReadOnlySpan<byte> report, int length)
    {
        var all = new byte[Math.Max(length, report.Length + (plain ? 1 : 0))];
        report.CopyTo(all.AsSpan(plain ? 1 : 0));
        return all;
    }
    public void Write(ReadOnlySpan<byte> report) => stream.Write(Fill(report, output));
    public void Feature(ReadOnlySpan<byte> report) => stream.SetFeature(Fill(report, feature));
    public byte[]? Read(int milliseconds)
    {
        var all = new byte[input];
        stream.ReadTimeout = Math.Max(1, milliseconds);
        try { var n = stream.Read(all, 0, all.Length); return n <= 0 ? null : all[(plain ? 1 : 0)..n]; }
        catch (TimeoutException) { return null; }
    }
    public void Dispose() => stream.Dispose();
}

/// <summary>The wide connection for pictures, through the WinUSB driver that is part of Windows.</summary>
sealed class WinUsbPipe : IPipe
{
    readonly SafeFileHandle file;
    readonly nint usb, waiting = Marshal.AllocHGlobal(Marshal.SizeOf<NativeOverlapped>());
    readonly ManualResetEvent done = new(false);
    readonly byte to, from;
    const int Patience = 3000, StillGoing = 997;

    WinUsbPipe(SafeFileHandle file, nint usb, byte to, byte from) { this.file = file; this.usb = usb; this.to = to; this.from = from; }

    /// <param name="to">The number of the connection that takes pictures.</param>
    /// <param name="from">The one that answers, or 0 when it isn't needed.</param>
    public static WinUsbPipe? Open(string number, byte to, byte from)
    {
        foreach (var path in Paths(number))
        {
            var file = CreateFileW(path, 0xC0000000, 3, 0, 3, 0x40000000, 0);
            if (file.IsInvalid) { file.Dispose(); continue; }
            if (!WinUsb_Initialize(file, out var usb)) { file.Dispose(); continue; }
            if (Has(usb, to) && (from == 0 || Has(usb, from))) return new(file, usb, to, from);
            WinUsb_Free(usb); file.Dispose();
        }
        return null;
    }
    static bool Has(nint usb, byte pipe)
    {
        const int Bulk = 2;
        for (byte i = 0; i < 16 && WinUsb_QueryPipe(usb, 0, i, out var p); i++) if (p.Id == pipe) return p.Type == Bulk;
        return false;
    }
    /// <summary>Where Windows keeps this device: its published address first. The Ryujin III has none, so the name of the device itself comes after it.</summary>
    internal static IEnumerable<string> Paths(string number)
    {
        var (vendor, product) = HidReports.Split(number);
        var name = $@"USB\VID_{vendor:X4}&PID_{product:X4}";
        // In a device with several parts, the pictures go to the first one.
        foreach (var id in UsbDevices.Ids().Where(id => id.StartsWith(name + "&MI_00\\", StringComparison.OrdinalIgnoreCase) || id.StartsWith(name + "\\", StringComparison.OrdinalIgnoreCase)).OrderByDescending(id => id.Contains("&MI_", StringComparison.OrdinalIgnoreCase)))
        {
            using (var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{id}\Device Parameters"))
                foreach (var text in (key?.GetValue("DeviceInterfaceGUIDs") as string[] ?? []).Append(key?.GetValue("DeviceInterfaceGUID") as string))
                    if (Guid.TryParse(text, out var kind))
                        foreach (var path in UsbDevices.Addresses(id, kind)) yield return path;
            if (UsbDevices.OwnName(id) is { } own) yield return @"\\?\GLOBALROOT" + own;
        }
    }
    public void Write(ReadOnlyMemory<byte> data)
    {
        if (Move(false, to, MemoryMarshal.AsMemory(data), Patience) != data.Length) throw new IOException("The cooler took only a part of the picture.");
    }
    public byte[]? Read(int length, int milliseconds)
    {
        var all = new byte[length];
        try { return all[..Move(true, from, all, milliseconds)]; }
        catch (TimeoutException) { return null; }
    }
    int Move(bool read, byte pipe, Memory<byte> data, int milliseconds)
    {
        using var pin = data.Pin();
        nint at; unsafe { at = (nint)pin.Pointer; }
        done.Reset();
        Marshal.StructureToPtr(new NativeOverlapped { EventHandle = done.SafeWaitHandle.DangerousGetHandle() }, waiting, false);
        var ok = read ? WinUsb_ReadPipe(usb, pipe, at, data.Length, 0, waiting) : WinUsb_WritePipe(usb, pipe, at, data.Length, 0, waiting);
        if (!ok && Marshal.GetLastPInvokeError() is not StillGoing and var error) throw new IOException(new Win32Exception(error).Message);
        var late = !done.WaitOne(milliseconds);
        if (late) WinUsb_AbortPipe(usb, pipe);
        // Also after giving up: Windows may still use this memory until it says it is finished.
        ok = WinUsb_GetOverlappedResult(usb, waiting, out var moved, true);
        if (late) throw new TimeoutException("The cooler did not react in time.");
        return ok ? moved : throw new IOException(new Win32Exception(Marshal.GetLastPInvokeError()).Message);
    }
    public void Dispose() { WinUsb_Free(usb); file.Dispose(); done.Dispose(); Marshal.FreeHGlobal(waiting); }

    [StructLayout(LayoutKind.Sequential)] struct Pipe { public int Type; public byte Id; public ushort Packet; public byte Interval; }
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFileW(string path, uint access, int share, nint security, int how, uint flags, nint like);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_Initialize(SafeFileHandle file, out nint usb);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_Free(nint usb);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_QueryPipe(nint usb, byte setting, byte index, out Pipe pipe);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_WritePipe(nint usb, byte pipe, nint data, int length, nint moved, nint overlapped);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_ReadPipe(nint usb, byte pipe, nint data, int length, nint moved, nint overlapped);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_AbortPipe(nint usb, byte pipe);
    [DllImport("winusb", SetLastError = true)] static extern bool WinUsb_GetOverlappedResult(nint usb, nint overlapped, out int moved, bool wait);
}
