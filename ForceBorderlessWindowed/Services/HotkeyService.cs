using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

using ForceBorderlessWindowed.Models;

using Microsoft.Extensions.Logging;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ForceBorderlessWindowed.Services;

/// <summary>
/// Registers the global hotkeys with Windows (RegisterHotKey) and runs their actions.
/// Windows sends WM_HOTKEY to a window, so this owns a hidden message-only window on the UI thread.
/// Re-registers whenever the saved hotkeys change.
/// </summary>
internal sealed partial class HotkeyService(
    ISettingsService settings,
    HotkeyActions actions,
    ILogger<HotkeyService> logger) : IHotkeyService, IDisposable
{
    /// <summary>Derived from <see cref="HotkeySettings.IsGlobal"/>: a new global action needs no second list to update.</summary>
    private static readonly HotkeyAction[] GlobalActions = [.. Enum.GetValues<HotkeyAction>().Where(HotkeySettings.IsGlobal)];

    /// <summary>
    /// Hotkey id for <see cref="IsAvailable"/>: the last one an app may use (0x0000–0xBFFF), far from the
    /// <see cref="HotkeyAction"/> values, so a WM_HOTKEY for it in that brief moment is ignored.
    /// </summary>
    private const int ProbeId = 0xBFFF;

    /// <summary>Parent for message-only windows: never visible, no taskbar entry, not in EnumWindows.</summary>
    private static readonly nint HwndMessage = -3;

    private readonly ILogger<HotkeyService> _logger = logger;
    private HwndSource? _window;

    /// <summary>The hotkeys that are registered right now; null = none (not started, suspended or disposed).</summary>
    private HotkeySettings? _registered;

    private int _suspendCount;
    private HashSet<HotkeyAction> _failed = [];

    public IReadOnlySet<HotkeyAction> FailedHotkeys => _failed;

    public event EventHandler? FailedHotkeysChanged;

    /// <summary>Called by App on the UI thread once the app is up.</summary>
    public void Start()
    {
        _window = new HwndSource(new HwndSourceParameters("ForceBorderlessWindowed.Hotkeys")
        {
            ParentWindow = HwndMessage,
            WindowStyle = 0,
        });
        _window.AddHook(WndProc);

        settings.SettingsChanged += OnSettingsChanged;
        Register();
    }

    public IDisposable Suspend()
    {
        if (_suspendCount++ == 0)
        {
            UnregisterAll();
        }

        return new Suspension(this);
    }

    private void Resume()
    {
        if (--_suspendCount == 0)
        {
            Register();
        }
    }

    private sealed class Suspension(HotkeyService owner) : IDisposable
    {
        private HotkeyService? _owner = owner;

        // Only the first Dispose counts, so a double dispose can't resume someone else's suspension
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Resume();
    }

    // Every save raises this (e.g. Pause too): only re-register when the hotkeys themselves changed
    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (_suspendCount == 0 && settings.Current.Hotkeys != _registered)
        {
            Register();
        }
    }

    public bool IsAvailable(Hotkey hotkey)
    {
        if (_window is null)
        {
            return true;   // not started: nothing to check with
        }

        // Ours right now: registering it again would fail, but that's no conflict
        if (_registered is { } registered && GlobalActions.Any(a => !_failed.Contains(a) && registered.Get(a) == hotkey))
        {
            return true;
        }

        if (!TryRegister(ProbeId, hotkey))
        {
            var error = Marshal.GetLastPInvokeError();

            // Called from the low-level keyboard hook while recording (see HotkeyRecordingHook): Windows drops that hook
            // when it is slow to answer, so no file access here
            _ = Task.Run(() => LogProbeTaken(hotkey, error));
            return false;
        }

        PInvoke.UnregisterHotKey(Handle, ProbeId);
        return true;
    }

    public void RetryFailed()
    {
        // While suspended, the resume registers them anyway
        if (_failed.Count > 0 && _suspendCount == 0)
        {
            LogRetry(_failed.Count);
            Register();
        }
    }

    private void Register()
    {
        UnregisterAll();
        if (_window is null || _suspendCount > 0)
        {
            return;
        }

        var hotkeys = settings.Current.Hotkeys;
        var failed = new HashSet<HotkeyAction>();

        foreach (var action in GlobalActions)
        {
            if (hotkeys.Get(action) is not { } hotkey)
            {
                continue;
            }

            if (!TryRegister((int)action, hotkey))
            {
                failed.Add(action);
                LogRegisterFailed(action, HotkeyRules.Format(hotkey), Marshal.GetLastPInvokeError());
            }
        }

        _registered = hotkeys;

        if (!failed.SetEquals(_failed))
        {
            _failed = failed;
            FailedHotkeysChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UnregisterAll()
    {
        if (_window is null || _registered is null)
        {
            return;
        }

        foreach (var action in GlobalActions)
        {
            // Fails harmlessly for the ones that weren't registered
            PInvoke.UnregisterHotKey(Handle, (int)action);
        }

        _registered = null;
    }

    private bool TryRegister(int id, Hotkey hotkey)
    {
        // NOREPEAT: holding the keys down toggles Pause once, not over and over
        var modifiers = ToNative(hotkey.Modifiers) | HOT_KEY_MODIFIERS.MOD_NOREPEAT;
        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(hotkey.Key);
        return PInvoke.RegisterHotKey(Handle, id, modifiers, virtualKey);
    }

    private HWND Handle => (HWND)_window!.Handle;

    private static HOT_KEY_MODIFIERS ToNative(ModifierKeys modifiers)
    {
        HOT_KEY_MODIFIERS result = 0;
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            result |= HOT_KEY_MODIFIERS.MOD_CONTROL;
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            result |= HOT_KEY_MODIFIERS.MOD_ALT;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            result |= HOT_KEY_MODIFIERS.MOD_SHIFT;
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            result |= HOT_KEY_MODIFIERS.MOD_WIN;
        }

        return result;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == (int)PInvoke.WM_HOTKEY && Enum.IsDefined((HotkeyAction)(int)wParam))
        {
            handled = true;
            var action = (HotkeyAction)(int)wParam;

            // Queued instead of run inside the window procedure: an exception then reaches the app's
            // normal handler (error dialog + log), and the message is answered right away
            _window!.Dispatcher.BeginInvoke(() => Run(action));
        }

        return 0;
    }

    private void Run(HotkeyAction action) => actions.Run(action);

    public void Dispose()
    {
        if (_window is null)
        {
            return;
        }

        settings.SettingsChanged -= OnSettingsChanged;
        UnregisterAll();
        _window.RemoveHook(WndProc);
        _window.Dispose();
        _window = null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hotkey {Action} ({Keys}) could not be registered, error {Error}: probably used by another program")]
    private partial void LogRegisterFailed(HotkeyAction action, string keys, int error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey {Keys} is taken (checked while recording), error {Error}")]
    private partial void LogProbeTaken(Hotkey keys, int error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Trying {Count} refused hotkey(s) again")]
    private partial void LogRetry(int count);

}
