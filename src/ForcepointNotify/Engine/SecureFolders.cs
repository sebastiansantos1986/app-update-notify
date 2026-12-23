using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ForcepointNotify.Engine;

/// <summary>
/// The job folder is trusted by code running as SYSTEM, so a standard user must not be able to prepare it
/// (users can create folders under ProgramData). Same approach as PushWin's SecureFiles: a folder that
/// exists but isn't owned by SYSTEM/Administrators, or that non-admins can write to, is renamed aside
/// (never fixed in place, never followed if it is a junction) and a fresh one is created.
/// </summary>
public static class SecureFolders
{
    /// <summary>SYSTEM + Administrators full control, Users read and run. Protected (no inherited entries).</summary>
    private const string ReadOnlyForUsers = "D:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";

    /// <summary>requests\: as above, plus Users may create and delete files (they only ask the agent for something).</summary>
    private const string UsersMayWrite = "D:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;BU)";

    /// <summary>secrets\ and downloads\: SYSTEM and Administrators only (keys, the CrowdStrike CID, installers).</summary>
    private const string AdminsOnly = "D:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)";

    private static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Admins = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    public static void Prepare(JobPaths paths)
    {
        EnsureFolder(JobPaths.Root, ReadOnlyForUsers);
        EnsureFolder(paths.JobDir, ReadOnlyForUsers);
        EnsureFolder(paths.LogsDir, ReadOnlyForUsers);
        EnsureFolder(paths.PackageDir, ReadOnlyForUsers);
        EnsureFolder(paths.RequestsDir, UsersMayWrite, usersMayWrite: true);
    }

    public static void PrepareHealth(JobPaths paths)
    {
        Prepare(paths);
        foreach (var dir in new[] { paths.SecretsDir, paths.DownloadsDir })
        {
            EnsureFolder(dir, AdminsOnly);
            if (!UsersCanRead(dir)) continue;
            string aside = $"{dir}.untrusted-{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}";
            Directory.Move(dir, aside);
            Log.Warn($"{dir} could be read by users; moved it to {aside} and made a new one.");
            EnsureFolder(dir, AdminsOnly);
            if (UsersCanRead(dir)) throw new IOException($"{dir} can be read by users; not using it.");
        }
    }

    /// <summary>True if anyone but SYSTEM and Administrators has an allow entry (an older folder made by hand, say).</summary>
    private static bool UsersCanRead(string path)
    {
        var sec = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access);
        foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (r.AccessControlType == AccessControlType.Allow && (SecurityIdentifier)r.IdentityReference is var sid && sid != System && sid != Admins)
                return true;
        return false;
    }

    private static void EnsureFolder(string path, string sddl, bool usersMayWrite = false)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var di = new DirectoryInfo(path);
            if (!di.Exists && !File.Exists(path))
            {
                var sec = new DirectorySecurity();
                sec.SetSecurityDescriptorSddlForm(sddl);
                sec.SetOwner(System);
                di.Create(sec);
            }
            string? problem = Problem(path, usersMayWrite);
            if (problem is null) return;

            string aside = $"{path}.untrusted-{DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}-{attempt}";
            if (Directory.Exists(path)) Directory.Move(path, aside);
            else File.Move(path, aside);
            Log.Warn($"{path} could not be trusted ({problem}); moved it to {aside} and made a new one.");
        }
        throw new IOException($"Could not get a safe folder at {path}.");
    }

    private static string? Problem(string path, bool usersMayWrite)
    {
        var di = new DirectoryInfo(path);
        if (!di.Exists) return "not a folder";
        if ((di.Attributes & FileAttributes.ReparsePoint) != 0) return "junction or link";
        var sec = di.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        if (sec.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || (owner != System && owner != Admins))
            return "not owned by SYSTEM or Administrators";
        if (!sec.AreAccessRulesProtected) return "inherits permissions";
        if (usersMayWrite) return null;
        const FileSystemRights write = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete
            | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership
            | FileSystemRights.WriteAttributes | FileSystemRights.WriteExtendedAttributes;
        const int genericWriteOrAll = 0x40000000 | 0x10000000;
        foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (r.AccessControlType != AccessControlType.Allow) continue;
            if ((r.FileSystemRights & write) == 0 && ((int)r.FileSystemRights & genericWriteOrAll) == 0) continue;
            var sid = (SecurityIdentifier)r.IdentityReference;
            if (sid != System && sid != Admins) return $"{sid.Value} can write to it";
        }
        return null;
    }
}
