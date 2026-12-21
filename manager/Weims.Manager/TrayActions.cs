// SPDX-License-Identifier: GPL-2.0-or-later
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Weims.Manager;

public partial class MainWindow
{
    const int TrayCallback = 0x8000 + 41, WM_GETICON = 0x007F, WM_SETICON = 0x0080;
    const int WM_CONTEXTMENU = 0x007B, NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401;
    const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    const uint NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_SHOWTIP = 0x80;
    static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags;
        public int Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string? Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint window, int command);

    NotifyIconData tray;
    internal ContextMenu? TrayMenu { get; private set; }
    internal void EnableTray()
    {
        var handle = new WindowInteropHelper(this).Handle;
        tray = new()
        {
            Size = Marshal.SizeOf<NotifyIconData>(), Window = handle, Id = 1,
            Flags = NIF_ICON | NIF_TIP | NIF_MESSAGE | NIF_SHOWTIP,
            Callback = TrayCallback, Tip = "Weims Manager", Version = 4
        };
        HwndSource.FromHwnd(handle).AddHook(TrayMessage);
        Closing += HideToTray;
        Closed += (_, _) =>
        {
            if (TrayMenu != null) TrayMenu.IsOpen = false;
            Shell_NotifyIcon(NIM_DELETE, ref tray);
            tray.Window = 0;
        };
        RefreshTray();
    }

    // Borrow WPF's small HICON, including theme changes. Explorer discards its copy on restart.
    internal bool RefreshTray()
    {
        if (tray.Window == 0) return false;
        tray.Icon = SendMessage(tray.Window, WM_GETICON, 0, 0);
        if (tray.Icon != 0)
        {
            if (Shell_NotifyIcon(NIM_MODIFY, ref tray)) return true;
            if (Shell_NotifyIcon(NIM_ADD, ref tray))
            {
                if (Shell_NotifyIcon(NIM_SETVERSION, ref tray)) return true;
                Shell_NotifyIcon(NIM_DELETE, ref tray);
            }
        }
        // A hidden Manager must always have a way back, even if Explorer is unavailable.
        if (!IsVisible) Show();
        return false;
    }

    nint TrayMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == TaskbarCreated || (message == WM_SETICON && wParam == 0))
            Dispatcher.InvokeAsync(() => RefreshTray());
        if (message != TrayCallback || (lParam.ToInt64() >> 16 & 0xffff) != tray.Id) return 0;
        handled = true;
        switch (lParam.ToInt64() & 0xffff)
        {
            case NIN_SELECT:
            case NIN_KEYSELECT:
                RestoreManager();
                break;
            case WM_CONTEXTMENU:
                SetForegroundWindow(hwnd);
                // A closed popup misses resource changes. Resolve its text and brushes at each opening.
                if (TrayMenu?.IsOpen == true) break;
                TrayMenu = (ContextMenu)Resources["TrayMenu"];
                TrayMenu.IsOpen = true;
                break;
        }
        return 0;
    }

    void HideToTray(object? sender, CancelEventArgs e)
    {
        if (!IsVisible || !RefreshTray()) return;
        e.Cancel = true;
        Hide();
    }

    void RestoreManager()
    {
        if (TrayMenu != null) TrayMenu.IsOpen = false;
        Show();
        if (WindowState == WindowState.Minimized) ShowWindow(tray.Window, 9 /* SW_RESTORE */);
        Activate();
        foreach (Window dialog in OwnedWindows)
            if (dialog.IsVisible) dialog.Activate();
    }

    void OpenFromTray(object sender, RoutedEventArgs e) => RestoreManager();
    void ExitFromTray(object sender, RoutedEventArgs e) => ExitManager();
    void ExitManager()
    {
        Closing -= HideToTray;
        Application.Current.Shutdown();
    }
}
