using System.Text.Json.Serialization;
using System.Windows.Input;

namespace ForceBorderlessWindowed.Models;

/// <summary>What a hotkey does. Global ones work in any program, the others only in the settings window.</summary>
public enum HotkeyAction
{
    TogglePause,
    AddForegroundGame,
    Save,
    RemoveGame,

    /// <summary>Makes the window in the foreground borderless just once, without adding it to the games.</summary>
    ApplyToForeground,

    /// <summary>Checks every game window right away and starts over after a fight pause, instead of waiting for the next check.</summary>
    ReapplyNow,

    /// <summary>Puts the foreground game's window back for now, or makes it borderless again if it was put back this way.</summary>
    ToggleForegroundGame,

    /// <summary>Moves the foreground game's window to the next display, for this session only (nothing is saved).</summary>
    MoveToNextDisplay,

    /// <summary>Moves the foreground game's window to the previous display (the other way around), for this session only.</summary>
    MoveToPreviousDisplay,

    /// <summary>Opens the settings window.</summary>
    OpenSettings,

    /// <summary>Turns the mouse lock of the foreground game on or off for now, e.g. to reach another monitor. Nothing is saved.</summary>
    ToggleLockCursor,

    /// <summary>Hides or shows the taskbar for the foreground game for now. Nothing is saved.</summary>
    ToggleHideTaskbar,

    /// <summary>Turns the black background of the foreground game on or off for now. Nothing is saved.</summary>
    ToggleBlackBackground,
}

/// <summary>A key combination such as Ctrl+Alt+P. Stored as e.g. { "modifiers": "Control, Alt", "key": "P" }.</summary>
public sealed record Hotkey(ModifierKeys Modifiers, Key Key);

public sealed record HotkeySettings
{
    public static readonly Hotkey DefaultSave = new(ModifierKeys.Control, Key.S);
    public static readonly Hotkey DefaultRemoveGame = new(ModifierKeys.None, Key.Delete);

    // Global hotkeys are off unless the user sets them: any combination could clash with a game's own keys.
    // null = off.

    public Hotkey? TogglePause { get; init; }

    public Hotkey? AddForegroundGame { get; init; }

    public Hotkey? ApplyToForeground { get; init; }

    public Hotkey? ReapplyNow { get; init; }

    public Hotkey? ToggleForegroundGame { get; init; }

    public Hotkey? MoveToNextDisplay { get; init; }

    public Hotkey? MoveToPreviousDisplay { get; init; }

    public Hotkey? OpenSettings { get; init; }

    public Hotkey? ToggleLockCursor { get; init; }

    public Hotkey? ToggleHideTaskbar { get; init; }

    public Hotkey? ToggleBlackBackground { get; init; }

    // Settings window shortcuts can't be turned off, only changed. Same null handling as in AppSettings:
    // a missing key in an older settings.json must give the default, not null.

    public Hotkey Save { get; init => field = value ?? DefaultSave; } = DefaultSave;

    public Hotkey RemoveGame { get; init => field = value ?? DefaultRemoveGame; } = DefaultRemoveGame;

    /// <summary>A sound when a global hotkey was pressed: "it worked" or "not possible" (see HotkeySounds). On by default.</summary>
    [JsonIgnore]
    public bool PlaySounds { get; init; } = true;

    /// <summary>How <see cref="PlaySounds"/> is stored: missing or null means on, like <see cref="ShowMessagesForJson"/>.</summary>
    [JsonInclude]
    [JsonPropertyName("playSounds")]
    internal bool? PlaySoundsForJson
    {
        get => PlaySounds;
        init => PlaySounds = value ?? true;
    }

    /// <summary>A short message over the game when a global hotkey was pressed (see IGameOverlay). On by default.</summary>
    [JsonIgnore]
    public bool ShowMessages { get; init; } = true;

    /// <summary>
    /// How <see cref="ShowMessages"/> is stored: missing (older settings) or null means the default, on. A plain bool
    /// would read a missing key as false, see GameProfile.EnabledForJson.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("showMessages")]
    internal bool? ShowMessagesForJson
    {
        get => ShowMessages;
        init => ShowMessages = value ?? true;
    }

    public static bool IsGlobal(HotkeyAction action) =>
        action is not (HotkeyAction.Save or HotkeyAction.RemoveGame);

    public static Hotkey? GetDefault(HotkeyAction action) => action switch
    {
        HotkeyAction.Save => DefaultSave,
        HotkeyAction.RemoveGame => DefaultRemoveGame,
        _ => null,
    };

    public Hotkey? Get(HotkeyAction action) => action switch
    {
        HotkeyAction.TogglePause => TogglePause,
        HotkeyAction.AddForegroundGame => AddForegroundGame,
        HotkeyAction.ApplyToForeground => ApplyToForeground,
        HotkeyAction.ReapplyNow => ReapplyNow,
        HotkeyAction.ToggleForegroundGame => ToggleForegroundGame,
        HotkeyAction.MoveToNextDisplay => MoveToNextDisplay,
        HotkeyAction.MoveToPreviousDisplay => MoveToPreviousDisplay,
        HotkeyAction.OpenSettings => OpenSettings,
        HotkeyAction.ToggleLockCursor => ToggleLockCursor,
        HotkeyAction.ToggleHideTaskbar => ToggleHideTaskbar,
        HotkeyAction.ToggleBlackBackground => ToggleBlackBackground,
        HotkeyAction.Save => Save,
        _ => RemoveGame,
    };

    /// <summary>A copy with one hotkey changed. null for Save/RemoveGame means their default.</summary>
    public HotkeySettings With(HotkeyAction action, Hotkey? hotkey) => action switch
    {
        HotkeyAction.TogglePause => this with { TogglePause = hotkey },
        HotkeyAction.AddForegroundGame => this with { AddForegroundGame = hotkey },
        HotkeyAction.ApplyToForeground => this with { ApplyToForeground = hotkey },
        HotkeyAction.ReapplyNow => this with { ReapplyNow = hotkey },
        HotkeyAction.ToggleForegroundGame => this with { ToggleForegroundGame = hotkey },
        HotkeyAction.MoveToNextDisplay => this with { MoveToNextDisplay = hotkey },
        HotkeyAction.MoveToPreviousDisplay => this with { MoveToPreviousDisplay = hotkey },
        HotkeyAction.OpenSettings => this with { OpenSettings = hotkey },
        HotkeyAction.ToggleLockCursor => this with { ToggleLockCursor = hotkey },
        HotkeyAction.ToggleHideTaskbar => this with { ToggleHideTaskbar = hotkey },
        HotkeyAction.ToggleBlackBackground => this with { ToggleBlackBackground = hotkey },
        HotkeyAction.Save => this with { Save = hotkey ?? DefaultSave },
        _ => this with { RemoveGame = hotkey ?? DefaultRemoveGame },
    };
}
