using System.Runtime.InteropServices;

using ForceBorderlessWindowed.Models;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ForceBorderlessWindowed.Services;

internal sealed class WindowManipulator : IWindowManipulator
{
    // Everything that draws a title bar or border. WS_CAPTION = WS_BORDER | WS_DLGFRAME.
    // The maximize box and the system menu only make sense with a title bar, so they go too (no Aero Snap
    // maximizing, no Alt+Space menu in a game). The minimize box stays: without a title bar it draws nothing, and
    // it is what lets a click on the taskbar button minimize the window.
    private const WINDOW_STYLE FrameStyles =
        WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_THICKFRAME | WINDOW_STYLE.WS_SYSMENU
        | WINDOW_STYLE.WS_MAXIMIZEBOX;

    // Only the extended styles that draw edges. Unlike Borderless Gaming we keep WS_EX_LAYERED
    // (removing it can make a window invisible) and WS_EX_APPWINDOW (removes the taskbar button).
    private const WINDOW_EX_STYLE EdgeExStyles =
        WINDOW_EX_STYLE.WS_EX_DLGMODALFRAME | WINDOW_EX_STYLE.WS_EX_WINDOWEDGE
        | WINDOW_EX_STYLE.WS_EX_CLIENTEDGE | WINDOW_EX_STYLE.WS_EX_STATICEDGE;

    // State bits that describe the current situation instead of the look. Restoring them
    // from a snapshot would contradict the actual state (e.g. WS_MAXIMIZE on a normal window).
    private const WINDOW_STYLE StateStyles =
        WINDOW_STYLE.WS_MAXIMIZE | WINDOW_STYLE.WS_MINIMIZE | WINDOW_STYLE.WS_VISIBLE;

    // FRAMECHANGED (added only when styles changed): Windows recalculates the frame. Without it the old border stays
    // until the next redraw. A move or resize alone doesn't need it.
    // NOACTIVATE / NOZORDER / NOOWNERZORDER: don't steal focus or reorder windows.
    // ASYNCWINDOWPOS: hand the move to the game's thread instead of waiting for it, so a game that is
    // busy loading doesn't block the watcher (and with it alt-tab handling for the mouse lock).
    private const SET_WINDOW_POS_FLAGS PositionFlags =
        SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
        | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER
        | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS;

    private const int ErrorAccessDenied = 5;
    private const int ErrorInvalidWindowHandle = 1400;
    private const uint WmNull = 0x0000;
    private const uint ProbeTimeoutMs = 250;

    public bool Exists(nint windowHandle) => PInvoke.IsWindow(new HWND(windowHandle));

    public bool HasFrame(nint windowHandle)
    {
        var style = (WINDOW_STYLE)(uint)PInvoke.GetWindowLong(new HWND(windowHandle), WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        return (style & (WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_THICKFRAME)) != 0;
    }

    public WindowSnapshot? Capture(nint windowHandle)
    {
        var hwnd = new HWND(windowHandle);
        var placement = new WINDOWPLACEMENT { length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!PInvoke.IsWindow(hwnd) || !PInvoke.GetWindowPlacement(hwnd, ref placement))
        {
            return null;
        }

        // GetWindowPlacement instead of GetWindowRect: it also knows the normal size of a maximized window
        var normal = placement.rcNormalPosition;
        var style = (uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        var exStyle = (uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        // Closed while we read it: the zero styles of a dead window must never become a snapshot
        if (!PInvoke.IsWindow(hwnd))
        {
            return null;
        }

        return new WindowSnapshot
        {
            Style = style,
            ExStyle = exStyle,
            NormalRect = (normal.left, normal.top, normal.right, normal.bottom),
            // A minimized window is never "zoomed", even one that comes back maximized: the placement knows that
            WasMaximized = PInvoke.IsZoomed(hwnd)
                || (PInvoke.IsIconic(hwnd) && (placement.flags & WINDOWPLACEMENT_FLAGS.WPF_RESTORETOMAXIMIZED) != 0),
            Menu = (nint)PInvoke.GetMenu(hwnd),
        };
    }

    public (int Width, int Height)? GetClientSize(nint windowHandle) =>
        PInvoke.GetClientRect(new HWND(windowHandle), out var rect) ? (rect.right - rect.left, rect.bottom - rect.top) : null;

    public (int Width, int Height)? GetWindowSize(nint windowHandle) =>
        PInvoke.GetWindowRect(new HWND(windowHandle), out var rect) ? (rect.right - rect.left, rect.bottom - rect.top) : null;

    // State bits plus "disabled" (a game disables its window while it shows a dialog): none of them is a change of mode
    private const uint LookIgnoredStyles = (uint)(StateStyles | WINDOW_STYLE.WS_DISABLED);

    public WindowLook? CaptureLook(nint windowHandle, WindowRect placement, MonitorBounds monitor)
    {
        var hwnd = new HWND(windowHandle);
        if (!PInvoke.IsWindow(hwnd))
        {
            return null;
        }

        // What we asked for, not GetWindowRect: the move is asynchronous and may not have happened yet.
        // Same range check as MakeBorderless: a rectangle out of range never got applied, so there's no look of ours
        if (ScreenBounds(placement, monitor) is not { } bounds)
        {
            return null;
        }

        var style = (uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE) & ~LookIgnoredStyles;

        // Closed while we read it: the style of a dead window is no look of ours
        return PInvoke.IsWindow(hwnd) ? new WindowLook { Style = style, Bounds = bounds } : null;
    }

    /// <summary>
    /// The placement in screen coordinates, or null if any edge is outside the int range Win32 takes. Computed as
    /// long: settings are checked on load, but an int sum must never wrap around to a wrong position.
    /// </summary>
    internal static (int Left, int Top, int Right, int Bottom)? ScreenBounds(WindowRect placement, MonitorBounds monitor)
    {
        var left = (long)monitor.Left + placement.OffsetX;
        var top = (long)monitor.Top + placement.OffsetY;
        var right = left + placement.Width;
        var bottom = top + placement.Height;

        static bool InRange(long value) => value is >= int.MinValue and <= int.MaxValue;
        return InRange(left) && InRange(top) && InRange(right) && InRange(bottom)
            ? ((int)left, (int)top, (int)right, (int)bottom)
            : null;
    }

    public bool GameSwitchedMode(nint windowHandle, WindowLook look)
    {
        var hwnd = new HWND(windowHandle);
        if (!PInvoke.IsWindow(hwnd) || HasFrame(windowHandle))
        {
            return false;   // gone, or windowed again: then it's simply made borderless again
        }

        var style = (uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE) & ~LookIgnoredStyles;
        if (style == look.Style)
        {
            return false;   // not restyled since our change
        }

        // Popup (no title bar at all, the usual style of fullscreen and "windowed fullscreen") turned on or off
        if (((style ^ look.Style) & (uint)WINDOW_STYLE.WS_POPUP) != 0)
        {
            return true;
        }

        // Some other bit changed. Only a switch if the game also took over the size
        return FillsMonitorInOtherRectangle(hwnd, look);
    }

    public bool GameFilledMonitor(nint windowHandle, WindowLook look)
    {
        var hwnd = new HWND(windowHandle);
        return PInvoke.IsWindow(hwnd) && !PInvoke.IsIconic(hwnd) && !PInvoke.IsZoomed(hwnd) && FillsMonitorInOtherRectangle(hwnd, look);
    }

    /// <summary>
    /// The window fills its whole monitor, in a rectangle we didn't set (a fullscreen placement of ours looks the same,
    /// but is ours).
    /// </summary>
    private static bool FillsMonitorInOtherRectangle(HWND hwnd, WindowLook look)
    {
        if (!PInvoke.GetWindowRect(hwnd, out var rect) || (rect.left, rect.top, rect.right, rect.bottom) == look.Bounds)
        {
            return false;
        }

        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        var monitor = PInvoke.MonitorFromWindow(hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        return PInvoke.GetMonitorInfo(monitor, ref info)
            && rect.left <= info.rcMonitor.left && rect.top <= info.rcMonitor.top
            && rect.right >= info.rcMonitor.right && rect.bottom >= info.rcMonitor.bottom;
    }

    /// <summary>
    /// The popup style on top (not for a child window: that would be a different kind of window), or taken off again
    /// when the option was turned off. Also after a maximized window was restored: its styles are read again then.
    /// </summary>
    private static WINDOW_STYLE WithPopupRule(WINDOW_STYLE current, WINDOW_STYLE newStyle, WindowOptions options)
    {
        if (options.ForcePopup && (current & WINDOW_STYLE.WS_CHILD) == 0)
        {
            return newStyle | WINDOW_STYLE.WS_POPUP;
        }

        return options.RemovePopup && !options.ForcePopup ? newStyle & ~WINDOW_STYLE.WS_POPUP : newStyle;   // our popup style goes again
    }

    public WindowChangeResult MakeBorderless(nint windowHandle, WindowRect placement, MonitorBounds monitor, out bool modified, out WindowChangeError? error,
        Func<bool>? beforeModify = null, WindowOptions options = default)
    {
        modified = false;
        error = null;
        var hwnd = new HWND(windowHandle);

        if (!PInvoke.IsWindow(hwnd) || PInvoke.IsIconic(hwnd))
        {
            return WindowChangeResult.Skipped;
        }

        var style = (WINDOW_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        var exStyle = (WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        var newStyle = style & ~FrameStyles;
        var newExStyle = exStyle & ~EdgeExStyles;

        newStyle = WithPopupRule(style, newStyle, options);

        // Physical pixels: this app is PerMonitorV2 DPI aware, like MonitorBounds and WindowPlacement
        if (ScreenBounds(placement, monitor) is not { } bounds)
        {
            error = new WindowChangeError("position out of range", 0);
            return WindowChangeResult.Failed;   // nothing touched yet
        }

        var (x, y, _, _) = bounds;
        var isMaximized = PInvoke.IsZoomed(hwnd);

        // Idempotent: our own SetWindowPos below triggers a "location changed" event too. Ending up here
        // with nothing to do is what stops that from becoming a loop.
        var needsTopmost = options.AlwaysOnTop && (exStyle & WINDOW_EX_STYLE.WS_EX_TOPMOST) == 0;
        var needsNotTopmost = options.ReleaseTopmost && !options.AlwaysOnTop && (exStyle & WINDOW_EX_STYLE.WS_EX_TOPMOST) != 0;
        var needsMenuOff = options.HideMenuBar && !PInvoke.GetMenu(hwnd).IsNull;
        var needsMenuOn = !options.HideMenuBar && options.RestoreMenu != 0 && PInvoke.GetMenu(hwnd).IsNull;
        if (!isMaximized && style == newStyle && exStyle == newExStyle && !needsTopmost && !needsNotTopmost && !needsMenuOff && !needsMenuOn
            && PInvoke.GetWindowRect(hwnd, out var rect)
            && rect.left == x && rect.top == y
            && rect.right - rect.left == placement.Width && rect.bottom - rect.top == placement.Height)
        {
            return WindowChangeResult.NoChange;
        }

        // Hung: changing the styles would wait for the game until it responds again. Try again later.
        // Only after the "nothing to do" check above, which only reads (sends the game no messages): a borderless
        // game that is busy loading stays "borderless" instead of turning into "not responding" for a while.
        if (ProbeResponse(hwnd) is { } unresponsive)
        {
            error = ProbeError(unresponsive);
            return unresponsive;
        }

        // Changeable and something to do: the caller's last chance to cancel (its recovery record goes to disk here)
        if (beforeModify is not null && !beforeModify())
        {
            return WindowChangeResult.Failed;
        }

        // A maximized window ignores size changes. SHOWNOACTIVATE un-maximizes without stealing focus
        // (SW_RESTORE would activate it).
        if (isMaximized)
        {
            PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            modified = true;   // ShowWindow's return value says nothing about success, so assume it worked

            // Read again: the styles above still have WS_MAXIMIZE, and writing them back would mark the
            // window as maximized again (it would then count as "changed" on every check and trip the fight limit)
            style = (WINDOW_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
            exStyle = (WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            newStyle = WithPopupRule(style, style & ~FrameStyles, options);
            newExStyle = exStyle & ~EdgeExStyles;
        }

        // Only moved or resized (the frame is gone already): the styles are left alone, so the game isn't sent
        // style-change messages for nothing (each one waits for the game to answer)
        var stylesChanged = style != newStyle || exStyle != newExStyle;
        if (stylesChanged)
        {
            var result = SetStyles(hwnd, (uint)style, (uint)newStyle, (uint)exStyle, (uint)newExStyle, ref modified, out error);
            if (result != WindowChangeResult.Applied)
            {
                return result;
            }
        }

        // Onto another monitor: first only move it there, then set the final size. Moved and resized in one go,
        // apps that scale per monitor (e.g. Paint) can miss or misapply the new display's scaling (WM_DPICHANGED)
        // until the user drags them once. The first move lets Windows switch the scaling and the app resize
        // itself; the second, queued behind it on the app's thread (both async), then sets our size.
        // Same approach as PowerToys FancyZones. Monitors are compared instead of DPI values: an app that
        // ignores scaling reports misleading ones, and an extra move between equally scaled monitors is harmless.
        if (!IsOnMonitorAt(hwnd, monitor.Left, monitor.Top))
        {
            if (!PInvoke.SetWindowPos(hwnd, HWND.Null, x, y, 0, 0, PositionFlags | SET_WINDOW_POS_FLAGS.SWP_NOSIZE))
            {
                return LastErrorResult("SetWindowPos (move to display)", out error);
            }

            modified = true;   // moved: its old place is part of what a restore puts back
        }

        // The menu bar off: it takes room inside the window that the game would otherwise get as its own area
        if (needsMenuOff)
        {
            PInvoke.SetMenu(hwnd, HMENU.Null);
            stylesChanged = true;   // the frame is recalculated below
            modified = true;
        }
        else if (needsMenuOn)
        {
            // The option was turned off: the menu bar we took off comes back
            PInvoke.SetMenu(hwnd, new HMENU(options.RestoreMenu));
            stylesChanged = true;
            modified = true;
        }

        // The frame is recalculated once, with the final size (not on the first move above, not when only moving)
        var finalFlags = stylesChanged ? PositionFlags | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED : PositionFlags;
        if (!PInvoke.SetWindowPos(hwnd, HWND.Null, x, y, placement.Width, placement.Height, finalFlags))
        {
            return LastErrorResult("SetWindowPos", out error);
        }

        modified = true;
        SetSquareCorners(hwnd, square: true);

        // Above everything, also above a taskbar that stays visible. Best effort: a window that refuses stays where it is.
        if (needsTopmost)
        {
            PInvoke.SetWindowPos(hwnd, new HWND(-1), 0, 0, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
        }
        else if (needsNotTopmost)
        {
            // The option was turned off: take our own topmost back
            PInvoke.SetWindowPos(hwnd, new HWND(-2), 0, 0, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
        }

        return WindowChangeResult.Applied;
    }

    // DWMWCP_DEFAULT / DWMWCP_DONOTROUND (dwmapi.h): Windows 11 rounds the corners of top-level windows, which shows
    // as four dark notches on a window that fills the screen
    private const int CornerDefault = 0;
    private const int CornerDoNotRound = 1;

    /// <summary>
    /// Best effort and Windows 11 only (older versions don't know the attribute: nothing happens). Not part of the
    /// snapshot: restoring simply takes our own setting back, see <see cref="Restore"/>.
    /// </summary>
    private static unsafe void SetSquareCorners(HWND hwnd, bool square)
    {
        int current = 0;
        var known = PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &current, sizeof(int)).Succeeded;
        if (square ? known && current == CornerDoNotRound : known && current != CornerDoNotRound)
        {
            return;   // already so (square), or not ours to touch (only a setting that looks like ours is taken back)
        }

        var value = square ? CornerDoNotRound : CornerDefault;
        PInvoke.DwmSetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &value, sizeof(int));
    }

    public WindowChangeResult Restore(nint windowHandle, WindowSnapshot snapshot, out WindowChangeError? error, RestoreOptions options = default)
    {
        error = null;
        var hwnd = new HWND(windowHandle);
        if (!PInvoke.IsWindow(hwnd))
        {
            return WindowChangeResult.Skipped;
        }

        if (ProbeResponse(hwnd) is { } unresponsive)
        {
            error = ProbeError(unresponsive);
            return unresponsive;
        }

        // Only the frame and edge bits come from the snapshot: those are the ones MakeBorderless removed.
        // Everything else belongs to the game and stays as it is now: visible/minimized, disabled while it
        // shows a dialog, topmost, layered...
        var currentStyle = (uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        var currentExStyle = (uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        var style = (currentStyle & ~(uint)FrameStyles) | (snapshot.Style & (uint)FrameStyles);

        // The popup style we added: gone again, unless the window had it before
        if (options.RemovePopup && (snapshot.Style & (uint)WINDOW_STYLE.WS_POPUP) == 0)
        {
            style &= ~(uint)WINDOW_STYLE.WS_POPUP;
        }

        // The menu bar we took off: back, if the window hasn't a menu of its own again meanwhile
        if (options.RestoreMenu && snapshot.Menu != 0 && PInvoke.GetMenu(hwnd).IsNull)
        {
            PInvoke.SetMenu(hwnd, new HMENU(snapshot.Menu));
        }
        var exStyle = (currentExStyle & ~(uint)EdgeExStyles) | (snapshot.ExStyle & (uint)EdgeExStyles);

        var restoredAny = false;   // not needed here: a failed restore is simply retried as a whole
        var result = SetStyles(hwnd, currentStyle, style, currentExStyle, exStyle, ref restoredAny, out error);
        if (result != WindowChangeResult.Applied)
        {
            return result;
        }

        // SetWindowPlacement puts back the normal size/position and the maximized state in one go
        var (left, top, right, bottom) = snapshot.NormalRect;
        var placement = new WINDOWPLACEMENT
        {
            length = (uint)Marshal.SizeOf<WINDOWPLACEMENT>(),
            rcNormalPosition = new RECT(left, top, right, bottom),
        };

        if (!PInvoke.IsWindowVisible(hwnd))
        {
            // Hidden by the game since we changed it (e.g. it switched to another window): only put the
            // bounds back. Every other show command would make it visible again. A hidden window can't be
            // set to maximized, so that part of the original state is left to the game.
            placement.showCmd = SHOW_WINDOW_CMD.SW_HIDE;
        }
        else if (PInvoke.IsIconic(hwnd))
        {
            // Minimized by the user (e.g. paused while alt-tabbed): stay minimized, but come back
            // in the original size/position, or maximized, once the user opens it again
            placement.showCmd = SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE;
            if (snapshot.WasMaximized)
            {
                placement.flags = WINDOWPLACEMENT_FLAGS.WPF_RESTORETOMAXIMIZED;
            }
        }
        else
        {
            // Maximizing always activates the window; that's acceptable for a rare restore
            placement.showCmd = snapshot.WasMaximized ? SHOW_WINDOW_CMD.SW_SHOWMAXIMIZED : SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE;
        }

        if (!PInvoke.SetWindowPlacement(hwnd, in placement))
        {
            return LastErrorResult("SetWindowPlacement", out error);
        }

        // Then Windows recalculates the frame at the restored place, so title bar and borders show up cleanly
        if ((style != currentStyle || exStyle != currentExStyle)
            && !PInvoke.SetWindowPos(hwnd, HWND.Null, 0, 0, 0, 0,
                PositionFlags | SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE))
        {
            return LastErrorResult("SetWindowPos (frame)", out error);
        }

        SetSquareCorners(hwnd, square: false);

        // Above all others because we asked for it (the original didn't have it): back to the normal order. A window
        // that was topmost before stays so.
        if ((snapshot.ExStyle & (uint)WINDOW_EX_STYLE.WS_EX_TOPMOST) == 0
            && ((WINDOW_EX_STYLE)(uint)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & WINDOW_EX_STYLE.WS_EX_TOPMOST) != 0)
        {
            PInvoke.SetWindowPos(hwnd, new HWND(-2), 0, 0, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
                | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER | SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS);
        }

        return WindowChangeResult.Applied;
    }

    /// <summary>What the log says about a probe result: only a refused probe has a Win32 error to name.</summary>
    private static WindowChangeError? ProbeError(WindowChangeResult result) =>
        result == WindowChangeResult.AccessDenied ? new WindowChangeError("SendMessageTimeout", ErrorAccessDenied) : null;

    /// <summary>
    /// A game's message loop that stalls right after IsHungAppWindow (which only turns true after about 5 seconds)
    /// would block the style changes, and with them the single watcher thread. A bounded probe first: a game that
    /// doesn't answer within the time is treated like a hung one and tried again later.
    /// </summary>
    /// <returns>
    /// Null when the game answers. Otherwise the result to return: NotResponding for a hung or slow game,
    /// AccessDenied when the probe itself is refused (an elevated game, UIPI), Skipped when the window is gone.
    /// Only a refused probe is not "not responding": retrying it would never help.
    /// </returns>
    private static unsafe WindowChangeResult? ProbeResponse(HWND hwnd)
    {
        if (PInvoke.IsHungAppWindow(hwnd))
        {
            return WindowChangeResult.NotResponding;
        }

        nuint ignored;
        Marshal.SetLastPInvokeError(0);
        if (PInvoke.SendMessageTimeout(hwnd, WmNull, 0, 0,
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG | SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_BLOCK, ProbeTimeoutMs, &ignored) != 0)
        {
            return null;
        }

        return Marshal.GetLastPInvokeError() switch
        {
            ErrorAccessDenied => WindowChangeResult.AccessDenied,
            ErrorInvalidWindowHandle => WindowChangeResult.Skipped,
            _ => WindowChangeResult.NotResponding,   // timeout (error 1460 or 0) or an aborted hung window
        };
    }

    /// <summary>Whether the window is (mostly) on the monitor whose top-left corner is at the given point.</summary>
    private static bool IsOnMonitorAt(HWND hwnd, int left, int top)
    {
        var target = PInvoke.MonitorFromPoint(new System.Drawing.Point(left, top), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL);

        // No monitor there (unplugged since the displays were read): nothing to move to, so no extra move
        return target.IsNull
            || PInvoke.MonitorFromWindow(hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST) == target;
    }

    /// <summary>Writes only the style words that differ from the current ones: each write sends the game a message.</summary>
    /// <param name="modified">Set to true as soon as one of the two styles was changed.</param>
    private static WindowChangeResult SetStyles(HWND hwnd, uint currentStyle, uint style, uint currentExStyle, uint exStyle,
        ref bool modified, out WindowChangeError? error)
    {
        error = null;

        // SetWindowLong returns the previous value, which can legitimately be 0.
        // Only "0 and last error set" means failure, so the last error has to be cleared first.
        if (style != currentStyle)
        {
            Marshal.SetLastPInvokeError(0);
            if (PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE, (int)style) == 0
                && Marshal.GetLastPInvokeError() != 0)
            {
                return LastErrorResult("SetWindowLong (style)", out error);
            }

            modified = true;
        }

        if (exStyle != currentExStyle)
        {
            Marshal.SetLastPInvokeError(0);
            if (PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)exStyle) == 0
                && Marshal.GetLastPInvokeError() != 0)
            {
                return LastErrorResult("SetWindowLong (extended style)", out error);
            }

            modified = true;
        }

        return WindowChangeResult.Applied;
    }

    // Windows blocks changes to windows of elevated processes (UIPI) with "access denied"
    private static WindowChangeResult LastErrorResult(string operation, out WindowChangeError? error)
    {
        var code = Marshal.GetLastPInvokeError();
        error = new WindowChangeError(operation, code);
        return code == ErrorAccessDenied ? WindowChangeResult.AccessDenied : WindowChangeResult.Failed;
    }
}
