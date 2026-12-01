namespace ForceBorderlessWindowed.Services;

/// <summary>What the "re-apply now" hotkey did.</summary>
public enum ReapplyResult
{
    /// <summary>Every game window was checked (and changed where it was needed).</summary>
    Done,

    /// <summary>Not possible: detection is paused.</summary>
    Paused,

    /// <summary>No game window is running: nothing to check.</summary>
    NothingRunning,
}

/// <summary>What the "put the foreground game window back / make it borderless again" hotkey did.</summary>
public enum ReleaseResult
{
    /// <summary>Put back the way it was; stays so until the hotkey is pressed again, Pause, or the window closes.</summary>
    Released,

    /// <summary>Was put back this way: borderless again.</summary>
    Reapplied,

    /// <summary>Not possible: detection is paused.</summary>
    Paused,

    /// <summary>Not a game window that we changed (not a game, or not changed yet).</summary>
    NotAGame,

    /// <summary>Not possible: the window has no frame (fullscreen or its own borderless mode), left as it is.</summary>
    NoFrame,

    /// <summary>Windows refused the change (the program probably runs as administrator).</summary>
    AccessDenied,

    /// <summary>The change failed for another reason; details in the log.</summary>
    Failed,
}

/// <summary>What the "move to the next display" hotkey did.</summary>
public enum MoveDisplayResult
{
    /// <summary>The window goes to the next display with the next check.</summary>
    Moved,

    /// <summary>Not possible: detection is paused.</summary>
    Paused,

    /// <summary>Not a game window that we changed (not a game, or not changed yet).</summary>
    NotAGame,

    /// <summary>Not possible: only one display is connected.</summary>
    OnlyOneDisplay,
}

/// <summary>An effect of a game that a hotkey can turn on or off for now (see <see cref="IGameWindowCommands.ToggleEffect"/>).</summary>
public enum GameEffect
{
    LockCursor,
    HideTaskbar,
    BlackBackground,
}

public enum EffectToggleResult
{
    /// <summary>Turned on or off; <see cref="EffectToggleOutcome.IsOn"/> says which.</summary>
    Toggled,

    /// <summary>Not possible: detection is paused.</summary>
    Paused,

    /// <summary>Not a game window that we changed (not a game, or not changed yet).</summary>
    NotAGame,
}

public readonly record struct EffectToggleOutcome(EffectToggleResult Result, bool IsOn = false);

/// <param name="Result">What happened.</param>
/// <param name="DisplayNumber">With <see cref="MoveDisplayResult.Moved"/>: the number Windows shows for the display it goes to.</param>
public readonly record struct MoveDisplayOutcome(MoveDisplayResult Result, int DisplayNumber = 0);

/// <summary>
/// Commands on the game windows that hotkeys trigger (see <see cref="Models.HotkeyAction"/>). Implemented by the watcher. Any thread; the work happens on the watcher thread, and
/// the callback is called there with the result.
/// </summary>
public interface IGameWindowCommands
{
    /// <summary>
    /// Makes a window borderless just once, without adding its program to the games (see
    /// <see cref="Models.HotkeyAction.ApplyToForeground"/>), or puts it back if it already is one. The work happens on
    /// the watcher thread, and <paramref name="done"/> is called there with the result.
    /// </summary>
    void ToggleOneOff(nint windowHandle, Action<OneOffResult> done);

    /// <summary>Checks every game window right away and starts over after a fight pause.</summary>
    void ReapplyNow(Action<ReapplyResult> done);

    /// <summary>
    /// Puts a game's window back for now, or makes it borderless again if it was put back this way. Not saved: the next
    /// start, Pause, or closing the window ends it.
    /// </summary>
    void ToggleForegroundGame(nint windowHandle, Action<ReleaseResult> done);

    /// <summary>
    /// Puts back the windows of one game of the list (the settings window's "Restore window"), and leaves them alone until
    /// <see cref="ReapplyGame"/>, Pause, or the window closes. Not saved.
    /// </summary>
    void ReleaseGame(Guid gameId, Action<ReleaseResult> done);

    /// <summary>Checks every game window now, also the ones of <paramref name="gameId"/> that were put back with <see cref="ReleaseGame"/>.</summary>
    void ReapplyGame(Guid gameId, Action<ReapplyResult> done);

    /// <summary>Moves a game's window to the next display, until it is put back or closes. Not saved.</summary>
    void MoveToNextDisplay(nint windowHandle, Action<MoveDisplayOutcome> done);

    /// <summary>Like <see cref="MoveToNextDisplay"/>, the other way around.</summary>
    void MoveToPreviousDisplay(nint windowHandle, Action<MoveDisplayOutcome> done);

    /// <summary>
    /// Turns an effect (mouse lock, taskbar hiding, black background) of the foreground game on or off, as long as its
    /// window lives. Not saved; the game's own setting is flipped for this window only.
    /// </summary>
    void ToggleEffect(nint windowHandle, GameEffect effect, Action<EffectToggleOutcome> done);
}

/// <summary>What the "make the window in the foreground borderless" hotkey did.</summary>
public enum OneOffResult
{
    /// <summary>Made borderless (with the default placement) until it closes, Pause, exit, or the hotkey again.</summary>
    Added,

    /// <summary>It was one already: put back the way it was.</summary>
    Restored,

    /// <summary>Not possible: detection is paused.</summary>
    Paused,

    /// <summary>Not possible: the window has no frame (fullscreen or its own borderless mode), or is gone.</summary>
    NoFrame,

    /// <summary>Not needed: a configured game's window, which the watcher handles anyway.</summary>
    AlreadyAGame,

    /// <summary>Windows refused the change or the restore (the program probably runs as administrator).</summary>
    AccessDenied,

    /// <summary>The change or the restore failed for another reason; details in the log.</summary>
    Failed,
}
