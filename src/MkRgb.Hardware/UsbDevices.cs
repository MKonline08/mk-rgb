using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace MkRgb.Hardware;

/// <summary>Which USB devices are plugged in. Windows keeps this list, so no device is opened or asked.</summary>
public static partial class UsbDevices
{
    const uint OnlyKind = 1, OnlyPresent = 0x100;
    const int OwnNameProperty = 0x0F;
    /// <returns>Vendor and product numbers such as "1E71:3012", sorted and without doubles.</returns>
    public static string[] Present() => Read(List());
    public static string[] Read(string list) => [.. Number().Matches(list).Select(m => $"{m.Groups[1].Value}:{m.Groups[2].Value}".ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal)];
    /// <summary>The full names Windows uses, one for each part of each device.</summary>
    public static string[] Ids() => List().Split('\0', StringSplitOptions.RemoveEmptyEntries);

    static string List() => Text((out int n) => CM_Get_Device_ID_List_SizeW(out n, "USB", OnlyKind | OnlyPresent), (to, n) => CM_Get_Device_ID_ListW("USB", to, n, OnlyKind | OnlyPresent));
    /// <summary>The addresses a device published for programs, for one kind of use.</summary>
    internal static string[] Addresses(string id, Guid kind) =>
        Text((out int n) => CM_Get_Device_Interface_List_SizeW(out n, ref kind, id, 0), (to, n) => CM_Get_Device_Interface_ListW(ref kind, id, to, n, 0)).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    /// <summary>The name of the device inside Windows, such as "\Device\00000123".</summary>
    public static string? OwnName(string id)
    {
        var text = new char[256];
        var bytes = text.Length * 2;
        if (CM_Locate_DevNodeW(out var node, id, 0) != 0 || CM_Get_DevNode_Registry_PropertyW(node, OwnNameProperty, out _, text, ref bytes, 0) != 0) return null;
        return new string(text).TrimEnd('\0') is { Length: > 0 } name ? name : null;
    }

    delegate int Size(out int length);
    static string Text(Size size, Func<char[], int, int> read)
    {
        // The list can grow between asking for its size and reading it.
        for (var tries = 0; tries < 3; tries++)
        {
            if (size(out var n) != 0 || n == 0) return "";
            var text = new char[n];
            if (read(text, n) == 0) return new(text);
        }
        return "";
    }
    [GeneratedRegex(@"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)] private static partial Regex Number();
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, char[] to, int length, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_List_SizeW(out int length, ref Guid kind, string id, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_Interface_ListW(ref Guid kind, string id, char[] to, int length, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32", CharSet = CharSet.Unicode)] static extern int CM_Get_DevNode_Registry_PropertyW(uint node, int property, out int type, char[] to, ref int bytes, uint flags);
}
