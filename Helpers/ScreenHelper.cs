using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SelectionAssistant.Helpers;

/// <summary>
/// 多显示器与混合 DPI 下的窗口定位。
///
/// 全部计算在物理像素里做：先用 GetWindowRect 拿到窗口真实像素尺寸，
/// 按目标显示器的缩放折算成 DIP，再用 SetWindowPos 落位。
/// 这样副屏负坐标、125%/150% 混合缩放都不会把窗口甩回主屏。
/// </summary>
public static class ScreenHelper
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOSIZE = 0x0001;

    private const int MDT_EFFECTIVE_DPI = 0;

    public enum Align
    {
        CenterOnAnchor,
        LeftEdge,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;

        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    /// <summary>某点所在显示器的工作区（物理像素，已排除任务栏）。</summary>
    public static Rect GetWorkArea(Point physicalPoint)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        var monitor = MonitorFromPoint(ToPoint(physicalPoint), MONITOR_DEFAULTTONEAREST);

        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            var work = SystemParameters.WorkArea;
            return new Rect(work.Left, work.Top, work.Width, work.Height);
        }

        return new Rect(
            info.rcWork.Left,
            info.rcWork.Top,
            info.rcWork.Width,
            info.rcWork.Height);
    }

    /// <summary>某点所在显示器的缩放系数（1.0 = 96 DPI）。</summary>
    public static double GetScale(Point physicalPoint)
    {
        var monitor = MonitorFromPoint(ToPoint(physicalPoint), MONITOR_DEFAULTTONEAREST);
        if (monitor != IntPtr.Zero)
        {
            try
            {
                if (GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
                {
                    return dpiX / 96.0;
                }
            }
            catch (DllNotFoundException)
            {
                // 少数精简系统没有 shcore，退回窗口 DPI。
            }
            catch (EntryPointNotFoundException)
            {
            }
        }

        return 1.0;
    }

    public static IntPtr GetHandle(Window window) =>
        new WindowInteropHelper(window).Handle;

    /// <summary>窗口当前在屏幕上的矩形（物理像素）。</summary>
    public static Rect GetRect(Window window)
    {
        var handle = GetHandle(window);
        if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
        {
            return Rect.Empty;
        }

        return new Rect(rect.Left, rect.Top, rect.Width, rect.Height);
    }

    public static bool Contains(Window window, Point physicalPoint)
    {
        var rect = GetRect(window);
        return !rect.IsEmpty && rect.Contains(physicalPoint);
    }

    /// <summary>
    /// 把窗口放到锚点附近：默认锚点下方 gapPx 处居中，下方放不下时翻到上方，
    /// 最后钳制在锚点所在显示器的工作区内。
    /// </summary>
    public static void PlaceNear(Window window, Point anchor, double gapPx, Align align = Align.CenterOnAnchor)
    {
        if (!window.IsVisible) return;

        var handle = GetHandle(window);
        if (handle == IntPtr.Zero) return;

        var work = GetWorkArea(anchor);
        var targetScale = GetScale(anchor);
        var currentScale = GetWindowScale(window);

        var rect = GetRect(window);
        var dipWidth = rect.Width / currentScale;
        var dipHeight = rect.Height / currentScale;

        var widthPx = dipWidth * targetScale;
        var heightPx = dipHeight * targetScale;

        var leftPx = align == Align.CenterOnAnchor ? anchor.X - widthPx / 2 : anchor.X;
        var topPx = anchor.Y + gapPx;

        // 下方放不下就翻到锚点上方；上方也放不下就贴住工作区底部。
        if (topPx + heightPx > work.Bottom)
        {
            var above = anchor.Y - heightPx - gapPx;
            topPx = above >= work.Top ? above : work.Bottom - heightPx;
        }

        leftPx = Math.Clamp(leftPx, work.Left + 8, Math.Max(work.Left + 8, work.Right - widthPx - 8));
        topPx = Math.Clamp(topPx, work.Top + 8, Math.Max(work.Top + 8, work.Bottom - heightPx - 8));

        SetWindowPos(
            handle,
            IntPtr.Zero,
            (int)Math.Round(leftPx),
            (int)Math.Round(topPx),
            0,
            0,
            SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSIZE);
    }

    /// <summary>窗口当前所在显示器的缩放，取不到时退回 1.0。</summary>
    public static double GetWindowScale(Window window)
    {
        var handle = GetHandle(window);
        var dpi = handle != IntPtr.Zero ? GetDpiForWindow(handle) : 0;
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    /// <summary>把窗口按物理像素矩形直接落位（用于全屏截图覆盖层）。</summary>
    public static void SetBoundsPhysical(Window window, Rect physical)
    {
        var handle = GetHandle(window);
        if (handle == IntPtr.Zero) return;

        SetWindowPos(
            handle,
            IntPtr.Zero,
            (int)Math.Round(physical.Left),
            (int)Math.Round(physical.Top),
            (int)Math.Round(physical.Width),
            (int)Math.Round(physical.Height),
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>窗口物理尺寸与 DIP 尺寸的比例，取不到时退回 1.0。</summary>
    public static double GetPixelRatio(Window window, Rect physicalBounds)
    {
        if (window.ActualWidth <= 0 || physicalBounds.Width <= 0) return 1.0;
        return physicalBounds.Width / window.ActualWidth;
    }

    /// <summary>当前前台窗口所属进程，取不到时返回 0。</summary>
    public static uint GetForegroundProcessId()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero) return 0;

        GetWindowThreadProcessId(handle, out var pid);
        return pid;
    }

    /// <summary>屏幕物理坐标是否落在某个窗口上。</summary>
    public static bool IsOver(Window? window, Point physicalPoint)
    {
        if (window is null || !window.IsVisible) return false;
        return Contains(window, physicalPoint);
    }

    private static POINT ToPoint(Point p) => new() { X = (int)Math.Round(p.X), Y = (int)Math.Round(p.Y) };
}
