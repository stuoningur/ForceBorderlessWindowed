using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;

namespace ForceBorderlessWindowed.Views;

/// <summary>
/// The room a window has on the monitor of the window it opens from (device-independent units, without the taskbar).
/// Not SystemParameters.WorkArea: that is always the primary monitor, whatever the owner's monitor and scaling are.
/// </summary>
internal static class OwnerWorkArea
{
    /// <summary>How much of the room a window may take by default; the rest stays free around it.</summary>
    private const double Share = 0.95;

    /// <summary>The size a window wants, cut down so it fits in <paramref name="available"/>.</summary>
    internal static double Fit(double wanted, double available) => Math.Min(wanted, available * Share);

    /// <summary>The work area of the monitor <paramref name="owner"/> is on, in its units; null if that can't be told.</summary>
    internal static Size? Of(Window owner)
    {
        var handle = new WindowInteropHelper(owner).Handle;
        if (handle == 0)
        {
            return null;
        }

        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        var monitor = PInvoke.MonitorFromWindow(new HWND(handle), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        if (!PInvoke.GetMonitorInfo(monitor, ref info))
        {
            return null;
        }

        var dpi = VisualTreeHelper.GetDpi(owner);
        return new Size(
            (info.rcWork.right - info.rcWork.left) / dpi.DpiScaleX,
            (info.rcWork.bottom - info.rcWork.top) / dpi.DpiScaleY);
    }
}
