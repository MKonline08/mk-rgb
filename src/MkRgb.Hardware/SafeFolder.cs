using System.Security.AccessControl;
using System.Security.Principal;

namespace MkRgb.Hardware;

/// <summary>
/// The hardware service and OpenRGB run with full rights, and OpenRGB loads add-ons from its settings folder. Everybody may
/// create folders in ProgramData, so one that was there before MK RGB could hold anything.
/// </summary>
public static class SafeFolder
{
    const string System = "S-1-5-18", Administrators = "S-1-5-32-544", Installer = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
    /// <summary>
    /// Makes sure only Windows and administrators can change the folder. One that somebody else had a hand in is moved aside
    /// instead of deleted. Returns its new place, or null when all was well.
    /// </summary>
    public static string? Secure(string path)
    {
        string? aside = null;
        if (new DirectoryInfo(path) is { Exists: true } old && !Trusted(old))
            Directory.Move(path, aside = $"{path} (not used {Guid.NewGuid().ToString("N")[..8]})");
        var rules = new DirectorySecurity();
        rules.SetOwner(new SecurityIdentifier(Administrators));
        rules.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { System, Administrators })
            rules.AddAccessRule(new(new SecurityIdentifier(sid), FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var folder = new DirectoryInfo(path);
        // It gets its rules in the same moment, so there is no gap in which something could be put inside.
        if (!folder.Exists) folder.Create(rules);
        folder.Refresh();
        if (!Trusted(folder)) throw new UnauthorizedAccessException("Another program is using the data folder of MK RGB.");
        folder.SetAccessControl(rules);
        return aside;
    }
    /// <summary>True when Windows or an administrator made it and everything in it, and nothing leads somewhere else.</summary>
    static bool Trusted(DirectoryInfo folder) => Ours(folder) && folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).All(x => x is DirectoryInfo d ? Trusted(d) : Ours(x));
    static bool Ours(FileSystemInfo x)
    {
        if (x.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        FileSystemSecurity rules = x is DirectoryInfo d ? d.GetAccessControl(AccessControlSections.Owner) : ((FileInfo)x).GetAccessControl(AccessControlSections.Owner);
        return rules.GetOwner(typeof(SecurityIdentifier))?.Value is System or Administrators or Installer;
    }
}
