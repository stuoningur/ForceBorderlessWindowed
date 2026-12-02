using System.Globalization;
using System.IO;

using Microsoft.Win32;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// The optional per-game effects that only apply while the game is in the foreground:
/// confining the mouse to the game window, hiding the taskbar on the game's display, and a black background
/// behind the game on its display (see <see cref="GameBackdrop"/>; nothing to undo after a crash, the window
/// goes with the process).
///
/// Normally used by the watcher thread only. Locked anyway, because exiting releases everything from another
/// thread: the watcher thread may be stuck waiting for a hung game then. None of the calls in here wait for
/// another program (ShowWindowAsync only posts), so the lock is never held for long.
///
/// What is applied is also recorded in a volatile registry key (Windows deletes it at sign-out/restart).
/// If the app crashes or is killed, the next start undoes exactly that, and nothing that someone else did.
/// </summary>
internal sealed class ForegroundEffects : IForegroundEffects
{
    private readonly IShellApi _api;
    private readonly IEffectsStateStore _store;
    private readonly Func<IBackdrop> _createBackdrop;

    private readonly Lock _lock = new();

    /// <summary>The clip rectangle we set, null if we don't confine the mouse right now.</summary>
    private RECT? _clip;

    /// <summary>The window rectangle <see cref="_clip"/> was set for (the clip itself may be clamped to the screen).</summary>
    private RECT? _clipRequested;

    private readonly List<HWND> _hiddenTaskbars = [];

    /// <summary>Created the first time a game wants it; its own thread, see <see cref="GameBackdrop"/>.</summary>
    private IBackdrop? _backdrop;

    /// <summary>Which game and monitor the backdrop covers now; null = hidden. Repeated updates then post nothing.</summary>
    private (HWND Game, RECT Monitor, int Opacity)? _backdropShown;

    /// <summary>Set on exit: from then on nothing is applied anymore.</summary>
    private bool _stopped;

    /// <summary>What was last written to the registry, so it's only written when something changed.</summary>
    private string? _recordedState;

    public ForegroundEffects()
        : this(new Win32ShellApi(), new RegistryEffectsStateStore(), () => new GameBackdrop(), new CoreAudioProcessAudio())
    {
    }

    public ForegroundEffects(IShellApi api, IEffectsStateStore store, Func<IBackdrop> createBackdrop, IProcessAudio? audio = null)
    {
        _api = api;
        _store = store;
        _createBackdrop = createBackdrop;
        _audio = audio;
    }

    private readonly IProcessAudio? _audio;

    /// <summary>The processes whose audio we muted; the key is the process ID, the value when it was last (re)applied.</summary>
    private readonly Dictionary<uint, long> _muted = [];

    /// <summary>
    /// A game opens its audio sessions when it likes, and a new one after we muted: muted processes are looked at again
    /// this often. Cheap: a few Core Audio calls.
    /// </summary>
    private const long MuteRescanMilliseconds = 2000;

    public void UpdateMute(IReadOnlySet<uint> processIds)
    {
        if (_audio is null)
        {
            return;
        }

        lock (_lock)
        {
            IReadOnlySet<uint> wanted = _stopped ? new HashSet<uint>() : processIds;
            var now = Environment.TickCount64;

            foreach (var gone in _muted.Keys.Where(pid => !wanted.Contains(pid)).ToList())
            {
                _audio.SetMuted(gone, false);
                _muted.Remove(gone);
            }

            foreach (var pid in wanted)
            {
                if (!_muted.TryGetValue(pid, out var last))
                {
                    _muted[pid] = now;
                    _audio.SetMuted(pid, true);
                }
                else if (now - last >= MuteRescanMilliseconds)
                {
                    _muted[pid] = now;
                    _audio.SetMuted(pid, true);   // a session that started since
                }
            }

            RecordState();
        }
    }

    private bool _awake;

    /// <summary>True while anything is applied. The cursor clip needs regular re-checking then.</summary>
    public bool IsActive
    {
        get
        {
            lock (_lock)
            {
                return _clip is not null || _hiddenTaskbars.Count > 0 || _backdropShown is not null || _muted.Count > 0;
            }
        }
    }

    /// <param name="gameWindow">The foreground game window, or 0 if no (configured) game is in the foreground.</param>
    public void Update(nint gameWindow, bool lockCursor, bool hideTaskbar, bool blackBackground, bool preventSleep = false,
        int backdropOpacity = 100, bool dimOtherDisplays = false)
    {
        lock (_lock)
        {
            var hwnd = _stopped ? HWND.Null : new HWND(gameWindow);

            // Only on a change: the request is a call into Windows, and this runs on every foreground event and tick
            var keepAwake = preventSleep && !hwnd.IsNull;
            if (keepAwake != _awake)
            {
                _api.KeepAwake(keepAwake);
                _awake = keepAwake;
            }

            if (lockCursor && !hwnd.IsNull)
            {
                LockCursor(hwnd);
            }
            else
            {
                ReleaseCursor();
            }

            if (hideTaskbar && !hwnd.IsNull)
            {
                HideTaskbars(hwnd);
            }
            else
            {
                ShowHiddenTaskbars();
            }

            if (blackBackground && !hwnd.IsNull)
            {
                ShowBackdrop(hwnd, Math.Clamp(backdropOpacity, Models.GameProfile.MinBackdropOpacity, 100), dimOtherDisplays);
            }
            else
            {
                HideBackdrop();
            }

            RecordState();
        }
    }

    /// <summary>Releases everything for good (app exit). Any thread.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _stopped = true;
            UpdateMute(new HashSet<uint>());
            Update(0, lockCursor: false, hideTaskbar: false, blackBackground: false, preventSleep: false);
            _backdrop?.Dispose();
            _backdrop = null;
        }
    }

    public void UndoLeftovers() => UndoRecorded();

    /// <summary>Covers the game's monitor behind the game; follows the game to another monitor.</summary>
    private void ShowBackdrop(HWND game, int opacity, bool allDisplays)
    {
        if (!_api.TryGetMonitorRect(game, out var monitor))
        {
            HideBackdrop();
            return;
        }

        // All displays: the backdrop sits right below the game in the z-order, so it covers whatever is on the other displays too
        if (allDisplays)
        {
            monitor = _api.VirtualScreen();
        }

        if (_backdropShown is { } shown && shown.Game == game && Same(shown.Monitor, monitor) && shown.Opacity == opacity)
        {
            // Nothing to move, but another window may have slipped in between the game and its backdrop
            _backdrop?.Reassert(game);
            return;
        }

        (_backdrop ??= _createBackdrop()).Show(game, monitor, opacity);
        _backdropShown = (game, monitor, opacity);
    }

    private void HideBackdrop()
    {
        if (_backdropShown is not null)
        {
            _backdrop?.Hide();
            _backdropShown = null;
        }
    }

    /// <summary>
    /// Clean-up after a crash: on startup, and from the crash handler. Undoes only what the registry says we
    /// applied, and only if it is still as we left it: a taskbar that's visible again or a cursor clip that
    /// someone else changed is left alone. Doesn't need an instance, so it works from any thread.
    /// </summary>
    public static void UndoRecorded()
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RegistryEffectsStateStore.StateKeyPath))
            {
                if (key is null)
                {
                    return;
                }

                if (key.GetValue(RegistryEffectsStateStore.TaskbarsValue) is string[] taskbars)
                {
                    var current = Win32ShellApi.FindTaskbars();
                    foreach (var value in taskbars)
                    {
                        // Explorer restarted meanwhile = new handles, nothing of ours to undo
                        if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var handle)
                            && current.Contains(new HWND((nint)handle))
                            && !PInvoke.IsWindowVisible(new HWND((nint)handle)))
                        {
                            PInvoke.ShowWindowAsync(new HWND((nint)handle), SHOW_WINDOW_CMD.SW_SHOWNA);
                        }
                    }
                }

                // Muted processes: given back whatever the state of the mixer is, nothing else knows who muted what
                if (key.GetValue(RegistryEffectsStateStore.MutedValue) is string[] muted)
                {
                    new CoreAudioProcessAudio().UnmuteAll(muted
                        .Select(text => uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : 0)
                        .Where(pid => pid != 0));
                }

                if (key.GetValue(RegistryEffectsStateStore.ClipValue) is string clipText && TryParseRect(clipText, out var clip)
                    && PInvoke.GetClipCursor(out var currentClip) && Same(currentClip, clip))
                {
                    PInvoke.ClipCursor((RECT?)null);
                }
            }

            Registry.CurrentUser.DeleteSubKeyTree(RegistryEffectsStateStore.StateKeyPath, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Best effort: never let the clean-up itself break startup or the crash handler
        }
    }

    private void LockCursor(HWND hwnd)
    {
        if (!_api.TryGetWindowRect(hwnd, out var target) || !_api.TryGetClipCursor(out var current))
        {
            ReleaseCursor();
            return;
        }

        // Our own clip, already set for this very window rectangle. A window partly off-screen is clamped by Windows, so
        // the clip never equals the target: without this, every tick would set it again and read it back
        if (_clip is { } ours && _clipRequested is { } requested && Same(current, ours) && Same(target, requested))
        {
            return;
        }

        if (Same(current, target))
        {
            // Already in place. Ownership stays as it is: if the game confined the mouse to its window
            // itself, that clip isn't ours, and releasing it on alt-tab is the game's business, not ours.
            return;
        }

        // Only take over an unconfined mouse (= clip is the whole virtual screen) or our own old rectangle.
        // Anything else was set by someone else, most likely the game itself (e.g. locked to the center
        // for mouse look): overriding it would break the game. Windows also resets the clip on its own
        // at times (e.g. UAC prompt); the regular re-check puts it back then.
        if (Same(current, _api.VirtualScreen()) || (_clip is { } old && Same(current, old)))
        {
            // Only ours if it actually took effect; otherwise ReleaseCursor would later remove someone else's
            if (_api.ClipCursor(target))
            {
                // Windows clamps the rectangle to the virtual screen (a window partly off-screen): what is active
                // then differs from target, and ReleaseCursor compares against what we keep. Read it back.
                _clip = _api.TryGetClipCursor(out var actual) ? actual : target;
                _clipRequested = target;
            }
        }
    }

    private void ReleaseCursor()
    {
        if (_clip is not { } ours)
        {
            return;
        }

        // Couldn't even ask: unknown whether our clip is still active, so it stays recorded (crash clean-up)
        // and the next update tries again
        if (!_api.TryGetClipCursor(out var current))
        {
            return;
        }

        // Only remove our own clip, never one the game has set in the meantime
        if (Same(current, ours) && !_api.ClipCursor(null))
        {
            // Refused (e.g. while another desktop like the UAC prompt is active): still ours, so it stays
            // recorded for the crash clean-up, and the next update (the re-check timer keeps running) tries again
            return;
        }

        _clip = null;
        _clipRequested = null;
    }

    private void HideTaskbars(HWND game)
    {
        // Only the taskbar(s) on the game's display; other displays keep theirs (Discord, video...)
        var gameMonitor = _api.MonitorOf(game);

        foreach (var taskbar in _api.GetTaskbars())
        {
            var onGameMonitor = _api.MonitorOf(taskbar) == gameMonitor;
            var hiddenByUs = _hiddenTaskbars.Contains(taskbar);

            if (onGameMonitor && _api.IsVisible(taskbar))
            {
                // Also when we hid it before: Explorer shows it again at times (a notification, a flash), and the
                // regular re-check has to put it away again while the game is in the foreground
                _api.HideAsync(taskbar);
                if (!hiddenByUs)
                {
                    _hiddenTaskbars.Add(taskbar);
                }
            }
            else if (!onGameMonitor && hiddenByUs)
            {
                // The game moved to another display
                if (TryShow(taskbar))
                {
                    _hiddenTaskbars.Remove(taskbar);
                }
            }
        }
    }

    private void ShowHiddenTaskbars()
    {
        // Shown without activating, so the window the user switched to keeps the focus. One that Windows refused to
        // post the request for stays recorded and is tried again with the next update.
        _hiddenTaskbars.RemoveAll(TryShow);
    }

    /// <returns>True when there is nothing left to do for the taskbar: shown, or gone (Explorer restarted).</returns>
    private bool TryShow(HWND taskbar) => _api.ShowAsync(taskbar) || !_api.Exists(taskbar);

    /// <summary>Writes what is applied to the registry, or removes the key when nothing is.</summary>
    private void RecordState()
    {
        // The common case on the 500 ms ticks: nothing applied and nothing recorded, so nothing to build or compare
        if (_clip is null && _hiddenTaskbars.Count == 0 && _muted.Count == 0 && _recordedState is null)
        {
            return;
        }

        var clip = _clip is { } c ? string.Create(CultureInfo.InvariantCulture, $"{c.left},{c.top},{c.right},{c.bottom}") : null;
        var taskbars = _hiddenTaskbars.Select(t => ((nint)t).ToString(CultureInfo.InvariantCulture)).ToArray();
        var muted = _muted.Keys.Order().Select(pid => pid.ToString(CultureInfo.InvariantCulture)).ToArray();
        var state = clip is null && taskbars.Length == 0 && muted.Length == 0
            ? null
            : $"{clip}|{string.Join(',', taskbars)}|{string.Join(',', muted)}";

        // Nothing recorded and nothing applied: also true at startup, when UndoRecorded just removed the key
        if (state == _recordedState)
        {
            return;
        }

        try
        {
            if (state is null)
            {
                _store.Clear();
            }
            else
            {
                _store.Write(clip, taskbars, muted);
            }

            _recordedState = state;
        }
        catch (IOException)
        {
            // Only the crash clean-up depends on it; the effects themselves work without
        }
    }

    private static bool TryParseRect(string text, out RECT rect)
    {
        rect = default;
        var parts = text.Split(',');
        if (parts.Length != 4
            || !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var left)
            || !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var top)
            || !int.TryParse(parts[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var right)
            || !int.TryParse(parts[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var bottom))
        {
            return false;
        }

        rect = new RECT(left, top, right, bottom);
        return true;
    }

    private static bool Same(RECT a, RECT b) =>
        a.left == b.left && a.top == b.top && a.right == b.right && a.bottom == b.bottom;
}
