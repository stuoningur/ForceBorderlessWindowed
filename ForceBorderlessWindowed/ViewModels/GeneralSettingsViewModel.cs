using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>The "General" tab.</summary>
public partial class GeneralSettingsViewModel : ObservableObject
{
    /// <param name="autostart">null while the autostart check is still running, see <see cref="SetAutostart"/>.</param>
    /// <param name="isPortable">
    /// Portable mode: the administrator copy in the Program Files folder doesn't see the portable data folder, so
    /// "with administrator rights" can't be turned on.
    /// </param>
    public GeneralSettingsViewModel(AppSettings settings, AutostartMode? autostart, bool canStartElevated, bool isPortable = false)
    {
        IsPortable = isPortable;
        SelectedLanguage = Languages.FirstOrDefault(l => l.CultureName == settings.Language) ?? Languages[0];
        SelectedTheme = Themes.FirstOrDefault(t => t.Theme == settings.Theme) ?? Themes[0];
        CanStartElevated = canStartElevated;
        if (autostart is { } mode)
        {
            SetAutostart(mode);
        }

        DefaultPlacement = new PlacementEditorViewModel(settings.DefaultPlacement, defaultEditor: null);
        OneOffLockCursor = settings.OneOffLockCursor;
        OneOffHideTaskbar = settings.OneOffHideTaskbar;
        OneOffBlackBackground = settings.OneOffBlackBackground;
    }

    /// <summary>Effects for windows made borderless with the one-off hotkey, see <see cref="AppSettings.OneOffLockCursor"/>.</summary>
    [ObservableProperty]
    public partial bool OneOffLockCursor { get; set; }

    [ObservableProperty]
    public partial bool OneOffHideTaskbar { get; set; }

    [ObservableProperty]
    public partial bool OneOffBlackBackground { get; set; }

    public IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new(null, Strings.Settings_Language_System),
        new("en", "English"),
        new("de", "Deutsch"),
    ];

    [ObservableProperty]
    public partial LanguageOption SelectedLanguage { get; set; }

    public IReadOnlyList<ThemeOption> Themes { get; } =
    [
        new(AppTheme.System, Strings.Settings_Theme_System),
        new(AppTheme.Light, Strings.Settings_Theme_Light),
        new(AppTheme.Dark, Strings.Settings_Theme_Dark),
    ];

    [ObservableProperty]
    public partial ThemeOption SelectedTheme { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Autostart), nameof(CanEditStartAsAdmin), nameof(StartAsAdminDescription))]
    public partial bool StartWithWindows { get; set; }

    /// <summary>Sub-option of <see cref="StartWithWindows"/>; kept when that is unchecked, so re-checking restores it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Autostart), nameof(CanEditStartAsAdmin), nameof(StartAsAdminDescription))]
    public partial bool StartAsAdmin { get; set; }

    /// <summary>
    /// False until the current autostart registration is known (the task check runs in the background).
    /// The checkboxes stay disabled until then, so they can't show or save a wrong state.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditStartAsAdmin), nameof(StartWithWindowsDescription))]
    public partial bool IsAutostartKnown { get; private set; }

    /// <summary>See <see cref="IAutostartService.CanStartElevated"/>.</summary>
    public bool CanStartElevated { get; }

    /// <summary>See the constructor.</summary>
    public bool IsPortable { get; }

    /// <summary>
    /// Only while "start with Windows" is on. Without admin rights, or in portable mode, it can still be turned off
    /// (e.g. set up by an earlier version), just not on.
    /// </summary>
    public bool CanEditStartAsAdmin => IsAutostartKnown && StartWithWindows && ((CanStartElevated && !IsPortable) || StartAsAdmin);

    public string StartWithWindowsDescription =>
        IsAutostartKnown ? Strings.Settings_StartWithWindows_Description : Strings.Settings_Autostart_Loading;

    /// <summary>
    /// What the option does, and while "start with Windows" is off, first why the row is disabled:
    /// the indentation alone doesn't tell that it depends on the row above.
    /// </summary>
    public string StartAsAdminDescription =>
        !CanStartElevated ? Strings.Settings_StartAsAdmin_NotAdmin
        : IsPortable && !StartAsAdmin ? Strings.Settings_StartAsAdmin_Portable
        : StartWithWindows ? Strings.Settings_StartAsAdmin_Hint
        : $"{Strings.Settings_StartAsAdmin_NeedsAutostart} {Strings.Settings_StartAsAdmin_Hint}";

    /// <summary>Shows the actual registration once it is known (when the window opens).</summary>
    public void SetAutostart(AutostartMode mode)
    {
        StartWithWindows = mode != AutostartMode.Off;
        StartAsAdmin = mode == AutostartMode.Elevated;
        IsAutostartKnown = true;
    }

    /// <summary>The two checkboxes combined into what the autostart service understands.</summary>
    public AutostartMode Autostart =>
        !StartWithWindows ? AutostartMode.Off
        : StartAsAdmin ? AutostartMode.Elevated
        : AutostartMode.Normal;

    public PlacementEditorViewModel DefaultPlacement { get; }

    /// <summary>
    /// Language, theme and the default placement as in a fresh install (see <see cref="AppSettings"/>), as edits that
    /// take effect with Save. "Start with Windows" stays: it is a Windows registration, not a preference of this window.
    /// </summary>
    public void ResetToDefaults()
    {
        var defaults = new AppSettings();
        SelectedLanguage = Languages.FirstOrDefault(l => l.CultureName == defaults.Language) ?? Languages[0];
        SelectedTheme = Themes.FirstOrDefault(t => t.Theme == defaults.Theme) ?? Themes[0];
        DefaultPlacement.ResetTo(defaults.DefaultPlacement);
        OneOffLockCursor = defaults.OneOffLockCursor;
        OneOffHideTaskbar = defaults.OneOffHideTaskbar;
        OneOffBlackBackground = defaults.OneOffBlackBackground;
    }

    /// <summary>
    /// Everything on this tab back to what is saved, in place (the theme preview goes back too). "Discard changes".
    /// </summary>
    /// <param name="autostart">The Windows registration as it is now; null while that isn't known yet.</param>
    public void ResetTo(AppSettings saved, AutostartMode? autostart)
    {
        SelectedLanguage = Languages.FirstOrDefault(l => l.CultureName == saved.Language) ?? Languages[0];
        SelectedTheme = Themes.FirstOrDefault(t => t.Theme == saved.Theme) ?? Themes[0];
        OneOffLockCursor = saved.OneOffLockCursor;
        OneOffHideTaskbar = saved.OneOffHideTaskbar;
        OneOffBlackBackground = saved.OneOffBlackBackground;
        DefaultPlacement.ResetTo(saved.DefaultPlacement);
        DefaultPlacement.MarkSaved();
        if (autostart is { } mode)
        {
            SetAutostart(mode);
        }
    }

    /// <summary>About: "Version 0.9.0-beta · © 2026 …", what a bug report needs.</summary>
    public string AboutDescription { get; } =
        $"{string.Format(CultureInfo.CurrentCulture, Formats.Settings_About_Version, AppInfo.DisplayVersion)} · {AppInfo.Copyright}";
}
