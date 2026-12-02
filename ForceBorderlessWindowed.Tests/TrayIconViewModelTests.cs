using System.IO;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The tray menu's state: tooltip status, the Games submenu, "Show details" and the saves behind the checkmarks.</summary>
public class TrayIconViewModelTests
{
    private sealed class SwitchableStatuses : IGameStatusProvider
    {
        public Dictionary<Guid, GameWindowStatus> Statuses { get; } = [];

        public IReadOnlyDictionary<Guid, GameWindowStatus> GetStatuses() => new Dictionary<Guid, GameWindowStatus>(Statuses);

        public event EventHandler? StatusesChanged;

        public void Raise() => StatusesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Settings that can refuse to save, like a locked settings.json.</summary>
    private sealed class FailingSettings(AppSettings initial) : ISettingsService
    {
        public AppSettings Current { get; private set; } = initial;

        public bool FailSave { get; set; }

        public SettingsLoadProblem? LoadProblem => null;

        public string? ActiveLanguage => Current.Language;

        public string SettingsFolder => @"C:\Settings";

        public void Update(Func<AppSettings, AppSettings> change) => Save(change(Current));

        public void Save(AppSettings settings)
        {
            if (FailSave)
            {
                throw new IOException("locked");
            }

            Current = settings;
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? SettingsChanged;
    }

    private sealed class RecordingShell : IAppShell
    {
        public int SettingsShown { get; private set; }

        public List<Guid> GameSettingsShown { get; } = [];

        public bool IsShuttingDown => false;

        public void ShowSettingsWindow() => SettingsShown++;

        public void ShowGameSettings(Guid gameId) => GameSettingsShown.Add(gameId);

        public void ExitApplication()
        {
        }

        public void RestartApplication(bool asAdministrator = false)
        {
        }

        public void OpenLogFolder()
        {
        }

        public void OpenSettingsFolder()
        {
        }

        public void ApplyTheme(AppTheme theme)
        {
        }
    }

    private sealed class ProgramList : IProcessDiscoveryService
    {
        public List<RunningProgram> Programs { get; } = [];

        public IReadOnlyList<RunningProgram> GetRunningPrograms() => [.. Programs];

        public IReadOnlyList<GameWindow> FindGameWindows(
            IReadOnlyCollection<GameProfile> games, IReadOnlyDictionary<nint, long>? originalAreas = null,
            IReadOnlyDictionary<nint, Guid>? retainedProfiles = null) => [];
    }

    private readonly SwitchableStatuses _statuses = new();
    private readonly RecordingShell _shell = new();
    private readonly ProgramList _programs = new();

    public TrayIconViewModelTests()
    {
        // Updates are posted to the UI thread's context when there is one; here they run right away
        SynchronizationContext.SetSynchronizationContext(null);
    }

    private TrayIconViewModel Create(ISettingsService settings) =>
        new(_shell, settings, _statuses, _programs, new NoIcons());

    private static GameProfile Game(string exe, string? name = null, bool enabled = true) =>
        new() { ExecutableName = exe, DisplayName = name, Enabled = enabled };

    [Fact]
    public void Games_AreListedAToZ_OrAPlaceholderWhenThereAreNone()
    {
        var empty = Create(new FakeSettingsService(new AppSettings()));
        var placeholder = Assert.Single(empty.Games);
        Assert.True(placeholder.IsPlaceholder);

        var vm = Create(new FakeSettingsService(new AppSettings { Games = [Game("b.exe", "Zeta"), Game("a.exe", "alpha")] }));

        Assert.Equal(["alpha", "Zeta"], vm.Games.Select(g => g.Title));
    }

    [Fact]
    public void Games_RunningOnesComeFirst_EachGroupAToZ()
    {
        var running = Game("z.exe", "Zeta");
        var settings = new FakeSettingsService(new AppSettings { Games = [Game("a.exe", "Alpha"), running, Game("b.exe", "Beta")] });
        var vm = Create(settings);
        Assert.Equal(["Alpha", "Beta", "Zeta"], vm.Games.Select(g => g.Title));

        _statuses.Statuses[running.Id] = GameWindowStatus.Borderless;
        _statuses.Raise();

        Assert.Equal(["Zeta", "Alpha", "Beta"], vm.Games.Select(g => g.Title));
    }

    [Fact]
    public void GameItem_OpensTheSettingsOnThatGame()
    {
        var game = Game("a.exe", "Alpha");
        var vm = Create(new FakeSettingsService(new AppSettings { Games = [game] }));

        vm.Games.Single().OpenSettingsCommand.Execute(null);

        Assert.Equal([game.Id], _shell.GameSettingsShown);
    }

    [Fact]
    public void ReapplyNow_ChecksEveryGameNow_ExceptWhilePaused()
    {
        var commands = new RecordingCommands();
        var settings = new FakeSettingsService(new AppSettings());
        var vm = new TrayIconViewModel(_shell, settings, _statuses, _programs, new NoIcons(), commands);
        Assert.True(vm.ReapplyNowCommand.CanExecute(null));

        vm.ReapplyNowCommand.Execute(null);
        Assert.Equal(1, commands.Reapplied);

        vm.IsPaused = true;
        Assert.False(vm.ReapplyNowCommand.CanExecute(null));
    }

    private sealed class RecordingCommands : IGameWindowCommands
    {
        public int Reapplied { get; private set; }

        public void ToggleOneOff(nint windowHandle, Action<OneOffResult> done)
        {
        }

        public void ReapplyNow(Action<ReapplyResult> done)
        {
            Reapplied++;
            done(ReapplyResult.Done);
        }

        public void ToggleForegroundGame(nint windowHandle, Action<ReleaseResult> done)
        {
        }

        public void MoveToPreviousDisplay(nint windowHandle, Action<MoveDisplayOutcome> done)
        {
        }

        public void ToggleEffect(nint windowHandle, GameEffect effect, Action<EffectToggleOutcome> done)
        {
        }

        public void ReleaseGame(Guid gameId, Action<ReleaseResult> done)
        {
        }

        public void ReapplyGame(Guid gameId, Action<ReapplyResult> done)
        {
        }

        public void MoveToNextDisplay(nint windowHandle, Action<MoveDisplayOutcome> done)
        {
        }
    }

    [Fact]
    public void StatusSummary_CountsEachKind_AndIdleWhenNothingRuns()
    {
        var settings = new FakeSettingsService(new AppSettings());
        var vm = Create(settings);
        Assert.Contains(Strings.Tray_Status_Idle, vm.ToolTipText);

        _statuses.Statuses[Guid.NewGuid()] = GameWindowStatus.Borderless;
        _statuses.Statuses[Guid.NewGuid()] = GameWindowStatus.NoFrame;
        _statuses.Statuses[Guid.NewGuid()] = GameWindowStatus.Failed;
        _statuses.Raise();

        Assert.Contains(Strings.Tray_Status_BorderlessOne, vm.ToolTipText);
        Assert.Contains(Strings.Tray_Status_NoFrameOne, vm.ToolTipText);
        Assert.Contains(Strings.Tray_Status_ProblemOne, vm.ToolTipText);
        Assert.True(vm.ToolTipText.Length <= TrayIconViewModel.MaxToolTipLength);
    }

    [Fact]
    public void StatusSummary_WhenPaused_SaysSo()
    {
        var vm = Create(new FakeSettingsService(new AppSettings { IsPaused = true }));

        Assert.True(vm.IsPaused);
        Assert.Contains(Strings.Tray_Status_Paused, vm.ToolTipText);
    }

    [Fact]
    public void HasProblem_IsTrueOnlyForProblemStatuses_AndShowDetailsOpensThatGame()
    {
        var first = Game("a.exe", "Alpha");
        var second = Game("b.exe", "Beta");
        var vm = Create(new FakeSettingsService(new AppSettings { Games = [first, second] }));
        Assert.False(vm.HasProblem);

        _statuses.Statuses[first.Id] = GameWindowStatus.Borderless;
        _statuses.Statuses[second.Id] = GameWindowStatus.AccessDenied;
        _statuses.Raise();

        Assert.True(vm.HasProblem);
        vm.ShowProblemDetailsCommand.Execute(null);
        Assert.Equal([second.Id], _shell.GameSettingsShown);
    }

    [Fact]
    public void ShowDetails_WithoutAProblem_OpensTheSettingsWindow()
    {
        var vm = Create(new FakeSettingsService(new AppSettings()));

        vm.ShowProblemDetailsCommand.Execute(null);

        Assert.Equal(1, _shell.SettingsShown);
        Assert.Empty(_shell.GameSettingsShown);
    }

    [Fact]
    public void Badge_FollowsStatus_Pause_AndEnabled()
    {
        var running = Game("a.exe", "Alpha");
        var off = Game("b.exe", "Beta", enabled: false);
        var settings = new FakeSettingsService(new AppSettings { Games = [running, off] });
        var vm = Create(settings);
        Assert.All(vm.Games, g => Assert.Equal(TrayBadge.None, g.Badge));   // nothing runs

        _statuses.Statuses[running.Id] = GameWindowStatus.Borderless;
        _statuses.Raise();
        Assert.Equal(TrayBadge.Success, vm.Games.Single(g => g.Id == running.Id).Badge);

        _statuses.Statuses[running.Id] = GameWindowStatus.FightPaused;
        _statuses.Raise();
        Assert.Equal(TrayBadge.Warning, vm.Games.Single(g => g.Id == running.Id).Badge);

        _statuses.Statuses[running.Id] = GameWindowStatus.AccessDenied;
        _statuses.Raise();
        Assert.Equal(TrayBadge.Error, vm.Games.Single(g => g.Id == running.Id).Badge);

        settings.Save(settings.Current with { IsPaused = true });
        Assert.Equal(TrayBadge.Paused, vm.Games.Single(g => g.Id == running.Id).Badge);
    }

    [Fact]
    public void Badge_DisabledRunningGameWhilePaused_StaysNeutral()
    {
        var off = Game("b.exe", "Beta", enabled: false);
        var settings = new FakeSettingsService(new AppSettings { Games = [off], IsPaused = true });
        var vm = Create(settings);

        _statuses.Statuses[off.Id] = GameWindowStatus.Borderless;
        _statuses.Raise();

        var item = vm.Games.Single(g => g.Id == off.Id);
        Assert.Equal(TrayBadge.Neutral, item.Badge);
        Assert.Equal(Strings.Tray_GameStatus_Off, item.StatusText);
    }

    [Fact]
    public void Games_WithTheSameExeAndDifferentWindowClass_AreToldApart()
    {
        var plain = Game("javaw.exe", "Minecraft");
        var swing = Game("javaw.exe", "Minecraft") with { WindowClassName = " SunAwtFrame " };
        var vm = Create(new FakeSettingsService(new AppSettings { Games = [plain, swing] }));

        var withClass = vm.Games.Single(g => g.Id == swing.Id);
        var without = vm.Games.Single(g => g.Id == plain.Id);

        Assert.Equal("SunAwtFrame", withClass.WindowClass);
        Assert.Contains("SunAwtFrame", withClass.FilterText);
        Assert.Contains("SunAwtFrame", withClass.AccessibleName);
        Assert.Null(without.FilterText);
        Assert.DoesNotContain("SunAwtFrame", without.AccessibleName);
    }

    [Fact]
    public async Task Refresh_WithTheSameGames_UpdatesTheMenuItemsInPlace()
    {
        var game = Game("a.exe", "Alpha");
        var vm = Create(new FakeSettingsService(new AppSettings { Games = [game] }));
        var item = Assert.Single(vm.Games);
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        _programs.Programs.Add(new RunningProgram(1, "a.exe", "Alpha window", @"C:\Games.exe", WindowHandle: 1));

        await vm.RefreshRunningAsync();   // the open menu must not lose the item under the mouse

        Assert.Same(item, Assert.Single(vm.Games));
        Assert.Equal(TrayBadge.Neutral, item.Badge);
        Assert.Contains(nameof(TrayGameItem.Badge), changed);
        Assert.Contains(nameof(TrayGameItem.AccessibleName), changed);
    }

    [Fact]
    public void Refresh_WhenAGameIsAddedRenamedOrRemoved_BuildsTheItemsAgain()
    {
        var game = Game("a.exe", "Alpha");
        var settings = new FakeSettingsService(new AppSettings { Games = [game] });
        var vm = Create(settings);
        var before = Assert.Single(vm.Games);

        settings.Save(settings.Current with { Games = [game with { DisplayName = "Alpha 2" }] });

        var renamed = Assert.Single(vm.Games);
        Assert.NotSame(before, renamed);
        Assert.Equal("Alpha 2", renamed.Title);

        settings.Save(settings.Current with { Games = [] });
        Assert.True(Assert.Single(vm.Games).IsPlaceholder);
    }

    [Fact]
    public void Refresh_AGameTurnedOffElsewhere_UpdatesItsCheckmarkInPlace()
    {
        var game = Game("a.exe", "Alpha");
        var settings = new FakeSettingsService(new AppSettings { Games = [game] });
        var vm = Create(settings);
        var item = Assert.Single(vm.Games);
        Assert.True(item.Enabled);

        settings.Save(settings.Current with { Games = [game with { Enabled = false }] });

        Assert.Same(item, Assert.Single(vm.Games));
        Assert.False(item.Enabled);
        Assert.False(item.IsOn);
        Assert.Equal(Strings.Tray_GameStatus_Off, item.StatusText);
    }

    [Fact]
    public async Task RefreshRunning_MarksAGameRunningThatHasNoStatus()
    {
        var game = Game("a.exe", "Alpha");
        var vm = Create(new FakeSettingsService(new AppSettings { Games = [game] }));
        _programs.Programs.Add(new RunningProgram(1, "a.exe", "Alpha window", @"C:\Games\a.exe", WindowHandle: 1));

        await vm.RefreshRunningAsync();

        var item = Assert.Single(vm.Games);
        Assert.Equal(TrayBadge.Neutral, item.Badge);
        Assert.Equal(Strings.Tray_GameStatus_Running, item.StatusText);
    }

    [Fact]
    public void ChangingPause_Saves_AndAFailedSaveRevertsTheCheckmark()
    {
        var settings = new FailingSettings(new AppSettings());
        var vm = Create(settings);

        vm.IsPaused = true;
        Assert.True(settings.Current.IsPaused);

        settings.FailSave = true;
        Assert.Throws<IOException>(() => vm.IsPaused = false);

        Assert.True(vm.IsPaused);   // back to what is saved
        Assert.True(settings.Current.IsPaused);
    }

    [Fact]
    public void TogglingAGame_SavesOnlyThatGame_AndAFailedSaveRestoresTheMenu()
    {
        var first = Game("a.exe", "Alpha");
        var second = Game("b.exe", "Beta");
        var settings = new FailingSettings(new AppSettings { Games = [first, second] });
        var vm = Create(settings);

        vm.Games.Single(g => g.Id == first.Id).Enabled = false;

        Assert.False(settings.Current.Games.Single(g => g.Id == first.Id).Enabled);
        Assert.True(settings.Current.Games.Single(g => g.Id == second.Id).Enabled);

        settings.FailSave = true;
        Assert.Throws<IOException>(() => vm.Games.Single(g => g.Id == second.Id).Enabled = false);

        Assert.True(vm.Games.Single(g => g.Id == second.Id).Enabled);   // the menu was rebuilt from what is saved
    }

    [Fact]
    public void PauseChangedElsewhere_UpdatesTheCheckmark_WithoutSavingAgain()
    {
        var settings = new FakeSettingsService(new AppSettings());
        var vm = Create(settings);

        settings.Save(settings.Current with { IsPaused = true });

        Assert.True(vm.IsPaused);
    }
}
