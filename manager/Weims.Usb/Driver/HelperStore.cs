// SPDX-License-Identifier: GPL-2.0-or-later
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Weims.Usb.Driver;

/// <summary>
/// The elevated helper's own folder, %ProgramData%\Weims\usb: its recovery journals, the status a forwarder
/// reads, its logs. Only SYSTEM and Administrators may write there, everyone may read. What the helper reads back
/// from a journal it writes to a device's registry entry, so a folder anyone else could have written to is not
/// trusted: it is moved aside and made again.
/// </summary>
public static class HelperStore
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Weims");
    public static string Folder => Weims.Core.UsbSessions.HelperFolder;
    public static string JournalPath(string instanceId) => Weims.Core.UsbSessions.HelperJournalPath(instanceId);
    public static string StatusPath(string instanceId) => Weims.Core.UsbSessions.HelperStatusPath(instanceId);
    public static string LogPath(string instanceId) => Path.Combine(Folder, $"helper-{Weims.Core.UsbSessions.HelperKey(instanceId)}.log");

    static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);
    const FileSystemRights Writing = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.WriteAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    /// <summary>Makes sure both folders exist, are plain folders, and only SYSTEM and Administrators can write to them. Needs an administrator.</summary>
    public static void Ensure()
    {
        foreach (var folder in new[] { Root, Folder })
        {
            var info = new DirectoryInfo(folder);
            if (info.Exists && (!Trusted(info)))
            {
                string aside = folder + ".untrusted-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                Directory.Move(folder, aside);
                info = new DirectoryInfo(folder);
            }
            if (!info.Exists) info.Create(Locked());
            if (!Trusted(new DirectoryInfo(folder))) throw new UnauthorizedAccessException(folder + " could not be made writable by administrators alone.");
        }
    }

    static DirectorySecurity Locked()
    {
        var s = new DirectorySecurity();
        s.SetOwner(Administrators);
        s.SetAccessRuleProtection(true, false);
        var inherit = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        s.AddAccessRule(new(System, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        s.AddAccessRule(new(Administrators, FileSystemRights.FullControl, inherit, PropagationFlags.None, AccessControlType.Allow));
        s.AddAccessRule(new(Users, FileSystemRights.ReadAndExecute, inherit, PropagationFlags.None, AccessControlType.Allow));
        return s;
    }

    /// <summary>A plain folder, owned by SYSTEM or Administrators, which no one else may write to.</summary>
    static bool Trusted(DirectoryInfo info)
    {
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var s = info.GetAccessControl();
        if (s.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !(owner.Equals(System) || owner.Equals(Administrators))) return false;
        foreach (FileSystemAccessRule rule in s.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && (rule.FileSystemRights & Writing) != 0
                && rule.IdentityReference is SecurityIdentifier who && !(who.Equals(System) || who.Equals(Administrators)))
                return false;
        return true;
    }

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Writes a file in the folder whole or not at all.</summary>
    public static void Write(string path, object value)
    {
        string temporary = path + ".new";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, value.GetType(), Json));
        File.Move(temporary, path, true);
    }
}

/// <summary>What one session changed, written before each change so that whatever stops the helper can be undone.</summary>
public sealed class HelperJournal
{
    public string Device { get; set; } = "";
    public string[] UpperOriginal { get; set; } = [];
    public string[] LowerOriginal { get; set; } = [];
    /// <summary>The device's children this session disabled.</summary>
    public List<string> Children { get; set; } = [];
    public bool FiltersSet { get; set; }
    /// <summary>For a disk session: the disk's device instance, and its number while this session has it offline (else -1).</summary>
    public string? DiskInstance { get; set; }
    public int OfflineDisk { get; set; } = -1;
    public int HelperPid { get; set; }
    public DateTime Started { get; set; }

    public static HelperJournal? Read(string path) { try { return JsonSerializer.Deserialize<HelperJournal>(File.ReadAllText(path)); } catch (Exception e) when (e is IOException or JsonException) { return null; } }
}
