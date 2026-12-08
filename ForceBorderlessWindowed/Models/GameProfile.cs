using System.Text.Json.Serialization;

namespace ForceBorderlessWindowed.Models;

public sealed record GameProfile
{
    /// <summary>
    /// Identifies the game while the app runs and in settings.json: several games may share an exe name (see
    /// <see cref="MatchExecutablePath"/> and <see cref="WindowTitleContains"/>), so the name can't. Missing in files
    /// of older versions: SettingsService.Repair gives those games one.
    /// </summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>File name of the game's exe, e.g. "eldenring.exe". Used to match running processes.</summary>
    /// <remarks>
    /// Not "required": the JSON reader would then reject the whole settings file over one entry without it.
    /// Empty instead, and SettingsService.Repair removes such entries.
    /// </remarks>
    public string ExecutableName { get; init; } = "";

    /// <summary>Friendly name shown in the list, taken from the window title when the game is added.</summary>
    public string? DisplayName { get; init; }

    /// <summary>
    /// Full path of the exe, only for showing its icon before the game runs. Never used to match windows (that's
    /// <see cref="ExecutableName"/>), so a game that moved still works. Known when the game was added from the
    /// running programs, with a file dialog or the hotkey; null for games typed in by hand or added by older versions.
    /// </summary>
    public string? ExecutablePath { get; init; }

    /// <summary>
    /// A new game for a running program, as the Add menu and the "add foreground game" hotkey create it.
    /// The name from the exe file first: window titles can contain private things (chat channels, document
    /// names, browser tabs). Only if the file has none, the title.
    /// </summary>
    /// <param name="friendlyName">The name from the exe's version info (GameNames.GetFriendlyName), or null.</param>
    internal static GameProfile FromRunningProgram(RunningProgram program, string? friendlyName) => new()
    {
        ExecutableName = program.ExecutableName,
        DisplayName = friendlyName ?? program.WindowTitle,
        ExecutablePath = program.ExecutablePath,
    };

    /// <summary>
    /// <paramref name="path"/> if it is a full path to the exe called <paramref name="executableName"/>, otherwise null.
    /// Used when saving (the exe name was typed over, so the old path belongs to another program) and when loading
    /// (hand-edited settings). Static, so the JSON serializer doesn't write it into settings.json.
    /// </summary>
    public static string? PathIfItMatches(string? path, string executableName) =>
        !string.IsNullOrWhiteSpace(path)
        && System.IO.Path.IsPathFullyQualified(path)
        && string.Equals(System.IO.Path.GetFileName(path), executableName.Trim(), StringComparison.OrdinalIgnoreCase)
            ? path
            : null;

    /// <summary>
    /// Only the program at <see cref="ExecutablePath"/>, not every program with that exe name. Ignored without a path
    /// (games typed in by hand), see GameMatcher.RequiredPath.
    /// </summary>
    public bool MatchExecutablePath { get; init; }

    /// <summary>
    /// Only windows whose title contains this text (case-insensitive); null = any window of the program. For programs
    /// that share one exe, such as Java games (javaw.exe).
    /// </summary>
    public string? WindowTitleContains { get; init; }

    /// <summary>
    /// Only windows of exactly this window class (case-insensitive), e.g. "UnityWndClass"; null = any class. The class
    /// is a name the game's code gives its window: unlike the title it doesn't change while the game runs or with the
    /// language. Useful for programs that share an exe, and for games with a launcher or splash window next to the
    /// real one. Missing in files of older versions, which then match as before.
    /// </summary>
    public string? WindowClassName { get; init; }

    /// <summary>
    /// Windows whose title contains any of these texts (separated by ";", case-insensitive) are not this game's: a
    /// launcher, a crash reporter or a splash screen that shares the exe with the game. null = no exclusion.
    /// </summary>
    public string? WindowTitleExcludes { get; init; }

    /// <summary>Windows of exactly one of these window classes (separated by ";") are not this game's; null = none.</summary>
    public string? WindowClassExcludes { get; init; }

    /// <summary>
    /// Handle every window this game takes, not only the largest one of each process: games with several clients or
    /// viewports in one process. Off by default: a launcher or a splash screen next to the game's window is left alone.
    /// </summary>
    public bool ApplyToAllWindows { get; init; }

    [JsonIgnore]
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// How <see cref="Enabled"/> is stored. The source-generated JSON reader sets every init property, using the
    /// type's default for keys missing in the file: a plain bool would turn a missing "enabled" into false and
    /// silently disable the game. Missing or null means the default (true) instead; false stays false.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("enabled")]
    internal bool? EnabledForJson
    {
        get => Enabled;
        init => Enabled = value ?? true;
    }

    /// <summary>Confine the mouse to the game window while the game is in the foreground.</summary>
    public bool LockCursor { get; init; }

    /// <summary>Hide the taskbar on the game's display while the game is in the foreground.</summary>
    public bool HideTaskbar { get; init; }

    /// <summary>Cover the rest of the game's display in black while the game is in the foreground.</summary>
    public bool BlackBackground { get; init; }

    /// <summary>Keep the display (and the PC) awake while the game is in the foreground: for games played with a gamepad.</summary>
    public bool PreventDisplaySleep { get; init; }

    /// <summary>How dark the black background is, in percent (<see cref="MinBackdropOpacity"/> to 100). 100 = solid black.</summary>
    /// <remarks>
    /// A missing key (settings of older versions) is read as 0 by the JSON reader, like a missing bool as false (see
    /// <see cref="EnabledForJson"/>): 0 is no valid value, so it means the default, solid black.
    /// </remarks>
    public int BackdropOpacityPercent
    {
        get;
        init => field = value == 0 ? 100 : Math.Clamp(value, MinBackdropOpacity, 100);
    } = 100;

    public const int MinBackdropOpacity = 30;

    /// <summary>
    /// The black background covers all displays instead of only the game's: the others are darkened (or blacked out), to spare
    /// an OLED or to keep the eye on the game. Only with <see cref="BlackBackground"/>.
    /// </summary>
    public bool DimOtherDisplays { get; init; }

    /// <summary>
    /// Take the classic menu bar (File, Edit...) off the window while it is borderless, and put it back with the window:
    /// for emulators and older programs that keep one. If the app is closed unexpectedly, the menu is put back at the next start
    /// (the recovery file keeps it), as long as the program is still running.
    /// </summary>
    public bool HideMenuBar { get; init; }

    /// <summary>
    /// Give the window the popup style (no title bar by its nature) on top of removing the frame: for older games and
    /// programs that keep a border artifact otherwise. Taken back with the window.
    /// </summary>
    public bool ForcePopup { get; init; }

    /// <summary>
    /// Mute the game's audio (its entry in the Windows volume mixer) while it is not the window in the foreground, and give it
    /// back when it is. Always given back on pause, exit and, after a crash, at the next start.
    /// </summary>
    public bool MuteInBackground { get; init; }

    /// <summary>
    /// Keep the window above all others (and the taskbar, which stays visible) while it is borderless. Taken back when
    /// the window is put back.
    /// </summary>
    public bool AlwaysOnTop { get; init; }

    /// <summary>
    /// Seconds to wait after a window of the game first shows up before it is changed (0 to 30). Some games miscalculate
    /// their screen size when their window is restyled while they are still starting.
    /// </summary>
    public int StartupDelaySeconds { get; init; }

    public const int MaxStartupDelaySeconds = 30;

    /// <summary>null = use <see cref="AppSettings.DefaultPlacement"/>.</summary>
    public PlacementSettings? Placement { get; init; }
}
