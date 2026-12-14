using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FolderTreeView.Services;

/// <summary>
/// Multi-monitor support. WPF itself rescales all content when the per-monitor DPI changes
/// (enabled through app.manifest). This helper additionally makes sure the window still fits
/// on the monitor it is on, e.g. after moving it from a 4K / high-DPI screen to a smaller,
/// lower-resolution screen.
/// </summary>
public static class MonitorHelper
{
    public static void FitWindowToCurrentMonitor(Window window)
    {
        if (window.WindowState != WindowState.Normal) return;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;

        // Monitor work area is in physical pixels; convert to WPF device-independent units.
        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        double left = info.rcWork.Left / dpi.DpiScaleX;
        double top = info.rcWork.Top / dpi.DpiScaleY;
        double width = (info.rcWork.Right - info.rcWork.Left) / dpi.DpiScaleX;
        double height = (info.rcWork.Bottom - info.rcWork.Top) / dpi.DpiScaleY;

        if (window.Width > width) window.Width = Math.Max(window.MinWidth, width);
        if (window.Height > height) window.Height = Math.Max(window.MinHeight, height);

        // Keep the window inside the work area (only push it back if it would hang off the screen).
        if (window.Left + window.Width > left + width) window.Left = left + width - window.Width;
        if (window.Top + window.Height > top + height) window.Top = top + height - window.Height;
        if (window.Left < left) window.Left = left;
        if (window.Top < top) window.Top = top;
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
}
