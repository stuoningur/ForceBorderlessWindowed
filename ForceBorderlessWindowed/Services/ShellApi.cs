using Microsoft.Win32;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// The per-game effects that apply while a game is in the foreground (see <see cref="ForegroundEffects"/>). An interface
/// so the watcher can run in tests without touching the real mouse clip, taskbar or registry.
/// </summary>
internal interface IForegroundEffects
{
    /// <summary>True while anything is applied. The cursor clip needs regular re-checking then.</summary>
    bool IsActive { get; }

    /// <param name="gameWindow">The foreground game window, or 0 if no (configured) game is in the foreground.</param>
    void Update(nint gameWindow, bool lockCursor, bool hideTaskbar, bool blackBackground, bool preventSleep = false,
        int backdropOpacity = 100, bool dimOtherDisplays = false);

    /// <summary>
    /// The processes whose audio is muted now (the games with "mute in the background" that are not in the foreground);
    /// everything muted before that isn't in the set anymore is given back. Called with the full set every time.
    /// </summary>
    void UpdateMute(IReadOnlySet<uint> processIds);

    /// <summary>Releases everything for good (app exit). Any thread.</summary>
    void Stop();

    /// <summary>Undoes what an earlier run applied and didn't release (crash), see ForegroundEffects.UndoRecorded.</summary>
    void UndoLeftovers();
}

/// <summary>The Win32 calls <see cref="ForegroundEffects"/> makes, so its rules can be tested against a fake screen.</summary>
internal interface IShellApi
{
    bool TryGetWindowRect(HWND window, out RECT rect);

    bool TryGetClipCursor(out RECT clip);

    /// <summary>
    /// Asks Windows not to turn the display off or sleep (on) or takes the request back (off). The request belongs to the
    /// calling thread and ends with it, so a crash never leaves it behind.
    /// </summary>
    void KeepAwake(bool on);

    /// <summary>Confines the mouse to the rectangle; null frees it. False if Windows refused.</summary>
    bool ClipCursor(RECT? rect);

    /// <summary>The rectangle of all displays together: the clip of an unconfined mouse.</summary>
    RECT VirtualScreen();

    /// <summary>An identifier of the display the window is (mostly) on.</summary>
    nint MonitorOf(HWND window);

    /// <summary>The rectangle of the display the window is (mostly) on; false if it can't be found out.</summary>
    bool TryGetMonitorRect(HWND window, out RECT monitor);

    /// <summary>The main taskbar plus one "secondary" taskbar per additional display.</summary>
    IReadOnlyList<HWND> GetTaskbars();

    bool IsVisible(HWND window);

    /// <summary>Posts the request (never waits for the program that owns the window).</summary>
    void HideAsync(HWND window);

    /// <summary>
    /// Shows without activating, so the window the user switched to keeps the focus. Posts the request; false if
    /// Windows refused to post it.
    /// </summary>
    bool ShowAsync(HWND window);

    /// <summary>False once the window is gone (Explorer restarted: its taskbars have new handles).</summary>
    bool Exists(HWND window);
}

/// <summary>
/// What is applied is recorded in a volatile registry key (Windows deletes it at sign-out/restart), so that the next
/// start can undo exactly that after a crash.
/// </summary>
internal interface IEffectsStateStore
{
    /// <summary>Records what is applied: the mouse clip ("l,t,r,b"), the handles of the hidden taskbars, the muted process IDs.</summary>
    void Write(string? clip, IReadOnlyList<string> taskbars, IReadOnlyList<string>? mutedProcesses = null);

    /// <summary>Nothing is applied anymore.</summary>
    void Clear();
}

/// <summary>The black window behind a game, see <see cref="GameBackdrop"/>.</summary>
internal interface IBackdrop : IDisposable
{
    /// <param name="opacityPercent">How dark it is: 100 = solid black.</param>
    void Show(nint gameWindow, RECT monitor, int opacityPercent = 100);

    /// <summary>Puts the backdrop directly below the game again if another window slipped in between. Cheap otherwise.</summary>
    void Reassert(nint gameWindow);

    void Hide();
}

internal sealed class Win32ShellApi : IShellApi
{
    public bool TryGetWindowRect(HWND window, out RECT rect) => PInvoke.GetWindowRect(window, out rect);

    public bool TryGetClipCursor(out RECT clip) => PInvoke.GetClipCursor(out clip);

    public bool ClipCursor(RECT? rect) => PInvoke.ClipCursor(rect);

    public void KeepAwake(bool on) => PInvoke.SetThreadExecutionState(
        on ? EXECUTION_STATE.ES_CONTINUOUS | EXECUTION_STATE.ES_DISPLAY_REQUIRED | EXECUTION_STATE.ES_SYSTEM_REQUIRED
           : EXECUTION_STATE.ES_CONTINUOUS);

    public RECT VirtualScreen()
    {
        var x = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_XVIRTUALSCREEN);
        var y = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_YVIRTUALSCREEN);
        var width = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXVIRTUALSCREEN);
        var height = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYVIRTUALSCREEN);
        return new RECT(x, y, x + width, y + height);
    }

    public unsafe nint MonitorOf(HWND window) =>
        (nint)PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST).Value;

    public bool TryGetMonitorRect(HWND window, out RECT monitorRect)
    {
        var info = new MONITORINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        var monitor = PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        var found = PInvoke.GetMonitorInfo(monitor, ref info);
        monitorRect = info.rcMonitor;
        return found;
    }

    public IReadOnlyList<HWND> GetTaskbars() => FindTaskbars();

    public bool IsVisible(HWND window) => PInvoke.IsWindowVisible(window);

    // The taskbar belongs to Explorer: ShowWindowAsync only posts the request, so a hanging Explorer can't block the watcher thread.
    public void HideAsync(HWND window) => PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_HIDE);

    public bool ShowAsync(HWND window) => PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_SHOWNA);

    public bool Exists(HWND window) => PInvoke.IsWindow(window);

    /// <summary>The main taskbar plus one "secondary" taskbar per additional display (if enabled).</summary>
    public static List<HWND> FindTaskbars()
    {
        var result = new List<HWND>();

        var main = PInvoke.FindWindow("Shell_TrayWnd", null);
        if (!main.IsNull)
        {
            result.Add(main);
        }

        var secondary = HWND.Null;
        while (!(secondary = PInvoke.FindWindowEx(HWND.Null, secondary, "Shell_SecondaryTrayWnd", null)).IsNull)
        {
            result.Add(secondary);
        }

        return result;
    }
}

internal sealed class RegistryEffectsStateStore : IEffectsStateStore
{
    public const string StateKeyPath = @"Software\ForceBorderlessWindowed\ActiveEffects";
    public const string ClipValue = "Clip";
    public const string TaskbarsValue = "HiddenTaskbars";
    public const string MutedValue = "MutedProcesses";

    // Only the crash clean-up depends on it; the effects themselves work without: a failure here is not an error
    public void Write(string? clip, IReadOnlyList<string> taskbars, IReadOnlyList<string>? mutedProcesses = null)
    {
        try
        {
            // Volatile: kept in memory only, gone after sign-out or restart (as are the effects themselves)
            using var key = Registry.CurrentUser.CreateSubKey(StateKeyPath, writable: true, RegistryOptions.Volatile);
            if (clip is null)
            {
                key.DeleteValue(ClipValue, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(ClipValue, clip);
            }

            key.SetValue(TaskbarsValue, taskbars.ToArray(), RegistryValueKind.MultiString);
            key.SetValue(MutedValue, (mutedProcesses ?? []).ToArray(), RegistryValueKind.MultiString);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            throw new System.IO.IOException("The state of the effects could not be recorded.", ex);
        }
    }

    public void Clear()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(StateKeyPath, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            throw new System.IO.IOException("The state of the effects could not be cleared.", ex);
        }
    }
}
