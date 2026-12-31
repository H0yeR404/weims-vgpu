// SPDX-License-Identifier: GPL-2.0-or-later
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Weims.Manager;

// Place the still-hidden HWND. WPF's CenterScreen follows the pointer, which
// would briefly take the foreground on the wrong display on a two-screen host.
public static class WindowPlacement
{
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Monitor
    {
        public int Size;
        public Rect Bounds, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }

    delegate bool Visit(IntPtr screen, IntPtr dc, IntPtr bounds, IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, Visit visit, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr screen, ref Monitor info);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr handle, uint fallback);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr screen, int kind, out uint x, out uint y);

    public static bool Place(Window window, string number)
    {
        IntPtr screen = IntPtr.Zero;
        Rect work = default;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (candidate, _, _, _) =>
        {
            var info = new Monitor { Size = Marshal.SizeOf<Monitor>() };
            if (!GetMonitorInfo(candidate, ref info) || !info.Device.Equals(@"\\.\DISPLAY" + number, StringComparison.OrdinalIgnoreCase))
                return true;
            screen = candidate;
            work = info.Work;
            return false;
        }, IntPtr.Zero);
        if (screen == IntPtr.Zero || GetDpiForMonitor(screen, 0, out var dx, out var dy) != 0) return false;
        int width = work.Right - work.Left, height = work.Bottom - work.Top;
        if (width < window.MinWidth * dx / 96 || height < window.MinHeight * dy / 96) return false;
        window.ShowActivated = false;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Width = Math.Min(window.Width, width * 96.0 / dx);
        window.Height = Math.Min(window.Height, height * 96.0 / dy);
        int w = (int)Math.Round(window.Width * dx / 96), h = (int)Math.Round(window.Height * dy / 96);
        int x = work.Left + (width - w) / 2, y = work.Top + (height - h) / 2;
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        // Move before sizing. On a DPI transition WPF scales the current
        // rectangle, which would otherwise already include the target DPI.
        const uint NoActivateOrReorder = 0x0010 | 0x0004, NoSize = 0x0001;
        return SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, NoActivateOrReorder | NoSize)
            && MonitorFromWindow(hwnd, 0) == screen
            && SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, NoActivateOrReorder);
    }
}
