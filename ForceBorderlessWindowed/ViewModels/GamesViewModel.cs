using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>A running program as the "Add a game" dialog lists it.</summary>
/// <param name="UsedBy">The game in the list that takes its window (see GameMatcher), or null: it can be added.</param>
/// <param name="DisplayLabel">The display its window is on, e.g. "Display 2: DELL U2723QE"; null with only one display.</param>
public sealed record RunningProgramItem(RunningProgram Program, string? UsedBy, ImageSource? Icon, string? DisplayLabel)
{
    public bool IsAlreadyAdded => UsedBy is not null;

    /// <summary>Second line: the exe name, its window class (tells two windows of one exe apart), the display if there are several.</summary>
    public string Details => string.Join(" · ", new[] { Program.ExecutableName, Program.WindowClassName, DisplayLabel }
        .Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>"Already added: Elden Ring", or null.</summary>
    public string? UsedByText => UsedBy is null ? null : string.Format(CultureInfo.CurrentCulture, Formats.Games_Add_UsedBy, UsedBy);

    /// <summary>What a screen reader says for the entry: everything the row shows.</summary>
    public string AccessibleName => string.Join(", ", new[] { Program.WindowTitle, Details, UsedByText }.Where(s => s is not null));
}

/// <summary>Which games the list shows, next to the search text.</summary>
public enum GameListFilter
{
    All,
    Running,
    Enabled,

    /// <summary>The window status needs a look (a warning or an error), or the exe name can't be saved.</summary>
    Problems,
}

/// <summary>An entry in the list filter ComboBox. ToString is what screen readers announce.</summary>
public sealed record GameListFilterOption(GameListFilter Filter, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>The "Games" tab: list of game profiles plus the selected one in the detail view.</summary>
public partial class GamesViewModel : ObservableObject
{
    private readonly IGameIconService _icons;
    private readonly PlacementEditorViewModel _defaultPlacement;
    private MonitorBounds? _monitor;
    private IReadOnlyList<DisplayInfo> _displays = [];
    private readonly IGameStatusProvider _statusProvider;
    private readonly IScreenPreview? _screenPreview;
    private readonly Func<GameProfile, RunningGameWindow?>? _runningGame;
    private readonly RunningProgramsReader _reader;
    private IReadOnlyList<RunningProgram> _runningPrograms = [];
    private IReadOnlyList<RunningProgram> _gameWindows = [];
    private IReadOnlyDictionary<Guid, GameWindowStatus> _statuses = new Dictionary<Guid, GameWindowStatus>();

    /// <param name="defaultPlacement">The editor of the global default, shown under each game's "Use default".</param>
    public GamesViewModel(
        IEnumerable<GameProfile> profiles,
        PlacementEditorViewModel defaultPlacement,
        IProcessDiscoveryService discovery,
        IGameStatusProvider statusProvider,
        IGameIconService icons,
        IScreenPreview? screenPreview = null,
        Func<GameProfile, RunningGameWindow?>? runningGame = null,
        Func<nint, MonitorBounds>? windowMonitor = null)
    {
        _reader = new RunningProgramsReader(discovery, icons, runningGame, windowMonitor);
        _screenPreview = screenPreview;
        _runningGame = runningGame;
        _statusProvider = statusProvider;
        _icons = icons;
        _defaultPlacement = defaultPlacement;
        RunningPrograms = [];

        _filterOption = FilterOptions[0];
        _view = System.Windows.Data.CollectionViewSource.GetDefaultView(Profiles);
        _view.Filter = item => item is GameProfileViewModel profile && PassesFilter(profile);

        foreach (var profile in profiles)
        {
            AddProfile(new GameProfileViewModel(profile, defaultPlacement));
        }

        UpdateValidation();
        Profiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(NoMatches));
            RemoveAllCommand.NotifyCanExecuteChanged();
            OnChanged();
        };
        SelectedProfile = Profiles.FirstOrDefault();
    }

    /// <summary>Raised on every edit that changes what would be saved (list or any field of any game).</summary>
    public event EventHandler? Changed;

    public ObservableCollection<GameProfileViewModel> Profiles { get; } = [];

    // ---- search and filter: the list's own view hides games, the games themselves stay (and are saved) ----

    private readonly System.ComponentModel.ICollectionView _view;
    private GameListFilterOption _filterOption;

    public IReadOnlyList<GameListFilterOption> FilterOptions { get; } =
    [
        new(GameListFilter.All, Strings.Games_Filter_All),
        new(GameListFilter.Running, Strings.Games_Filter_Running),
        new(GameListFilter.Enabled, Strings.Games_Filter_Enabled),
        new(GameListFilter.Problems, Strings.Games_Filter_Problems),
    ];

    public GameListFilterOption SelectedFilter
    {
        get => _filterOption;
        set
        {
            if (SetProperty(ref _filterOption, value))
            {
                RefreshFilter();
            }
        }
    }

    /// <summary>Matched against the name and the exe name, case-insensitive; empty = every game.</summary>
    [ObservableProperty]
    public partial string FilterText { get; set; } = "";

    partial void OnFilterTextChanged(string value) => RefreshFilter();

    /// <summary>Search or filter is set: the list may hide games, which the list says.</summary>
    public bool IsFiltering => FilterText.Trim().Length > 0 || _filterOption.Filter != GameListFilter.All;

    /// <summary>Games exist, but none passes the search and filter: shown instead of a list that looks empty.</summary>
    public bool NoMatches => Profiles.Count > 0 && IsFiltering && !_view.Cast<object>().Any();

    /// <summary>
    /// The selected game always stays in the list: it is being edited, and a game that vanishes under the cursor
    /// (renamed, turned off) would take the details with it.
    /// </summary>
    private bool PassesFilter(GameProfileViewModel profile)
    {
        if (profile == SelectedProfile || !IsFiltering)
        {
            return true;
        }

        var text = FilterText.Trim();
        if (text.Length > 0
            && !profile.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase)
            && !profile.ExecutableName.Contains(text, StringComparison.CurrentCultureIgnoreCase))
        {
            return false;
        }

        return _filterOption.Filter switch
        {
            GameListFilter.Running => profile.IsRunning,
            GameListFilter.Enabled => profile.Enabled,
            GameListFilter.Problems => profile.HasProblem || profile.ExecutableError is not null,
            _ => true,
        };
    }

    private void RefreshFilter()
    {
        _view.Refresh();
        OnPropertyChanged(nameof(IsFiltering));
        OnPropertyChanged(nameof(NoMatches));
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial GameProfileViewModel? SelectedProfile { get; set; }

    partial void OnSelectedProfileChanged(GameProfileViewModel? value)
    {
        OnPropertyChanged(nameof(ToggleEnabledText));
        ToggleEnabledCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        ResetPlacementCommand.NotifyCanExecuteChanged();

        // The one that was selected may not pass the filter (anymore): it only stayed because it was selected
        if (IsFiltering)
        {
            RefreshFilter();
        }
    }

    /// <summary>No games yet: the details area shows the "add your first game" page instead.</summary>
    public bool IsEmpty => Profiles.Count == 0;

    /// <summary>Running programs from the last refresh, for the "Add a game" dialog.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<RunningProgramItem> RunningPrograms { get; private set; }

    /// <summary>
    /// Why the games can't be saved right now, naming the affected game(s), or null if everything is fine.
    /// Shown below the list, because the game with the problem may not be the selected one.
    /// </summary>
    public string? ValidationMessage => GamesValidator.BannerMessage(_exeNameChecks);   // the same results as the fields

    public bool HasValidationMessage => ValidationMessage is not null;

    /// <summary>
    /// Games just added with "Enter manually": their empty exe field isn't shown as an error yet. Starting with a
    /// red field and a banner for something the user hasn't had a chance to type is just noise. Shown once they
    /// type into it (and clear it again), or when they try to save.
    /// </summary>
    private readonly HashSet<GameProfileViewModel> _quietUntilSave = [];

    /// <summary>Save was attempted: every problem is shown now, also the quiet ones.</summary>
    public void ShowAllErrors()
    {
        if (_quietUntilSave.Count > 0)
        {
            _quietUntilSave.Clear();
            RefreshValidation();
        }
    }

    /// <summary>
    /// Called before saving: an exe name typed without extension ("eldenring") gets ".exe", and trailing dots and
    /// spaces go ("eldenring.exe."): the watcher compares with the file names of running programs, and Windows never
    /// has those at the end. Otherwise the name would be saved and never match anything. Changes the field, so the
    /// user sees what was saved.
    /// </summary>
    public void CompleteExecutableNames()
    {
        foreach (var profile in Profiles)
        {
            // Nothing to complete if it can't be saved anyway: the field says why
            if (ExecutableNames.ToSavedName(profile.ExecutableName) is { } exe && exe != profile.ExecutableName.Trim())
            {
                profile.ExecutableName = exe;
            }
        }
    }

    /// <summary>The result for each game's exe name, in list order; set by <see cref="UpdateValidation"/>.</summary>
    private IReadOnlyList<ExeNameCheck> _exeNameChecks = [];

    /// <summary>The first field in the list order that can't be saved, or null if all are fine.</summary>
    public InputErrorLocation? FindFirstInputError()
    {
        foreach (var profile in Profiles)
        {
            // Also an empty exe name that isn't shown as an error yet (see _quietUntilSave)
            if (profile.ExecutableError is not null || string.IsNullOrWhiteSpace(profile.ExecutableName))
            {
                return new InputErrorLocation(SettingsTab.Games, profile, SettingsField.ExecutableName);
            }

            if (profile.Placement.FirstInvalidField is { } field)
            {
                return new InputErrorLocation(SettingsTab.Games, profile, field);
            }

            // Saved as 0 otherwise, whatever was typed
            if (profile.StartupDelayError is not null)
            {
                return new InputErrorLocation(SettingsTab.Games, profile, SettingsField.StartupDelay);
            }
        }

        return null;
    }

    public IReadOnlyList<GameProfile> ToProfiles() => [.. Profiles.Select(p => p.ToProfile())];

    /// <summary>See <see cref="PlacementEditorViewModel.SetDisplays"/>; remembered for games added later.</summary>
    public void SetDisplays(IReadOnlyList<DisplayInfo> displays, MonitorBounds windowMonitor)
    {
        _displays = displays;
        _monitor = windowMonitor;
        foreach (var profile in Profiles)
        {
            profile.Placement.SetDisplays(displays, windowMonitor);
        }
    }

    /// <summary>The refresh in progress, if any; further calls wait for it instead of starting another one.</summary>
    private Task? _refreshing;

    /// <summary>
    /// Re-reads the running programs: updates the status markers, icons and the "Add" menu.
    /// The slow part (asking every process for its exe, reading icons from the files) runs on a background
    /// thread, so the window stays responsive even if a file is on a sleeping disk.
    /// </summary>
    public async Task RefreshRunningAsync()
    {
        if (_refreshing is { } running)
        {
            await running;
            return;
        }

        _refreshing = RefreshRunningCoreAsync();
        try
        {
            await _refreshing;
        }
        finally
        {
            _refreshing = null;
        }
    }

    private async Task RefreshRunningCoreAsync()
    {
        // Read on the UI thread, used on the background thread
        var configured = Profiles.Select(p => p.ExecutableName.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        // For the games that may run (seen by the running list or the watcher last time): which monitor their window
        // is on, for "the display the game is on" in their placement (see PlacementEditorViewModel.GameMonitor)
        var monitorCandidates = _runningGame is null ? [] : Profiles
            .Where(p => !string.IsNullOrWhiteSpace(p.ExecutableName))
            .Select(p => (p.Id, Settings: p.ToProfile() with { Enabled = true }, WasRunning: p.IsRunning))
            .ToList();
        var savedPaths = Profiles
            .Where(p => p.Icon is null && GameProfile.PathIfItMatches(p.ExecutablePath, p.ExecutableName) is not null)
            .Select(p => (Exe: p.ExecutableName.Trim(), Path: p.ExecutablePath!))
            .ToList();

        var displays = _displays;
        var snapshot = await Task.Run(() => _reader.Read(configured, monitorCandidates, savedPaths, displays));
        var (programs, icons, gameMonitors, programMonitors, gameWindows) = snapshot;

        // Back on the UI thread
        _runningPrograms = programs;
        _gameWindows = gameWindows;

        // Refreshed together with the running markers (every 3 s while the window is open)
        _statuses = _statusProvider.GetStatuses();

        foreach (var profile in Profiles)
        {
            UpdateIsRunning(profile);
            profile.Icon ??= _icons.GetIcon(profile.ExecutableName, profile.ExecutablePath);
            profile.Placement.GameMonitor = profile.IsRunning && gameMonitors.TryGetValue(profile.Id, out var monitor) ? monitor : null;
        }

        UpdateMatchConflicts();

        var games = Profiles.Select(p => p.ToProfile()).ToList();
        IReadOnlyList<RunningProgramItem> items = [.. programs.Select((p, i) => new RunningProgramItem(
            p, UsedBy(games, p), icons[i], DisplayLabel(displays, programMonitors[i])))];

        // Only replace the list when something changed, so its bindings aren't rebuilt every 3 s
        if (!items.SequenceEqual(RunningPrograms))
        {
            RunningPrograms = items;
        }
    }

    private static string? DisplayLabel(IReadOnlyList<DisplayInfo> displays, MonitorBounds? monitor) =>
        monitor is { } bounds && displays.FirstOrDefault(d => d.Bounds == bounds) is { } display
            ? string.Format(CultureInfo.CurrentCulture, Formats.Games_Add_OnDisplay, display.Number, display.Name)
            : null;

    /// <summary>
    /// The game in the list (as edited, also a turned-off one) that takes this program's window, by the same rule as
    /// the watcher: its title, or null. Adding the program again would only make a duplicate.
    /// </summary>
    private string? UsedBy(List<GameProfile> games, RunningProgram program) =>
        GameMatcher.FindBest(games.Where(g => !string.IsNullOrWhiteSpace(g.ExecutableName)),
            program.ExecutableName, program.ExecutablePath, () => program.WindowTitle, () => program.WindowClassName) is { } game
            ? Profiles.First(p => p.Id == game.Id).Title
            : null;

    [RelayCommand(CanExecute = nameof(CanAddRunning))]
    private void AddRunning(RunningProgramItem? item)
    {
        if (item is null)
        {
            return;
        }

        var friendlyName = GameNames.GetFriendlyName(item.Program.ExecutablePath);
        var model = GameProfile.FromRunningProgram(item.Program, friendlyName);

        // A program that a game in the list takes already (a launcher, an emulator, java): another game for this window,
        // told apart by its window class, or else its title. Otherwise it would only be a duplicate of the first one.
        if (IsConfigured(item.Program))
        {
            model = !string.IsNullOrWhiteSpace(item.Program.WindowClassName)
                ? model with { WindowClassName = item.Program.WindowClassName }
                : model with { WindowTitleContains = item.Program.WindowTitle };
        }

        var profile = new GameProfileViewModel(model, _defaultPlacement);
        _icons.Remember(item.Program.ExecutableName, item.Program.ExecutablePath);
        AddProfile(profile);
        SelectedProfile = profile;
    }

    private static bool CanAddRunning(RunningProgramItem? item) => item is not null;

    // ---- the list's context menu: acts on the selected game (a right click selects it first) ----

    /// <summary>"Turn off" or "Turn on", for the selected game.</summary>
    public string ToggleEnabledText => SelectedProfile is { Enabled: false } ? Strings.Games_Menu_TurnOn : Strings.Games_Menu_TurnOff;

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void ToggleEnabled()
    {
        if (SelectedProfile is { } profile)
        {
            profile.Enabled = !profile.Enabled;
            OnPropertyChanged(nameof(ToggleEnabledText));
        }
    }

    /// <summary>A copy with its own id, right below the original: for the same program with another window class or title.</summary>
    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Duplicate()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        var copy = new GameProfileViewModel(profile.ToProfile() with { Id = Guid.NewGuid() }, _defaultPlacement);
        copy.Icon = profile.Icon;
        AddProfile(copy);
        SelectedProfile = copy;
    }

    /// <summary>The game's own placement goes, "Use default" applies again (applied with Save, like any edit).</summary>
    [RelayCommand(CanExecute = nameof(CanResetPlacement))]
    private void ResetPlacement()
    {
        if (SelectedProfile is { } profile)
        {
            profile.Placement.Choice = PlacementChoice.UseDefault;
        }
    }

    private bool CanResetPlacement() => SelectedProfile is { Placement.CanUseDefault: true };

    /// <summary>
    /// The list back to these games (as saved), in place: every edit, addition and removal since is gone. The selected game
    /// stays selected if it still exists. "Discard changes".
    /// </summary>
    public void ResetTo(IReadOnlyList<GameProfile> saved)
    {
        var selectedId = SelectedProfile?.Id;
        SelectedProfile = null;
        foreach (var profile in Profiles.ToList())
        {
            RemoveProfile(profile);
        }

        _quietUntilSave.Clear();
        foreach (var game in saved)
        {
            AddProfile(new GameProfileViewModel(game, _defaultPlacement));
        }

        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == selectedId) ?? Profiles.FirstOrDefault();
        RefreshValidation();
    }

    /// <summary>What <see cref="ImportGames"/> did.</summary>
    public readonly record struct ImportResult(int Added, int Replaced, int Skipped);

    /// <summary>The games in <paramref name="games"/> that take the same windows as a game in the list (same program and filters).</summary>
    public int CountConflicts(IEnumerable<GameProfile> games)
    {
        var keys = Profiles.Select(p => GameMatcher.Key(p.ToProfile())).ToHashSet();
        return games.Count(g => keys.Contains(GameMatcher.Key(g)));
    }

    /// <summary>
    /// Takes games from a file into the list (applied with Save, like any edit). A game that takes the same windows as one
    /// in the list replaces it, or is skipped: two with the same program and filters can't both be used.
    /// </summary>
    public ImportResult ImportGames(IEnumerable<GameProfile> games, bool replaceExisting)
    {
        int added = 0, replaced = 0, skipped = 0;
        GameProfileViewModel? last = null;

        foreach (var game in games)
        {
            var key = GameMatcher.Key(game);
            var existing = Profiles.FirstOrDefault(p => GameMatcher.Key(p.ToProfile()) == key);
            if (existing is not null && !replaceExisting)
            {
                skipped++;
                continue;
            }

            if (existing is not null)
            {
                RemoveProfile(existing);
                replaced++;
            }
            else
            {
                added++;
            }

            // Its own id: the one in the file may be a game of this list (an export of this very list), or of another PC's
            var profile = new GameProfileViewModel(game with { Id = Guid.NewGuid() }, _defaultPlacement);
            AddProfile(profile);
            last = profile;
        }

        if (last is not null)
        {
            SelectedProfile = last;
        }

        return new ImportResult(added, replaced, skipped);
    }

    [RelayCommand]
    private void AddManually()
    {
        var profile = new GameProfileViewModel(new GameProfile { ExecutableName = "" }, _defaultPlacement);
        _quietUntilSave.Add(profile);   // before adding: adding runs the validation
        AddProfile(profile);
        SelectedProfile = profile;
    }

    /// <summary>"Choose program file…" in the Add menu. The file dialog itself is shown by the view.</summary>
    public void AddFromFile(string path)
    {
        var executableName = Path.GetFileName(path);

        // Already in the list: just go there instead of creating a duplicate. A game that only takes certain window
        // titles doesn't count: the file says nothing about titles, so this adds one for the program's other windows.
        if (Profiles.FirstOrDefault(p => p.Matches(new RunningProgram(0, executableName, "", path))) is { } existing)
        {
            SelectedProfile = existing;
            return;
        }

        var profile = new GameProfileViewModel(new GameProfile
        {
            ExecutableName = executableName,
            DisplayName = GameNames.GetFriendlyName(path),
            ExecutablePath = path,
        }, _defaultPlacement);
        _icons.Remember(executableName, path);
        AddProfile(profile);
        SelectedProfile = profile;
    }

    /// <summary>
    /// A game that was saved outside this window (the "add the game in the foreground" hotkey) while it is open.
    /// Added to the list so a Save here doesn't drop it again; unsaved edits and the selection stay as they are.
    /// </summary>
    public void AddSavedProfile(GameProfile profile)
    {
        if (Profiles.All(p => p.Id != profile.Id))
        {
            AddProfile(new GameProfileViewModel(profile, _defaultPlacement));
        }
    }

    /// <summary>A game was turned on or off outside this window (tray menu): the same here, other edits stay.</summary>
    public void ApplySavedEnabled(Guid id, bool enabled)
    {
        if (Profiles.FirstOrDefault(p => p.Id == id) is { } profile)
        {
            profile.Enabled = enabled;
        }
    }

    /// <summary>"Browse…" next to the exe name of a game. The file dialog itself is shown by the view.</summary>
    public void SetExecutableFromFile(GameProfileViewModel profile, string path)
    {
        var executableName = Path.GetFileName(path);
        _icons.Remember(executableName, path);
        profile.ExecutableName = executableName;   // also updates the running state, see OnProfileChanged
        profile.ExecutablePath = path;             // and this the icon, also when the file name stays the same

        if (string.IsNullOrWhiteSpace(profile.DisplayName))
        {
            profile.DisplayName = GameNames.GetFriendlyName(path);
        }
    }

    [RelayCommand(CanExecute = nameof(CanRemove))]
    private void Remove()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        var index = Profiles.IndexOf(profile);
        RemoveProfile(profile);

        // Select the neighbor, so you can keep removing without clicking into the list again
        SelectedProfile = Profiles.Count == 0 ? null : Profiles[Math.Min(index, Profiles.Count - 1)];
    }

    private bool CanRemove() => SelectedProfile is not null;

    /// <summary>Empties the list; like Remove, it takes effect with Save. The view asks first.</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveAll))]
    private void RemoveAll()
    {
        SelectedProfile = null;
        foreach (var profile in Profiles.ToList())
        {
            RemoveProfile(profile);
        }
    }

    private bool CanRemoveAll() => Profiles.Count > 0;

    private void RemoveProfile(GameProfileViewModel profile)
    {
        profile.PropertyChanged -= OnProfileChanged;
        profile.Placement.PropertyChanged -= OnProfileChanged;
        profile.Placement.Detach();
        _quietUntilSave.Remove(profile);
        Profiles.Remove(profile);
    }

    /// <summary>A game in the list takes this program already (exe name, and its exe file and title filters).</summary>
    private bool IsConfigured(RunningProgram program) => Profiles.Any(p => p.Matches(program));

    private void UpdateIsRunning(GameProfileViewModel profile)
    {
        var hasStatus = _statuses.TryGetValue(profile.Id, out var status);
        profile.Status = hasStatus ? status : null;

        // The running-programs list only has windows with a title; the watcher also handles untitled ones,
        // and any status from it means it found the game's window
        var wasRunning = profile.IsRunning;
        var oldProblem = profile.HasProblem;
        profile.IsRunning = hasStatus || _runningPrograms.Any(profile.Matches);
        profile.Placement.IsGameRunning = profile.IsRunning;
        if (IsFiltering && (wasRunning != profile.IsRunning || oldProblem != profile.HasProblem))
        {
            RefreshFilter();   // the game may belong to another filter now
        }

        // The suggestion for the title and class filters: the program's window, even if the filters typed so far exclude it
        var suggestion = _runningPrograms.FirstOrDefault(profile.MatchesIgnoringWindowFilters);
        profile.CurrentWindowTitle = suggestion?.WindowTitle;
        profile.CurrentWindowClass = suggestion?.WindowClassName;

        // Every window of the program, when it has several: the user picks which one the filter is taken from
        var windows = _gameWindows.Where(profile.MatchesIgnoringWindowFilters)
            .Select(w => new WindowChoice(w.WindowTitle, w.WindowClassName ?? ""))
            .Distinct()
            .ToList();
        if (!windows.SequenceEqual(profile.CurrentWindows))
        {
            profile.CurrentWindows = windows;
        }
    }

    private bool _isDetectionPaused;

    /// <summary>Paused or resumed (tray, hotkey, General tab): every game's status says so. Remembered for games added later.</summary>
    public void SetDetectionPaused(bool paused)
    {
        _isDetectionPaused = paused;
        foreach (var profile in Profiles)
        {
            profile.IsDetectionPaused = paused;
        }
    }

    private void AddProfile(GameProfileViewModel profile)
    {
        profile.IsDetectionPaused = _isDetectionPaused;
        profile.Placement.ScreenPreview = _screenPreview;
        if (_runningGame is { } runningGame)
        {
            // As edited right now: a changed exe name or filter finds the window the watcher would take after Save
            profile.Placement.RunningGameProvider = () => runningGame(profile.ToProfile() with { Enabled = true });
        }

        if (_monitor is { } monitor)
        {
            profile.Placement.SetDisplays(_displays, monitor);
        }

        UpdateIsRunning(profile);
        profile.Icon = _icons.GetIcon(profile.ExecutableName, profile.ExecutablePath);
        profile.PropertyChanged += OnProfileChanged;
        profile.Placement.PropertyChanged += OnProfileChanged;

        // At its alphabetical place (see GameOrder)
        var index = 0;
        while (index < Profiles.Count && Profiles[index].CompareForList(profile) <= 0)
        {
            index++;
        }

        Profiles.Insert(index, profile);
    }

    /// <summary>
    /// Back to A–Z, called on Save: a renamed game moves to its place then, not while its name is being typed
    /// (it would jump away under the cursor). The selection stays on the same game.
    /// </summary>
    public void SortByName()
    {
        var selected = SelectedProfile;
        var sorted = Profiles.Order(Comparer<GameProfileViewModel>.Create((a, b) => a.CompareForList(b))).ToList();
        for (var target = 0; target < sorted.Count; target++)
        {
            var current = Profiles.IndexOf(sorted[target]);
            if (current != target)
            {
                Profiles.Move(current, target);
            }
        }

        SelectedProfile = selected;
    }

    private void OnProfileChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Runtime state (running, icon, validation result) or a derived value (Title): nothing that would be saved
        if (sender is GameProfileViewModel && !GameProfileViewModel.IsEdit(e.PropertyName))
        {
            return;
        }

        // Same for the placement: only the user's choices, not its preview or display list (see IsEdit). Validity
        // can change with the displays too; the settings window re-checks that itself when they change.
        if (sender is PlacementEditorViewModel placement && !placement.IsEdit(e.PropertyName))
        {
            return;
        }

        // Other filters can change whether the game counts as running
        if (e.PropertyName is nameof(GameProfileViewModel.MatchExecutablePath) or nameof(GameProfileViewModel.WindowTitleContains)
            or nameof(GameProfileViewModel.WindowClassName) or nameof(GameProfileViewModel.WindowTitleExcludes)
            or nameof(GameProfileViewModel.WindowClassExcludes)
            && sender is GameProfileViewModel filtered)
        {
            UpdateIsRunning(filtered);
        }

        // Typing a different exe name can change the running status and the icon right away
        if (e.PropertyName == nameof(GameProfileViewModel.ExecutableName) && sender is GameProfileViewModel profile)
        {
            _quietUntilSave.Remove(profile);   // typed into it: from now on an empty field is an error
            UpdateIsRunning(profile);
            profile.Icon = _icons.GetIcon(profile.ExecutableName, profile.ExecutablePath);
        }

        // "Browse…" to another exe with the same file name: only the path changes, and with it the icon
        if (e.PropertyName == nameof(GameProfileViewModel.ExecutablePath) && sender is GameProfileViewModel browsed)
        {
            browsed.Icon = _icons.GetIcon(browsed.ExecutableName, browsed.ExecutablePath);
        }

        if (IsFiltering && sender is GameProfileViewModel && e.PropertyName is nameof(GameProfileViewModel.Enabled))
        {
            RefreshFilter();
        }

        // Only what decides which game wins a window, or what an exe name check says: not the placement's numbers, nor
        // the mouse, taskbar and background options
        OnChanged(refreshMatching: sender is GameProfileViewModel
            && e.PropertyName is nameof(GameProfileViewModel.ExecutableName) or nameof(GameProfileViewModel.DisplayName)
                or nameof(GameProfileViewModel.ExecutablePath) or nameof(GameProfileViewModel.Enabled)
                or nameof(GameProfileViewModel.MatchExecutablePath) or nameof(GameProfileViewModel.WindowTitleContains)
                or nameof(GameProfileViewModel.WindowClassName) or nameof(GameProfileViewModel.WindowTitleExcludes)
                or nameof(GameProfileViewModel.WindowClassExcludes));
    }

    /// <summary>The warning below a game's filters when another game wins its running window, see <see cref="MatchConflicts"/>.</summary>
    private void UpdateMatchConflicts()
    {
        var conflicts = MatchConflicts.Find(Profiles, _runningPrograms);
        foreach (var profile in Profiles)
        {
            profile.MatchConflictText = conflicts.GetValueOrDefault(profile);
        }
    }

    private void OnChanged(bool refreshMatching = true)
    {
        if (refreshMatching)
        {
            UpdateMatchConflicts();
            RefreshValidation();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshValidation()
    {
        UpdateValidation();
        OnPropertyChanged(nameof(ValidationMessage));
        OnPropertyChanged(nameof(HasValidationMessage));
    }

    /// <summary>
    /// Checks every game's exe name once (see <see cref="GamesValidator"/>): the error directly below its field, and
    /// <see cref="_exeNameChecks"/> for the banner.
    /// </summary>
    private void UpdateValidation()
    {
        var checks = GamesValidator.Check(Profiles, _quietUntilSave.Contains);
        foreach (var check in checks)
        {
            check.Profile.ExecutableError = GamesValidator.FieldError(check);
        }

        _exeNameChecks = checks;
    }
}
