// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Weims.Manager;

/// The app's shortcuts show the icon of the appearance chosen in Manager: the exe's own icon (weims.ico, Snow's), or
/// one of the other .ico files beside the exe. Only the icon of a shortcut that starts this very exe is changed; anything else,
/// and any shortcut that cannot be read or written, is left as it is.
public static class ShortcutIcons
{
    /// <summary>The exe's own icon: a shortcut showing it points at the exe itself.</summary>
    public const string ExeIconFile = "weims.ico";
    /// <summary>Shadow's icon.</summary>
    public const string DarkIconFile = "weims-dark.ico";
    /// <summary>The Light appearance's icon, in VS Code's light colours.</summary>
    public const string VsCodeLightIconFile = "weims-vscode-light.ico";
    /// <summary>The Dark appearance's icon, in VS Code's dark colours.</summary>
    public const string VsCodeDarkIconFile = "weims-vscode-dark.ico";

    /// The installer's Start menu and desktop shortcuts, and the user's taskbar pins.
    public static IEnumerable<string> Known()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Weims Manager", "Weims Manager.lnk");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Weims Manager Preview", "Weims Manager Preview.lnk");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Weims Manager.lnk");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Weims Manager Preview.lnk");
        var pins = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");
        string[] pinned = [];
        try { if (Directory.Exists(pins)) pinned = Directory.GetFiles(pins, "*.lnk"); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        foreach (var pin in pinned) yield return pin;
    }

    /// Sets each shortcut's icon to <paramref name="iconFile"/> beside the exe, or to the exe's own where it is
    /// ExeIconFile or null; returns how many shortcuts changed. Where the file is missing, nothing changes.
    public static int Sync(string exe, string? iconFile, IEnumerable<string> shortcuts)
    {
        var icon = iconFile is null or ExeIconFile ? exe : Path.Combine(Path.GetDirectoryName(exe)!, iconFile);
        if (!File.Exists(icon)) return 0;
        int changed = 0;
        foreach (var path in shortcuts)
        {
            if (!File.Exists(path)) continue;
            try
            {
                var link = (IShellLinkW)new ShellLink();
                var file = (IPersistFile)link;
                file.Load(path, 0);
                var target = new StringBuilder(1024);
                link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
                if (target.Length == 0 || !string.Equals(Path.GetFullPath(target.ToString()), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase)) continue;
                var current = new StringBuilder(1024);
                link.GetIconLocation(current, current.Capacity, out int index);
                if (index == 0 && string.Equals(current.ToString(), icon, StringComparison.OrdinalIgnoreCase)) continue;
                link.SetIconLocation(icon, 0);
                file.Save(path, true);
                SHChangeNotify(0x2000 /* SHCNE_UPDATEITEM */, 0x0005 /* SHCNF_PATHW */, path, IntPtr.Zero);
                changed++;
            }
            // A shortcut's icon is cosmetic: one that cannot be changed keeps the icon it has.
            catch (COMException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return changed;
    }

    /// The shortcut's icon file and index, for tests.
    public static (string Path, int Index) IconOf(string shortcut)
    {
        var link = (IShellLinkW)new ShellLink();
        ((IPersistFile)link).Load(shortcut, 0);
        var current = new StringBuilder(1024);
        link.GetIconLocation(current, current.Capacity, out int index);
        return (current.ToString(), index);
    }

    /// Writes a shortcut to target with target's own icon, as the installer does; for tests.
    public static void Create(string shortcut, string target)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(target);
        link.SetIconLocation(target, 0);
        ((IPersistFile)link).Save(shortcut, true);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr findData, uint flags);
        void GetIDList(out IntPtr idList);
        void SetIDList(IntPtr idList);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short hotkey);
        void SetHotkey(short hotkey);
        void GetShowCmd(out int showCmd);
        void SetShowCmd(int showCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath, int size, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
}
