using System.Globalization;
using System.IO;
using System.Text;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;

using Microsoft.Extensions.Logging;

using Windows.Win32;

namespace ForceBorderlessWindowed.Services;

/// <summary>Why <see cref="IForegroundProgramFinder.Find"/> found no program.</summary>
internal enum ForegroundLookup
{
    Found,
    NoWindow,
    OwnProcess,
    WindowsApp,

    /// <summary>The program's file can't be read: it usually runs as administrator, or is protected.</summary>
    AccessDenied,
}

/// <summary>The foreground window and its program, as a global hotkey sees them.</summary>
internal interface IForegroundProgramFinder
{
    /// <summary>What the last <see cref="Find"/> found; why it found nothing, otherwise.</summary>
    ForegroundLookup LastLookup => ForegroundLookup.NoWindow;

    /// <summary>
    /// The foreground window (the one that owns a dialog or popup in front) and its program, or null for this app,
    /// Windows' own programs (Explorer, the desktop) and protected processes.
    /// </summary>
    (nint Window, RunningProgram Program)? Find();
}

/// <summary>The two sounds of the global hotkeys, see <see cref="HotkeySounds"/>.</summary>
internal interface IHotkeySounds
{
    void Success();

    void Failure();
}

internal sealed class SystemHotkeySounds : IHotkeySounds
{
    public void Success() => HotkeySounds.Success();

    public void Failure() => HotkeySounds.Failure();
}

internal sealed partial class ForegroundProgramFinder(ILogger<ForegroundProgramFinder> logger) : IForegroundProgramFinder
{
    public ForegroundLookup LastLookup { get; private set; }

    public (nint Window, RunningProgram Program)? Find()
    {
        LastLookup = ForegroundLookup.Found;
        var foreground = PInvoke.GetForegroundWindow();
        if (foreground.IsNull)
        {
            LastLookup = ForegroundLookup.NoWindow;
            return null;
        }

        // A game's dialog or launcher popup: use the window that owns it, but never a hidden owner window
        var window = WindowQueries.GetOwningMainWindow(foreground);

        var processId = WindowQueries.GetProcessId(window);
        if (processId == 0 || processId == Environment.ProcessId)
        {
            LogNoForegroundProgram("this app or no process");
            LastLookup = processId == 0 ? ForegroundLookup.NoWindow : ForegroundLookup.OwnProcess;
            return null;
        }

        var path = WindowQueries.GetExecutablePath(processId);
        if (path is null)
        {
            LogNoForegroundProgram("exe path not readable");
            LastLookup = ForegroundLookup.AccessDenied;
            return null;
        }

        if (path.StartsWith(WindowQueries.WindowsFolder, StringComparison.OrdinalIgnoreCase))
        {
            LogNoForegroundProgram("a Windows program");
            LastLookup = ForegroundLookup.WindowsApp;
            return null;
        }

        return (window, new RunningProgram((int)processId, Path.GetFileName(path), WindowQueries.GetWindowTitle(window), path,
            WindowHandle: 0, WindowClassName: WindowQueries.GetWindowClass(window)));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey: foreground window not added ({Reason})")]
    private partial void LogNoForegroundProgram(string reason);
}

/// <summary>
/// What each global hotkey does once it was pressed: pause, add the game in the foreground, make a window borderless
/// once, apply now, put back, next display. Separate from <see cref="HotkeyService"/>, which only registers the hotkeys
/// with Windows, so these rules can be tested without Windows.
/// A hotkey is pressed in a game: the result is a sound and a short message over the game, never a dialog.
/// </summary>
internal sealed partial class HotkeyActions(
    ISettingsService settings,
    IGameIconService icons,
    IGameWindowCommands gameWindows,
    IGameOverlay overlay,
    IHotkeySounds sounds,
    IForegroundProgramFinder foreground,
    ILogger<HotkeyActions> logger,
    IAppShell? shell = null)
{
    /// <summary>Runs the action of a global hotkey. UI thread; the results of commands arrive on the watcher's thread.</summary>
    public void Run(HotkeyAction action)
    {
        LogPressed(action);
        switch (action)
        {
            case HotkeyAction.TogglePause:
                // Same as the tray toggle: tray checkmark, tooltip and settings window follow through SettingsChanged
                if (TryUpdate(current => current with { IsPaused = !current.IsPaused }))
                {
                    PlaySuccess();   // like every other hotkey that worked: the sound says it, the overlay may be off
                    overlay.Show(settings.Current.IsPaused ? Strings.Overlay_Paused : Strings.Overlay_Resumed,
                        settings.Current.IsPaused ? OverlayKind.Info : OverlayKind.Success);
                }

                break;

            case HotkeyAction.AddForegroundGame:
                AddForegroundGame();
                break;

            case HotkeyAction.ApplyToForeground:
                ApplyToForeground();
                break;

            case HotkeyAction.ReapplyNow:
                ReapplyNow();
                break;

            case HotkeyAction.ToggleForegroundGame:
                ToggleForegroundGame();
                break;

            case HotkeyAction.MoveToNextDisplay:
                MoveToDisplay(previous: false);
                break;

            case HotkeyAction.MoveToPreviousDisplay:
                MoveToDisplay(previous: true);
                break;

            case HotkeyAction.OpenSettings:
                shell?.ShowSettingsWindow();
                break;

            case HotkeyAction.ToggleLockCursor:
                ToggleEffect(GameEffect.LockCursor, Strings.Overlay_Effect_LockCursor_On, Strings.Overlay_Effect_LockCursor_Off);
                break;

            case HotkeyAction.ToggleHideTaskbar:
                ToggleEffect(GameEffect.HideTaskbar, Strings.Overlay_Effect_HideTaskbar_On, Strings.Overlay_Effect_HideTaskbar_Off);
                break;

            case HotkeyAction.ToggleBlackBackground:
                ToggleEffect(GameEffect.BlackBackground, Strings.Overlay_Effect_BlackBackground_On, Strings.Overlay_Effect_BlackBackground_Off);
                break;
        }
    }

    /// <summary>
    /// Makes the foreground window borderless just once (or puts it back), without adding it to the games. The
    /// watcher does the work on its thread; a sound says whether it worked, like for adding a game.
    /// </summary>
    private void ApplyToForeground()
    {
        if (foreground.Find() is not var (window, program))
        {
            NoProgram();
            return;
        }

        var name = GameNames.GetFriendlyName(program.ExecutablePath) ?? program.ExecutableName;
        gameWindows.ToggleOneOff(window, result =>
        {
            LogOneOff(program.ExecutableName, result);
            var (message, kind) = result switch
            {
                OneOffResult.Added => (Formats.Overlay_OneOffAdded, OverlayKind.Success),
                OneOffResult.Restored => (Formats.Overlay_OneOffRestored, OverlayKind.Success),
                OneOffResult.AlreadyAGame => (Formats.Overlay_AlreadyAdded, OverlayKind.Info),
                OneOffResult.NoFrame => (Formats.Overlay_OneOffNoFrame, OverlayKind.Warning),
                OneOffResult.AccessDenied => (AccessDeniedFormat(Environment.IsPrivilegedProcess), OverlayKind.Warning),
                OneOffResult.Failed => (Formats.Overlay_OneOffFailed, OverlayKind.Warning),
                _ => (Formats.Overlay_OneOffPaused, OverlayKind.Warning),
            };

            // A game's window is handled anyway: no error sound for that
            FinishCommand(Format(message, name), kind);
        });
    }

    /// <summary>
    /// "Probably runs as administrator" only makes sense while this app doesn't; as administrator, a refusal
    /// means the game is protected (e.g. by anti-cheat software).
    /// </summary>
    internal static CompositeFormat AccessDeniedFormat(bool appIsElevated) =>
        appIsElevated ? Formats.Overlay_OneOffAccessDeniedElevated : Formats.Overlay_OneOffAccessDenied;

    /// <summary>Checks every game window right away (also ends a fight pause); the watcher does it on its thread.</summary>
    private void ReapplyNow() => gameWindows.ReapplyNow(result =>
    {
        var (message, kind) = result switch
        {
            ReapplyResult.Done => (Strings.Overlay_Reapplied, OverlayKind.Success),
            ReapplyResult.NothingRunning => (Strings.Overlay_NothingRunning, OverlayKind.Info),
            _ => (Strings.Overlay_ReapplyPaused, OverlayKind.Warning),
        };
        FinishCommand(message, kind);
    });

    /// <summary>Puts the foreground game window back for now, or makes it borderless again (see <see cref="IGameWindowCommands"/>).</summary>
    private void ToggleForegroundGame()
    {
        if (foreground.Find() is not var (window, program))
        {
            NoProgram();
            return;
        }

        var name = GameNames.GetFriendlyName(program.ExecutablePath) ?? program.ExecutableName;
        gameWindows.ToggleForegroundGame(window, result =>
        {
            LogForegroundGame(program.ExecutableName, result);
            var (message, kind) = result switch
            {
                ReleaseResult.Released => (Formats.Overlay_Released, OverlayKind.Success),
                ReleaseResult.Reapplied => (Formats.Overlay_ReleasedUndone, OverlayKind.Success),
                ReleaseResult.NotAGame => (Formats.Overlay_NotAChangedGame, OverlayKind.Warning),
                ReleaseResult.NoFrame => (Formats.Overlay_OneOffNoFrame, OverlayKind.Warning),
                ReleaseResult.AccessDenied => (AccessDeniedFormat(Environment.IsPrivilegedProcess), OverlayKind.Warning),
                ReleaseResult.Failed => (Formats.Overlay_OneOffFailed, OverlayKind.Warning),
                _ => (Formats.Overlay_OneOffPaused, OverlayKind.Warning),
            };
            FinishCommand(Format(message, name), kind);
        });
    }

    /// <summary>Moves the foreground game window to the next display until it is put back or closes.</summary>
    /// <summary>Turns one effect of the foreground game on or off for now; the message says which way it went.</summary>
    private void ToggleEffect(GameEffect effect, string onText, string offText)
    {
        if (foreground.Find() is not var (window, program))
        {
            NoProgram();
            return;
        }

        var name = GameNames.GetFriendlyName(program.ExecutablePath) ?? program.ExecutableName;
        gameWindows.ToggleEffect(window, effect, outcome =>
        {
            var (message, kind) = outcome.Result switch
            {
                EffectToggleResult.Toggled => (string.Format(CultureInfo.CurrentCulture, Formats.Overlay_Effect, name, outcome.IsOn ? onText : offText), OverlayKind.Success),
                EffectToggleResult.NotAGame => (Format(Formats.Overlay_NotAChangedGame, name), OverlayKind.Warning),
                _ => (Format(Formats.Overlay_OneOffPaused, name), OverlayKind.Warning),
            };
            FinishCommand(message, kind);
        });
    }

    private void MoveToDisplay(bool previous)
    {
        if (foreground.Find() is not var (window, program))
        {
            NoProgram();
            return;
        }

        var name = GameNames.GetFriendlyName(program.ExecutablePath) ?? program.ExecutableName;
        Action<nint, Action<MoveDisplayOutcome>> move = previous ? gameWindows.MoveToPreviousDisplay : gameWindows.MoveToNextDisplay;
        move(window, outcome =>
        {
            var (message, kind) = outcome.Result switch
            {
                MoveDisplayResult.Moved => (string.Format(CultureInfo.CurrentCulture, Formats.Overlay_MovedToDisplay, name, outcome.DisplayNumber), OverlayKind.Success),
                MoveDisplayResult.OnlyOneDisplay => (Strings.Overlay_OnlyOneDisplay, OverlayKind.Warning),
                MoveDisplayResult.NotAGame => (Format(Formats.Overlay_NotAChangedGame, name), OverlayKind.Warning),
                _ => (Format(Formats.Overlay_OneOffPaused, name), OverlayKind.Warning),
            };
            FinishCommand(message, kind);
        });
    }

    /// <summary>
    /// Adds the program in the foreground to the games list and saves right away; the watcher then makes it
    /// borderless. There's no window to show the result in, so a sound says whether it worked.
    /// </summary>
    private void AddForegroundGame()
    {
        if (foreground.Find() is not var (_, program))
        {
            NoProgram();
            return;
        }

        // Already a game that takes this program (also a turned-off one: adding it again wouldn't turn it on).
        // A game with the same exe name but other filters (another exe file, window class or title) doesn't count.
        // The "it worked" sound: the game is in the list, which is what the user wanted; the message says the rest.
        var current = settings.Current;
        // The one the watcher applies (most specific of the turned-on games); else any that takes it, turned off ones too
        var existing = GameMatcher.FindBest(current.Games.Where(g => g.Enabled), program.ExecutableName, program.ExecutablePath,
                () => program.WindowTitle, () => program.WindowClassName)
            ?? current.Games.FirstOrDefault(g => GameMatcher.Matches(g, program.ExecutableName, program.ExecutablePath, program.WindowTitle, program.WindowClassName));
        if (existing is not null)
        {
            LogAlreadyAdded(program.ExecutableName);
            PlaySuccess();
            overlay.Show(Format(existing.Enabled ? Formats.Overlay_AlreadyAdded : Formats.Overlay_AlreadyAddedOff,
                existing.DisplayName ?? existing.ExecutableName), OverlayKind.Info);
            return;
        }

        var profile = GameProfile.FromRunningProgram(program, GameNames.GetFriendlyName(program.ExecutablePath));

        icons.Remember(program.ExecutableName, program.ExecutablePath);
        if (!TryUpdate(latest => latest with { Games = [.. latest.Games, profile] }))
        {
            return;
        }

        LogAdded(program.ExecutableName);
        PlaySuccess();

        // Added while paused: it's in the list, but nothing happens to it yet
        overlay.Show(Format(current.IsPaused ? Formats.Overlay_AddedPaused : Formats.Overlay_Added, profile.DisplayName ?? profile.ExecutableName),
            OverlayKind.Success);
    }

    private void NoProgram()
    {
        PlayFailure();
        var message = foreground.LastLookup switch
        {
            ForegroundLookup.AccessDenied => Environment.IsPrivilegedProcess
                ? Strings.Overlay_NoProgramAccessDeniedElevated
                : Strings.Overlay_NoProgramAccessDenied,
            ForegroundLookup.OwnProcess => Strings.Overlay_NoProgramOwn,
            _ => Strings.Overlay_NoProgram,
        };
        overlay.Show(message, OverlayKind.Warning);
    }

    /// <summary>The sound and the message that say whether a command worked: a warning gets the failure sound.</summary>
    private void FinishCommand(string message, OverlayKind kind)
    {
        if (kind == OverlayKind.Warning)
        {
            PlayFailure();
        }
        else
        {
            PlaySuccess();
        }

        overlay.Show(message, kind);
    }

    /// <summary>
    /// Saves for a hotkey. A hotkey is usually pressed in a game: a failed save (settings file locked, refused as
    /// administrator) is told with the failure sound and a message over the game like every other hotkey problem,
    /// not with the error dialog, which would take the focus from the game. Logged with the details.
    /// </summary>
    private bool TryUpdate(Func<AppSettings, AppSettings> change)
    {
        try
        {
            settings.Update(change);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(ex);
            PlayFailure();
            overlay.Show(Strings.Overlay_NotSaved, OverlayKind.Warning);
            return false;
        }
    }

    // The hotkey sounds, unless turned off on the Hotkeys tab. Any thread (command results arrive on the watcher's).
    private void PlaySuccess()
    {
        if (settings.Current.Hotkeys.PlaySounds)
        {
            sounds.Success();
        }
    }

    private void PlayFailure()
    {
        if (settings.Current.Hotkeys.PlaySounds)
        {
            sounds.Failure();
        }
    }

    private static string Format(System.Text.CompositeFormat format, string name) =>
        string.Format(CultureInfo.CurrentCulture, format, name);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey pressed: {Action}")]
    private partial void LogPressed(HotkeyAction action);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey added {Exe} to the games")]
    private partial void LogAdded(string exe);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey: {Exe} is already in the games")]
    private partial void LogAlreadyAdded(string exe);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey: one-off borderless for {Exe} -> {Result}")]
    private partial void LogOneOff(string exe, OneOffResult result);

    [LoggerMessage(Level = LogLevel.Information, Message = "Hotkey: put back / borderless again for {Exe} -> {Result}")]
    private partial void LogForegroundGame(string exe, ReleaseResult result);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Hotkey: the settings could not be saved, nothing changed")]
    private partial void LogSaveFailed(Exception ex);
}
