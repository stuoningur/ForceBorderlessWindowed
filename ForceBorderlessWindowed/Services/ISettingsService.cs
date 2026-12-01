using ForceBorderlessWindowed.Models;

namespace ForceBorderlessWindowed.Services;

/// <summary>settings.json existed but couldn't be read at startup, so the defaults are used.</summary>
/// <param name="BackupFileName">
/// The copy of the unreadable file in the settings folder (e.g. "settings.broken-20261124-084100.json"),
/// or null if the copy failed too: the next save then replaces the old file for good.
/// </param>
public sealed record SettingsLoadProblem(string? BackupFileName);

public interface ISettingsService
{
    AppSettings Current { get; }

    /// <summary>Set if settings.json couldn't be read at startup; null if it was fine or didn't exist yet.</summary>
    SettingsLoadProblem? LoadProblem { get; }

    /// <summary>The language that was applied at startup. Changes only after a restart.</summary>
    string? ActiveLanguage { get; }

    /// <summary>Folder that holds settings.json. May not exist yet before the first save.</summary>
    string SettingsFolder { get; }

    void Save(AppSettings settings);

    /// <summary>
    /// The settings with everything the app wouldn't have saved put right (see the repairs when settings.json is loaded):
    /// for settings that come from somewhere else, such as imported games. Nothing is saved.
    /// </summary>
    AppSettings Sanitize(AppSettings settings) => settings;

    /// <summary>
    /// Changes the saved settings as one step: <paramref name="change"/> gets the settings that are current at that very
    /// moment and its result is saved, with no other save in between. For the small changes (pause, one game's
    /// "enabled", a game added by hotkey): they never overwrite what another save has changed meanwhile.
    /// Raises <see cref="SettingsChanged"/> like <see cref="Save"/>.
    /// </summary>
    void Update(Func<AppSettings, AppSettings> change);

    /// <summary>
    /// Raised after every <see cref="Save"/>, on the thread that saved (normally the UI thread).
    /// <see cref="Current"/> already holds the new settings at that point.
    /// </summary>
    event EventHandler? SettingsChanged;
}