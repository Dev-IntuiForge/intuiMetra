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

    private static void Restrict(FileSystemSecurity security, InheritanceFlags inherit)
    {
        security.SetAccessRuleProtection(true, false);
        foreach (var who in new IdentityReference[] { new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), WindowsIdentity.GetCurrent().User! })
            security.AddAccessRule(new FileSystemAccessRule(who, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
    }
}
