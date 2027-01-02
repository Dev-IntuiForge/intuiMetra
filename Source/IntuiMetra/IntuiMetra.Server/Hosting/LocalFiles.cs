using System.Security.AccessControl;
using System.Security.Principal;

namespace IntuiMetra.Server.Hosting;

/// <summary>
/// Files on this PC that only Windows, administrators and the account the server runs as may open.
/// Machine DPAPI alone isn't enough: any program on the PC could decrypt them.
/// </summary>
public static class LocalFiles
{
    public const string Folder = @"C:\ProgramData\IF\IntuiMetra";
    public const string LogFolder = @"C:\ProgramData\IF\Logs\IntuiMetra";

    public static void WritePrivate(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var security = new FileSecurity();
        Restrict(security, InheritanceFlags.None);
        // Written beside it, then swapped, so it's never open to others or half written.
        var fresh = path + ".new";
        File.Delete(fresh);
        using (var f = new FileInfo(fresh).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, security)) f.Write(bytes);
        File.Move(fresh, path, true);
    }

    public static DirectoryInfo PrivateFolder(string path)
    {
        var folder = new DirectoryInfo(path);
        if (folder.Exists) return folder;
        var security = new DirectorySecurity();
        Restrict(security, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit);
        folder.Create(security);
        return folder;
    }

    public static string CantOpen(string folder) => Path.GetPathRoot(folder) is [_, ':', ..] root && !Directory.Exists(root)
        ? $"IntuiMetra's server can't find drive {root[..2]}. If it's a network drive, give the folder as \\\\server\\share instead: a mapped drive belongs to whoever is signed in to Windows."
        : $"The folder {folder} doesn't exist, or {Account(folder)}, the account IntuiMetra's server runs as, can't open it.";
    public static string CantWrite(string folder) => $"{Account(folder)}, the account IntuiMetra's server runs as, can't write to {folder}.";

    // Windows gives Local System the PC's own name, which is who it is to other PCs: \\server\share must let that in.
    private static string Account(string folder)
    {
        using var who = WindowsIdentity.GetCurrent();
        return !who.IsSystem ? Environment.UserName : folder.StartsWith(@"\\") ? $"Local System ({Environment.MachineName}$ to other PCs)" : "Local System";
    }

    private static void Restrict(FileSystemSecurity security, InheritanceFlags inherit)
    {
        security.SetAccessRuleProtection(true, false);
        foreach (var who in new IdentityReference[] { new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), WindowsIdentity.GetCurrent().User! })
            security.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
    }
}
