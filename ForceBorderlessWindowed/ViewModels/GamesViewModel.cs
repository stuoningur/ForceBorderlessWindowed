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

    /// <summary>Second line: the exe name, and the display if there are several.</summary>
    public string Details => DisplayLabel is null ? Program.ExecutableName : $"{Program.ExecutableName} · {DisplayLabel}";

    /// <summary>"Already added: Elden Ring", or null.</summary>
    public string? UsedByText => UsedBy is null ? null : string.Format(CultureInfo.CurrentCulture, Formats.Games_Add_UsedBy, UsedBy);

    /// <summary>What a screen reader says for the entry: everything the row shows.</summary>
    public string AccessibleName => string.Join(", ", new[] { Program.WindowTitle, Details, UsedByText }.Where(s => s is not null));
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

        foreach (var profile in profiles)
        {
            AddProfile(new GameProfileViewModel(profile, defaultPlacement));
        }

        UpdateValidation();
        Profiles.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            RemoveAllCommand.NotifyCanExecuteChanged();
            OnChanged();
        };
        SelectedProfile = Profiles.FirstOrDefault();
    }

    /// <summary>Raised on every edit that changes what would be saved (list or any field of any game).</summary>
    public event EventHandler? Changed;

    public ObservableCollection<GameProfileViewModel> Profiles { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveCommand))]
    public partial GameProfileViewModel? SelectedProfile { get; set; }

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
        var (programs, icons, gameMonitors, programMonitors) = snapshot;

        // Back on the UI thread
        _runningPrograms = programs;

        // Refreshed together with the running markers (every 3 s while the window is open)
        _statuses = _statusProvider.GetStatuses();

        foreach (var profile in Profiles)
        {
            UpdateIsRunning(profile);
            profile.Icon ??= _icons.GetIcon(profile.ExecutableName);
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
        if (item is null || IsConfigured(item.Program))
        {
            return;
        }

        var friendlyName = GameNames.GetFriendlyName(item.Program.ExecutablePath);
        var profile = new GameProfileViewModel(GameProfile.FromRunningProgram(item.Program, friendlyName), _defaultPlacement);
        _icons.Remember(item.Program.ExecutableName, item.Program.ExecutablePath);
        AddProfile(profile);
        SelectedProfile = profile;
    }

    private static bool CanAddRunning(RunningProgramItem? item) => item is { IsAlreadyAdded: false };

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
        profile.IsRunning = hasStatus || _runningPrograms.Any(profile.Matches);
        profile.Placement.IsGameRunning = profile.IsRunning;

        // The suggestion for the title and class filters: the program's window, even if the filters typed so far exclude it
        var suggestion = _runningPrograms.FirstOrDefault(profile.MatchesIgnoringWindowFilters);
        profile.CurrentWindowTitle = suggestion?.WindowTitle;
        profile.CurrentWindowClass = suggestion?.WindowClassName;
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
        profile.Icon = _icons.GetIcon(profile.ExecutableName);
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
            or nameof(GameProfileViewModel.WindowClassName)
            && sender is GameProfileViewModel filtered)
        {
            UpdateIsRunning(filtered);
        }

        // Typing a different exe name can change the running status and the icon right away
        if (e.PropertyName == nameof(GameProfileViewModel.ExecutableName) && sender is GameProfileViewModel profile)
        {
            _quietUntilSave.Remove(profile);   // typed into it: from now on an empty field is an error
            UpdateIsRunning(profile);
            profile.Icon = _icons.GetIcon(profile.ExecutableName);
        }

        // "Browse…" to another exe with the same file name: only the path changes, and with it the icon
        if (e.PropertyName == nameof(GameProfileViewModel.ExecutablePath) && sender is GameProfileViewModel browsed)
        {
            browsed.Icon = _icons.GetIcon(browsed.ExecutableName);
        }

        // Only what decides which game wins a window, or what an exe name check says: not the placement's numbers, nor
        // the mouse, taskbar and background options
        OnChanged(refreshMatching: sender is GameProfileViewModel
            && e.PropertyName is nameof(GameProfileViewModel.ExecutableName) or nameof(GameProfileViewModel.DisplayName)
                or nameof(GameProfileViewModel.ExecutablePath) or nameof(GameProfileViewModel.Enabled)
                or nameof(GameProfileViewModel.MatchExecutablePath) or nameof(GameProfileViewModel.WindowTitleContains)
                or nameof(GameProfileViewModel.WindowClassName));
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
