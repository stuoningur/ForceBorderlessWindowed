using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;

using Microsoft.Extensions.Logging.Abstractions;

namespace ForceBorderlessWindowed.Tests;

public class WindowTrackerTests
{
    private const string GameExe = "game.exe";

    private readonly FakeDesktop _desktop = new();
    private readonly FakeChangedWindowsStore _store = new();
    private readonly FakeTime _time = new();
    private readonly WindowTracker _tracker;

    private AppSettings _settings = new() { Games = [new GameProfile { ExecutableName = GameExe }] };

    public WindowTrackerTests()
    {
        _tracker = new WindowTracker(_desktop, _desktop, _desktop, _desktop, _store, _time, NullLogger<WindowTracker>.Instance);
        _tracker.RefreshDisplays();
    }

    private void Check() => _tracker.Reconcile(_settings);

    /// <summary>The status of the (first) game with this exe name in the current settings.</summary>
    private GameWindowStatus? StatusOf(string exe) =>
        _tracker.BuildStatuses().TryGetValue(_settings.Games.First(g => g.ExecutableName == exe).Id, out var status)
            ? status
            : null;

    private GameWindowStatus? StatusOf(GameProfile game) =>
        _tracker.BuildStatuses().TryGetValue(game.Id, out var status) ? status : null;

    [Fact]
    public void Window_WithFrame_IsMadeBorderlessAtAutomaticSize()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();

        // 16:9 at full height on a 3440 × 1440 monitor, centered
        Assert.False(window.HasFrame);
        Assert.Equal((440, 0, 3000, 1440), window.Rect);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void Window_WithoutFrame_IsLeftAlone()
    {
        var window = _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        var before = window.Rect;

        Check();

        Assert.Equal(before, window.Rect);
        Assert.Equal(0, _desktop.MakeBorderlessCalls);
        Assert.Equal(GameWindowStatus.NoFrame, StatusOf(GameExe));
    }

    [Fact]
    public void Window_OfOtherProgram_IsNotTouched()
    {
        _desktop.AddWindow(1, 100, "notepad.exe");

        Check();

        Assert.Equal(0, _desktop.MakeBorderlessCalls);
        Assert.Empty(_tracker.BuildStatuses());
    }

    [Fact]
    public void SecondCheck_WithNothingChanged_DoesNothing()
    {
        _desktop.AddWindow(1, 100, GameExe);

        Check();
        Check();
        Check();

        Assert.Equal(1, _desktop.MakeBorderlessCalls);
    }

    [Fact]
    public void Pause_RestoresTheOriginalWindow()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        var original = window.Rect;
        Check();

        _settings = _settings with { IsPaused = true };
        Check();

        Assert.True(window.HasFrame);
        Assert.Equal(original, window.Rect);
        Assert.False(_tracker.HasTrackedWindows);
        Assert.Empty(_tracker.BuildStatuses());
    }

    [Fact]
    public void DisablingTheGame_RestoresItsWindow()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();

        _settings = _settings with { Games = [new GameProfile { ExecutableName = GameExe, Enabled = false }] };
        Check();

        Assert.True(window.HasFrame);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void RestoreOfHungWindow_IsRetriedUntilItWorks()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();

        window.Hung = true;
        _settings = _settings with { IsPaused = true };
        Check();

        Assert.False(window.HasFrame);
        Assert.True(_tracker.HasTrackedWindows);

        window.Hung = false;
        Check();

        Assert.True(window.HasFrame);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void HungWindow_IsWaitedFor_ThenChanged()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Hung = true;

        Check();
        Assert.True(window.HasFrame);
        Assert.Equal(GameWindowStatus.NotResponding, StatusOf(GameExe));

        window.Hung = false;
        Check();
        Assert.False(window.HasFrame);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void BorderlessWindow_ThatStopsResponding_StaysBorderless()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();

        window.Hung = true;
        Check();

        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void TwoWindowsOfOneProcess_OnlyTheLargestIsHandled_UnlessTheGameTakesAllWindows()
    {
        var first = _desktop.AddWindow(1, 100, GameExe);
        var second = _desktop.AddWindow(2, 100, GameExe);
        first.Rect = (0, 0, 800, 600);
        second.Rect = (0, 0, 400, 300);
        Check();
        Assert.False(first.HasFrame);
        Assert.True(second.HasFrame);   // the smaller one is a launcher or a dialog: left alone

        _settings = _settings with { Games = [_settings.Games[0] with { ApplyToAllWindows = true }] };
        Check();

        Assert.False(first.HasFrame);
        Assert.False(second.HasFrame);
    }

    [Fact]
    public void ToggleEffect_FlipsTheGamesSettingForThatWindowOnly_AndBack()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { LockCursor = true }] };
        _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.True(_tracker.GetForegroundGame(1, _settings)!.LockCursor);

        var off = _tracker.ToggleEffect(1, GameEffect.LockCursor, _settings);

        Assert.Equal(new EffectToggleOutcome(EffectToggleResult.Toggled, false), off);
        Assert.False(_tracker.GetForegroundGame(1, _settings)!.LockCursor);
        Assert.True(_settings.Games[0].LockCursor);   // the saved game is untouched

        var on = _tracker.ToggleEffect(1, GameEffect.LockCursor, _settings);
        Assert.Equal(new EffectToggleOutcome(EffectToggleResult.Toggled, true), on);
    }

    [Fact]
    public void ToggleEffect_TurnsOnWhatTheGameDoesNotHave()
    {
        _desktop.AddWindow(1, 100, GameExe);
        Check();

        var outcome = _tracker.ToggleEffect(1, GameEffect.BlackBackground, _settings);

        Assert.Equal(new EffectToggleOutcome(EffectToggleResult.Toggled, true), outcome);
        Assert.True(_tracker.GetForegroundGame(1, _settings)!.BlackBackground);
    }

    [Fact]
    public void ToggleEffect_NeedsAChangedGameWindow_AndNoPause()
    {
        Assert.Equal(EffectToggleResult.NotAGame, _tracker.ToggleEffect(9, GameEffect.HideTaskbar, _settings).Result);

        _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.Equal(EffectToggleResult.Paused, _tracker.ToggleEffect(1, GameEffect.HideTaskbar, _settings with { IsPaused = true }).Result);
    }

    [Fact]
    public void MoveToPreviousDisplay_GoesTheOtherWay_AndWrapsAround()
    {
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        _desktop.AddWindow(1, 100, GameExe);
        Check();   // on the first display (left)

        var outcome = _tracker.MoveToPreviousDisplay(1, _settings);

        Assert.Equal(new MoveDisplayOutcome(MoveDisplayResult.Moved, 2), outcome);   // before the first is the last
    }

    [Fact]
    public void StartupDelay_LeavesANewWindowAloneUntilItHasBeenThereLongEnough()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { StartupDelaySeconds = 10 }] };
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();
        _time.Advance(TimeSpan.FromSeconds(9));
        Check();
        Assert.True(window.HasFrame);   // still starting up

        _time.Advance(TimeSpan.FromSeconds(2));
        Check();

        Assert.False(window.HasFrame);
    }

    [Fact]
    public void WithoutAStartupDelay_ANewWindowIsChangedAtOnce()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();

        Assert.False(window.HasFrame);
    }

    [Fact]
    public void AlwaysOnTop_IsAskedForOnTheChange_AndTakenBackWithTheRestore()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { AlwaysOnTop = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();
        Assert.True(window.OnTop);

        _tracker.Reconcile(_settings with { IsPaused = true });

        Assert.False(window.OnTop);
        Assert.True(window.HasFrame);
    }

    [Fact]
    public void BackgroundMute_NamesTheGameProcess_OnlyWhileSomethingElseIsInTheForeground()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { MuteInBackground = true }] };
        _desktop.AddWindow(1, 100, GameExe);
        _desktop.AddWindow(2, 200, "other.exe");
        Check();

        Assert.Equal<uint>([100], _tracker.BackgroundMuteProcesses(foreground: 2, _settings));
        Assert.Empty(_tracker.BackgroundMuteProcesses(foreground: 1, _settings));   // the game itself is in front
        Assert.Equal<uint>([100], _tracker.BackgroundMuteProcesses(foreground: 0, _settings));   // nothing in front
        Assert.Empty(_tracker.BackgroundMuteProcesses(foreground: 2, _settings with { IsPaused = true }));
    }

    [Fact]
    public void BackgroundMute_IgnoresGamesThatDidNotAskForIt_AndWindowsWeDidNotChange()
    {
        _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.Empty(_tracker.BackgroundMuteProcesses(foreground: 2, _settings));

        var asking = _settings with { Games = [_settings.Games[0] with { MuteInBackground = true }] };
        _tracker.ToggleRelease(1, asking);   // put back: nothing of ours left to mute
        Check();
        Assert.Empty(_tracker.BackgroundMuteProcesses(foreground: 2, asking));
    }

    [Fact]
    public void OneOffWindow_GetsTheEffectsSetForOneOffWindows_NoneByDefault()
    {
        _desktop.AddWindow(1, 100, "tool.exe");
        _tracker.ToggleOneOff(1, _settings);
        Check();
        Assert.Null(_tracker.GetForegroundGame(1, _settings));

        var withEffects = _settings with { OneOffLockCursor = true, OneOffBlackBackground = true };

        var game = _tracker.GetForegroundGame(1, withEffects);

        Assert.NotNull(game);
        Assert.True(game.LockCursor);
        Assert.False(game.HideTaskbar);
        Assert.True(game.BlackBackground);
    }

    [Fact]
    public void AlwaysOnTop_TurnedOff_TakesTheTopmostStateBackWithoutNewCapture()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { AlwaysOnTop = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.True(window.OnTop);

        _settings = _settings with { Games = [_settings.Games[0] with { AlwaysOnTop = false }] };
        Check();

        Assert.False(window.OnTop);
    }

    [Fact]
    public void AlwaysOnTop_TurnedOff_LeavesAWindowThatWasTopmostOnItsOwn()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { AlwaysOnTop = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.OnTop = true;
        Check();

        _settings = _settings with { Games = [_settings.Games[0] with { AlwaysOnTop = false }] };
        Check();

        Assert.True(window.OnTop);
    }

    [Fact]
    public void HideMenuBar_TurnedOff_PutsTheMenuBarBackWithoutNewCapture()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { HideMenuBar = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.True(window.MenuOff);

        _settings = _settings with { Games = [_settings.Games[0] with { HideMenuBar = false }] };
        Check();

        Assert.False(window.MenuOff);
    }

    [Fact]
    public void HasTitleFilteredGames_AlsoForAGameThatOnlySkipsTitles()
    {
        Assert.False(_tracker.HasTitleFilteredGames(_settings));

        _settings = _settings with { Games = [_settings.Games[0] with { WindowTitleExcludes = "Launcher" }] };

        Assert.True(_tracker.HasTitleFilteredGames(_settings));   // the title can change to or from one that is skipped
    }

    [Fact]
    public void ForcePopup_TurnedOff_TakesThePopupStyleBackWithoutNewCapture()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { ForcePopup = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.True(window.Popup);

        _settings = _settings with { Games = [_settings.Games[0] with { ForcePopup = false }] };
        Check();

        Assert.False(window.Popup);
    }

    [Fact]
    public void MenuBarAndPopup_AreAskedForOnTheChange_AndTheRestoreIsToldToTakeThemBack()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { HideMenuBar = true, ForcePopup = true }] };
        _desktop.AddWindow(1, 100, GameExe);

        Check();
        Assert.Equal(new WindowOptions(false, true, true), _desktop.LastOptions);

        _tracker.Reconcile(_settings with { IsPaused = true });

        Assert.Equal(new RestoreOptions(true, true), _desktop.LastRestoreOptions);
    }

    [Fact]
    public void WithoutMenuBarAndPopupOptions_TheRestoreLeavesBothAlone()
    {
        _desktop.AddWindow(1, 100, GameExe);
        Check();

        _tracker.Reconcile(_settings with { IsPaused = true });

        Assert.Equal(default, _desktop.LastRestoreOptions);
    }

    [Fact]
    public void GameUndoingTheChange_HitsTheFightLimit_AndIsTriedAgainLater()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        // The game puts its frame back after every change: one apply per check
        for (var i = 0; i <= WindowTracker.MaxApplies; i++)
        {
            Check();
            window.HasFrame = true;
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(WindowTracker.MaxApplies + 1, _desktop.MakeBorderlessCalls);
        Assert.Equal(GameWindowStatus.FightPaused, StatusOf(GameExe));

        Check();
        Assert.Equal(WindowTracker.MaxApplies + 1, _desktop.MakeBorderlessCalls);   // paused: not touched

        _time.Advance(WindowTracker.FightPause);
        Check();
        Assert.Equal(WindowTracker.MaxApplies + 2, _desktop.MakeBorderlessCalls);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void GameResizingItselfToTheMonitor_EndsTheFight_AndIsLeftAlone()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        // No restyle, only a resize to the whole monitor after every change of ours
        for (var i = 0; i <= WindowTracker.MaxApplies; i++)
        {
            Check();
            window.FillsMonitor = true;
            window.Rect = (0, 0, 3440, 1440);   // the whole (default) monitor
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(GameWindowStatus.FightPaused, StatusOf(GameExe));

        Check();   // after the pause the first check sees what the game made of its window
        _time.Advance(WindowTracker.FightPause);
        Check();

        Assert.Equal(WindowTracker.MaxApplies + 1, _desktop.MakeBorderlessCalls);   // never touched again
        Assert.NotEqual(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void GameThatOnlyUndoesTheChange_IsStillTriedAgainAfterTheFightPause()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        for (var i = 0; i <= WindowTracker.MaxApplies; i++)
        {
            Check();
            window.HasFrame = true;
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Check();
        _time.Advance(WindowTracker.FightPause);
        Check();

        Assert.Equal(WindowTracker.MaxApplies + 2, _desktop.MakeBorderlessCalls);
    }

    [Fact]
    public void SlowResets_DoNotHitTheFightLimit()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        for (var i = 0; i < 10; i++)
        {
            Check();
            window.HasFrame = true;
            _time.Advance(WindowTracker.FightWindow);
        }

        Assert.Equal(10, _desktop.MakeBorderlessCalls);
    }

    [Fact]
    public void ResetFightLimits_EndsAFightPause()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        for (var i = 0; i <= WindowTracker.MaxApplies; i++)
        {
            Check();
            window.HasFrame = true;
        }

        Assert.Equal(GameWindowStatus.FightPaused, StatusOf(GameExe));

        _tracker.ResetFightLimits();
        Check();

        Assert.False(window.HasFrame);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void LargerWindowOfTheSameGame_TakesOver_AndTheOldOneIsRestored()
    {
        var launcher = _desktop.AddWindow(1, 100, GameExe);
        launcher.Rect = (0, 0, 800, 600);
        var launcherOriginal = launcher.Rect;
        Check();
        Assert.False(launcher.HasFrame);

        // The real window opens, larger than the launcher even after our resize (the launcher competes with its
        // original size only)
        var real = _desktop.AddWindow(2, 100, GameExe);
        real.Rect = (0, 0, 3440, 1440);
        Check();

        Assert.True(launcher.HasFrame);
        Assert.Equal(launcherOriginal, launcher.Rect);
        Assert.False(real.HasFrame);
    }

    [Fact]
    public void GameSwitchingToItsOwnMode_IsForgotten_NotRestored()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();

        window.SwitchedOwnMode = true;
        Check();

        Assert.Equal(GameWindowStatus.NoFrame, StatusOf(GameExe));

        _settings = _settings with { IsPaused = true };
        Check();

        Assert.Equal(0, _desktop.RestoreCalls);
        Assert.False(window.HasFrame);
    }

    [Fact]
    public void ReusedHandle_NeverGetsTheOldSnapshot()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();

        // The game closed and Windows gave the handle to another program's window
        window.ProcessId = 999;
        _settings = _settings with { IsPaused = true };
        Check();

        Assert.Equal(0, _desktop.RestoreCalls);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void AccessDenied_IsShown_AndNothingIsRestoredLater()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.AccessDenied = true;

        Check();
        Assert.Equal(GameWindowStatus.AccessDenied, StatusOf(GameExe));

        _settings = _settings with { IsPaused = true };
        Check();
        Assert.Equal(0, _desktop.RestoreCalls);
    }

    [Fact]
    public void MinimizedWindow_HasNoStatusYet_AndIsChangedOnceRestored()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Minimized = true;

        Check();
        Assert.Null(StatusOf(GameExe));

        window.Minimized = false;
        Check();
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void ChangedWindows_AreKeptInTheStore_UntilClosed()
    {
        _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.PersistChangedWindows();

        var record = Assert.Single(_store.Records);
        Assert.Equal(1, record.Handle);
        Assert.Equal(GameExe, record.ExecutableName);

        Assert.True(_tracker.ForgetDestroyed(1));
        _tracker.PersistChangedWindows();
        Assert.Empty(_store.Records);
    }

    [Fact]
    public void OriginalState_IsOnDisk_BeforeTheFirstChange()
    {
        _desktop.AddWindow(1, 100, GameExe);
        var recordsAtChange = -1;
        _desktop.BeforeChange = _ => recordsAtChange = _store.Records.Count;

        Check();

        Assert.Equal(1, recordsAtChange);
    }

    [Fact]
    public void OriginalState_IsOnDisk_BeforeTheFirstChange_EvenWithoutAProcessStartTime()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.ProcessStartTime = null;   // e.g. an anti-cheat blocks opening the game's process
        var recordsAtChange = -1;
        _desktop.BeforeChange = _ => recordsAtChange = _store.Records.Count;

        Check();

        Assert.False(window.HasFrame);
        Assert.Equal(1, recordsAtChange);
        Assert.Null(Assert.Single(_store.Records).ProcessStartTime);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OriginalState_IsOnDisk_BeforeTheFirstChange_WhenTheWindowWakesUpDuringTheCheck(bool hung)
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Hung = hung;
        window.Minimized = !hung;
        window.WakesUpAfterQuery = true;   // responsive again / opened right after the tracker looked
        var recordsAtChange = -1;
        _desktop.BeforeChange = _ => recordsAtChange = _store.Records.Count;

        Check();
        Check();

        Assert.False(window.HasFrame);   // changed on the next check
        Assert.Equal(1, recordsAtChange);
    }

    [Fact]
    public void SkippedWindow_IsNotWrittenOnEveryCheck()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Hung = true;

        Check();
        _tracker.PersistChangedWindows();
        var afterFirstCheck = _store.SaveCalls;   // the very first write always happens: the file's state isn't known yet
        Check();
        _tracker.PersistChangedWindows();
        Check();
        _tracker.PersistChangedWindows();

        Assert.Equal(afterFirstCheck, _store.SaveCalls);
        Assert.Empty(_store.Records);
    }

    [Fact]
    public void FileOfTheLastRun_IsNeverWritten_BeforeItWasRead()
    {
        _store.Records = [new ChangedWindowRecord(1, 100, 1000, GameExe, 0x00CF0000, 0, 10, 20, 810, 620, false)];

        // The watcher reads it with its first queued work: anything that writes before that must not empty it
        Assert.False(_tracker.PersistChangedWindows());
        Assert.Equal(0, _store.SaveCalls);
        Assert.Single(_store.Records);
    }

    [Fact]
    public void ExitBeforeTheLastRunWasRead_StillPutsItsWindowsBack()
    {
        var window = _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        window.Rect = (440, 0, 3000, 1440);
        _store.Records = [new ChangedWindowRecord(1, 100, 1000, GameExe, 0x00CF0000, 0, 10, 20, 810, 620, false)];

        // Exit right after startup, before the recovery queued on the watcher thread ran
        _tracker.BeginExit();
        _tracker.RestoreAll("app exit");
        _tracker.PersistChangedWindows();

        Assert.True(window.HasFrame);
        Assert.Equal((10, 20, 810, 620), window.Rect);
        Assert.Empty(_store.Records);
    }

    [Fact]
    public void WindowFromTheLastRun_IsTakenOver_AndRestoredOnPause()
    {
        var window = _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        window.Rect = (440, 0, 3000, 1440);
        _store.Records = [new ChangedWindowRecord(1, 100, 1000, GameExe, 0x00CF0000, 0, 10, 20, 810, 620, false)];

        _tracker.RecoverFromLastRun();
        Check();
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));   // not "no frame": it's ours

        _settings = _settings with { IsPaused = true };
        Check();
        Assert.True(window.HasFrame);
        Assert.Equal((10, 20, 810, 620), window.Rect);
    }

    [Fact]
    public void HiddenMenuBar_IsWrittenToTheRecoveryRecord_AndPutBackAfterARecovery()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { HideMenuBar = true }] };
        _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.PersistChangedWindows();
        var record = Assert.Single(_store.Records);
        Assert.True(record.MenuHidden);
        Assert.NotEqual(0, record.Menu);   // the game's own menu handle: it stays valid while the game runs

        // A new run takes the window over from the record and puts the menu back with the rest
        _store.Records = [record];
        var second = new WindowTracker(_desktop, _desktop, _desktop, _desktop, _store, _time, NullLogger<WindowTracker>.Instance);
        second.RecoverFromLastRun();
        second.Reconcile(_settings);
        second.Reconcile(_settings with { IsPaused = true });

        Assert.True(_desktop.LastRestoreOptions.RestoreMenu);
        Assert.Equal((nint)record.Menu, _desktop.LastRestoreSnapshot!.Menu);
    }

    [Fact]
    public void ForcedPopupStyle_IsWrittenToTheRecoveryRecord_AndTakenBackAfterARecovery()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { ForcePopup = true }] };
        _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.PersistChangedWindows();
        Assert.True(Assert.Single(_store.Records).PopupForced);

        // A new run takes the window over from the record and puts it back
        var record = _store.Records[0];
        _store.Records = [record];
        var second = new WindowTracker(_desktop, _desktop, _desktop, _desktop, _store, _time, NullLogger<WindowTracker>.Instance);
        second.RecoverFromLastRun();
        second.Reconcile(_settings);
        second.Reconcile(_settings with { IsPaused = true });

        Assert.True(_desktop.LastRestoreOptions.RemovePopup);
    }

    [Fact]
    public void ForcedTopmost_IsWrittenToTheRecoveryRecord_AndTakenBackWhenTheOptionIsOffAfterARecovery()
    {
        _settings = _settings with { Games = [_settings.Games[0] with { AlwaysOnTop = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.True(window.OnTop);
        _tracker.PersistChangedWindows();
        var record = Assert.Single(_store.Records);
        Assert.True(record.TopmostForced);

        // A new run takes the window over; the option is off by then: the topmost state we added goes away
        _store.Records = [record];
        var second = new WindowTracker(_desktop, _desktop, _desktop, _desktop, _store, _time, NullLogger<WindowTracker>.Instance);
        second.RecoverFromLastRun();
        second.Reconcile(_settings with { Games = [_settings.Games[0] with { AlwaysOnTop = false }] });

        Assert.False(window.OnTop);
    }

    [Fact]
    public void WindowFromTheLastRun_OfAnotherRunOfTheGame_IsIgnored()
    {
        _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        _store.Records = [new ChangedWindowRecord(1, 100, ProcessStartTime: 555, GameExe, 0, 0, 0, 0, 800, 600, false)];

        _tracker.RecoverFromLastRun();

        Assert.False(_tracker.HasTrackedWindows);
        Assert.Empty(_store.Records);   // written again without it
    }

    [Theory]
    [InlineData(null, null)]   // not known then and not now (e.g. anti-cheat)
    [InlineData(null, 1000L)]  // not known then, known now
    [InlineData(1000L, null)]  // known then, not now
    public void WindowFromTheLastRun_WithAnUnknownStartTime_IsRecognizedByHandleProcessAndExe(long? recorded, long? current)
    {
        var window = _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        window.ProcessStartTime = current;
        _store.Records = [new ChangedWindowRecord(1, 100, recorded, GameExe, 0x00CF0000, 0, 10, 20, 810, 620, false)];

        _tracker.RecoverFromLastRun();

        Assert.True(_tracker.HasTrackedWindows);
        Assert.Single(_store.Records);   // kept
    }

    [Fact]
    public void WindowFromTheLastRun_WithAnUnknownStartTime_InAnotherProcess_IsIgnored()
    {
        var window = _desktop.AddWindow(1, 200, GameExe, hasFrame: false);   // handle reused by another process
        window.ProcessStartTime = null;
        _store.Records = [new ChangedWindowRecord(1, 100, ProcessStartTime: null, GameExe, 0, 0, 0, 0, 800, 600, false)];

        _tracker.RecoverFromLastRun();

        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void WindowFromTheLastRun_WithAnUnreadableExePath_KeepsItsRecord_AndIsTakenOverOnceReadable()
    {
        var window = _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        window.PathUnreadable = true;
        _store.Records = [new ChangedWindowRecord(1, 100, 1000, GameExe, 0x00CF0000, 0, 10, 20, 810, 620, false)];

        _tracker.RecoverFromLastRun();
        Check();
        _tracker.PersistChangedWindows();

        Assert.False(_tracker.HasTrackedWindows);
        Assert.Single(_store.Records);   // not dropped with the only snapshot

        window.PathUnreadable = false;
        Check();

        Assert.True(_tracker.HasTrackedWindows);
        Assert.Single(_store.Records);
    }

    [Fact]
    public void WindowFromTheLastRun_WithAnUnreadableExePath_IsDropped_WhenTheWindowIsGone()
    {
        var window = _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        window.PathUnreadable = true;
        _store.Records = [new ChangedWindowRecord(1, 100, 1000, GameExe, 0x00CF0000, 0, 10, 20, 810, 620, false)];
        _tracker.RecoverFromLastRun();

        window.Exists = false;
        Check();
        _tracker.PersistChangedWindows();

        Assert.Empty(_store.Records);
    }

    [Fact]
    public void UnreadableStore_IsNeverOverwritten_UntilItCanBeRead()
    {
        _store.Unreadable = true;
        _store.Records = [new ChangedWindowRecord(7, 700, 1000, GameExe, 0, 0, 0, 0, 800, 600, false)];
        var window = _desktop.AddWindow(1, 100, GameExe);

        _tracker.RecoverFromLastRun();
        Check();
        _tracker.PersistChangedWindows();
        Assert.Equal(0, _store.SaveCalls);
        Assert.True(window.HasFrame);   // no record possible yet: not changed either

        _store.Unreadable = false;
        Check();
        _tracker.PersistChangedWindows();
        Assert.True(_store.SaveCalls > 0);
        Assert.False(window.HasFrame);
    }

    [Fact]
    public void UnwritableStore_NoChangeWithoutARecord_AndAFailedStatusMeanwhile()
    {
        _store.Unwritable = true;
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();

        Assert.True(window.HasFrame);
        Assert.Equal(GameWindowStatus.Failed, StatusOf(GameExe));

        _store.Unwritable = false;
        Check();

        Assert.False(window.HasFrame);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
        Assert.Contains(_store.Records, r => r.Handle == 1);
    }

    [Fact]
    public void EnlargedLauncher_LosesToALargerRealWindow()
    {
        var launcher = _desktop.AddWindow(1, 100, GameExe);
        launcher.Rect = (0, 0, 800, 600);
        Check();
        Assert.False(launcher.HasFrame);   // enlarged to 2560 × 1440 now

        // Smaller than the enlarged launcher, larger than its original size
        var real = _desktop.AddWindow(2, 100, GameExe);
        real.Rect = (0, 0, 1920, 1080);
        Check();

        Assert.True(launcher.HasFrame);
        Assert.False(real.HasFrame);

        Check();   // and stays that way, no back and forth
        Assert.True(launcher.HasFrame);
        Assert.False(real.HasFrame);
    }

    [Fact]
    public void ForegroundGame_OnlyWhileBorderless_AndNotPausedOrMinimized()
    {
        _settings = _settings with { Games = [new GameProfile { ExecutableName = GameExe, LockCursor = true }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();

        Assert.True(_tracker.GetForegroundGame(1, _settings)?.LockCursor);
        Assert.Null(_tracker.GetForegroundGame(2, _settings));

        window.Minimized = true;
        Assert.Null(_tracker.GetForegroundGame(1, _settings));

        window.Minimized = false;
        Assert.Null(_tracker.GetForegroundGame(1, _settings with { IsPaused = true }));
    }

    [Fact]
    public void GamesSharingAnExe_AreToldApartByWindowTitle()
    {
        var custom = new PlacementSettings { Mode = PlacementMode.Custom, Custom = new WindowPlacement(1280, 720, 0) };
        var minecraft = new GameProfile { ExecutableName = "javaw.exe", WindowTitleContains = "Minecraft", Placement = custom };
        var other = new GameProfile { ExecutableName = "javaw.exe" };
        _settings = new AppSettings { Games = [other, minecraft] };   // the more specific one wins, whatever the order

        var mc = _desktop.AddWindow(1, 100, "javaw.exe");
        mc.Title = "Minecraft 1.21.4";
        var tool = _desktop.AddWindow(2, 200, "javaw.exe");
        tool.Title = "Some Java tool";

        Check();

        Assert.Equal(1280, mc.Rect.Right - mc.Rect.Left);
        Assert.Equal(2560, tool.Rect.Right - tool.Rect.Left);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(minecraft));
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(other));
    }

    [Fact]
    public void TitleFilter_LeavesOtherWindowsOfTheProgramAlone()
    {
        _settings = new AppSettings { Games = [new GameProfile { ExecutableName = "javaw.exe", WindowTitleContains = "minecraft" }] };
        var tool = _desktop.AddWindow(1, 100, "javaw.exe");
        tool.Title = "Some Java tool";

        Check();

        Assert.True(tool.HasFrame);
        Assert.Empty(_tracker.BuildStatuses());
    }

    [Fact]
    public void ChangedFilter_ThatNoLongerTakesTheWindow_RestoresIt()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Title = "Game";
        Check();
        Assert.False(window.HasFrame);

        _settings = new AppSettings { Games = [_settings.Games[0] with { WindowTitleContains = "Launcher" }] };
        Check();

        Assert.True(window.HasFrame);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void ClassFilter_TakesTheRealWindow_AndLeavesTheLauncherAlone()
    {
        _settings = new AppSettings { Games = [new GameProfile { ExecutableName = "game.exe", WindowClassName = "UnityWndClass" }] };
        var launcher = _desktop.AddWindow(1, 100, "game.exe");
        launcher.ClassName = "LauncherClass";
        launcher.Rect = (100, 100, 2100, 1300);   // the larger one: without the filter it would be the main window
        var real = _desktop.AddWindow(2, 100, "game.exe");
        real.ClassName = "UnityWndClass";

        Check();

        Assert.True(launcher.HasFrame);
        Assert.False(real.HasFrame);
    }

    [Fact]
    public void ClassFilter_WindowThatChangesItsTitle_IsStillTheSameGame()
    {
        _settings = new AppSettings { Games = [new GameProfile { ExecutableName = GameExe, WindowClassName = "UnityWndClass" }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.ClassName = "UnityWndClass";
        window.Title = "Game";
        Check();

        window.Title = "Spiel – Level 3";
        Check();

        Assert.False(window.HasFrame);
        Assert.True(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void ChangedClassFilter_ThatNoLongerTakesTheWindow_RestoresIt()
    {
        _settings = new AppSettings { Games = [new GameProfile { ExecutableName = GameExe, WindowClassName = "UnityWndClass" }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.ClassName = "UnityWndClass";
        Check();
        Assert.False(window.HasFrame);

        _settings = new AppSettings { Games = [_settings.Games[0] with { WindowClassName = "SDL_app" }] };
        Check();

        Assert.True(window.HasFrame);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void TitleFilter_WindowThatChangesItsTitleAfterwards_StaysBorderless()
    {
        _settings = new AppSettings { Games = [new GameProfile { ExecutableName = GameExe, WindowTitleContains = "Minecraft" }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Title = "Minecraft 1.21.4";
        Check();
        Assert.False(window.HasFrame);
        var changes = _desktop.MakeBorderlessCalls;

        window.Title = "Loading world";
        Check();
        Check();

        Assert.False(window.HasFrame);
        Assert.True(_tracker.HasTrackedWindows);
        Assert.Equal(changes, _desktop.MakeBorderlessCalls);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void TitleFilter_WindowThatChangesItsTitleAfterwards_IsStillHandled()
    {
        _settings = new AppSettings { Games = [new GameProfile { ExecutableName = GameExe, WindowTitleContains = "Minecraft" }] };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Title = "Minecraft 1.21.4";
        Check();
        window.Title = "Loading world";
        Check();

        window.HasFrame = true;   // the game puts its frame back
        Check();

        Assert.False(window.HasFrame);
    }

    private static readonly MonitorBounds SecondMonitor = new(3440, 0, 1920, 1080);

    private void UseDisplayTarget(DisplayTarget target, string? displayId = null) =>
        _settings = new AppSettings
        {
            Games = [new GameProfile { ExecutableName = GameExe, Placement = new PlacementSettings { Display = target, DisplayId = displayId } }],
        };

    private static bool IsInside((int Left, int Top, int Right, int Bottom) rect, MonitorBounds monitor) =>
        rect.Left >= monitor.Left && rect.Top >= monitor.Top
        && rect.Right <= monitor.Left + monitor.Width && rect.Bottom <= monitor.Top + monitor.Height;

    [Fact]
    public void SpecificDisplay_PutsTheWindowOnThatDisplay()
    {
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        UseDisplayTarget(DisplayTarget.Specific, "monitor-2");
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();

        Assert.False(window.HasFrame);
        Assert.True(IsInside(window.Rect, SecondMonitor), $"{window.Rect}");
    }

    [Fact]
    public void SpecificDisplay_ThatIsNotConnected_FallsBackToThePrimary_AndMovesWhenItReturns()
    {
        UseDisplayTarget(DisplayTarget.Specific, "monitor-2");
        var window = _desktop.AddWindow(1, 100, GameExe);

        Check();

        Assert.True(IsInside(window.Rect, _desktop.Displays[0].Bounds), $"{window.Rect}");

        // Plugged in again: the setting was kept, so the next check moves the window there
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        Check();

        Assert.True(IsInside(window.Rect, SecondMonitor), $"{window.Rect}");
    }

    [Fact]
    public void CurrentDisplay_KeepsTheWindowOnTheDisplayItIsOn()
    {
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        UseDisplayTarget(DisplayTarget.Current);
        var window = _desktop.AddWindow(1, 100, GameExe);
        _desktop.WindowMonitors[1] = SecondMonitor;

        Check();

        Assert.True(IsInside(window.Rect, SecondMonitor), $"{window.Rect}");
    }

    // ---- the hotkeys: put the game window back, move it to the next display ----

    [Fact]
    public void Release_PutsTheGameWindowBack_AndItStaysBackAcrossChecks()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        var original = window.Rect;
        Check();
        Assert.False(window.HasFrame);

        var result = _tracker.ToggleRelease(1, _settings);
        Check();
        Check();

        Assert.Equal(ReleaseResult.Released, result);
        Assert.Equal(ReleaseResult.Released, _tracker.ConfirmRelease(1, result));
        Assert.True(window.HasFrame);
        Assert.Equal(original, window.Rect);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void ReleaseGame_PutsTheWindowsOfThatGameBack_AndReapplyGameMakesThemBorderlessAgain()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        var gameId = _settings.Games[0].Id;

        var result = _tracker.ReleaseGame(gameId, _settings);
        Check();
        Check();

        Assert.Equal(ReleaseResult.Released, result);
        Assert.True(window.HasFrame);   // and it stays so across checks

        _tracker.ReapplyGame(gameId);
        Check();

        Assert.False(window.HasFrame);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void ReleaseGame_ForAGameWithoutChangedWindow_SaysSo()
    {
        Check();

        Assert.Equal(ReleaseResult.NotAGame, _tracker.ReleaseGame(_settings.Games[0].Id, _settings));
    }

    [Fact]
    public void Release_PressedAgain_MakesTheWindowBorderlessAgain()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.ToggleRelease(1, _settings);
        Check();
        Assert.True(window.HasFrame);

        var result = _tracker.ToggleRelease(1, _settings);
        Check();

        Assert.Equal(ReleaseResult.Reapplied, result);
        Assert.Equal(ReleaseResult.Reapplied, _tracker.ConfirmRelease(1, result));
        Assert.False(window.HasFrame);
        Assert.Equal(GameWindowStatus.Borderless, StatusOf(GameExe));
    }

    [Fact]
    public void Release_IsRefused_ForOtherWindows_AndWhilePaused()
    {
        var other = _desktop.AddWindow(1, 100, "notepad.exe");
        var game = _desktop.AddWindow(2, 200, GameExe);
        Check();

        Assert.Equal(ReleaseResult.NotAGame, _tracker.ToggleRelease(1, _settings));
        Assert.Equal(ReleaseResult.Paused, _tracker.ToggleRelease(2, _settings with { IsPaused = true }));
        Assert.True(other.HasFrame);
        Assert.False(game.HasFrame);
    }

    [Fact]
    public void Release_OfAWindowWithoutAFrame_SaysSo()
    {
        _desktop.AddWindow(1, 100, GameExe, hasFrame: false);
        Check();

        Assert.Equal(ReleaseResult.NoFrame, _tracker.ToggleRelease(1, _settings));
    }

    [Fact]
    public void Release_IsEndedByPause()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.ToggleRelease(1, _settings);

        var paused = _settings with { IsPaused = true };
        _tracker.Reconcile(paused);
        Check();   // resumed

        Assert.False(window.HasFrame);
    }

    [Fact]
    public void Release_OfAWindowThatDoesNotRespond_IsDoneAsSoonAsItResponds_NotChangedAgainMeanwhile()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        window.Hung = true;

        var result = _tracker.ToggleRelease(1, _settings);
        Check();

        Assert.Equal(ReleaseResult.Released, _tracker.ConfirmRelease(1, result));
        Assert.False(window.HasFrame);   // still waiting

        window.Hung = false;
        Check();

        Assert.True(window.HasFrame);
        Assert.False(_tracker.HasTrackedWindows);
    }

    [Fact]
    public void Release_IsForgotten_WhenTheWindowClosesAndAnotherProgramGetsItsNumber()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.ToggleRelease(1, _settings);
        Check();

        window.Exists = false;
        Check();
        var reused = _desktop.AddWindow(1, 300, GameExe);   // another process, same window number
        Check();

        Assert.False(reused.HasFrame);
    }

    [Fact]
    public void MoveToNextDisplay_SendsTheWindowAround_UntilItIsPutBack()
    {
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.True(IsInside(window.Rect, _desktop.Displays[0].Bounds));

        var first = _tracker.MoveToNextDisplay(1, _settings);
        Check();

        Assert.Equal(new MoveDisplayOutcome(MoveDisplayResult.Moved, 2), first);
        Assert.True(IsInside(window.Rect, SecondMonitor), $"{window.Rect}");

        // Now on the second display: the next press goes around to the first one
        _desktop.WindowMonitors[1] = SecondMonitor;
        var second = _tracker.MoveToNextDisplay(1, _settings);
        Check();

        Assert.Equal(new MoveDisplayOutcome(MoveDisplayResult.Moved, 1), second);
        Assert.True(IsInside(window.Rect, _desktop.Displays[0].Bounds), $"{window.Rect}");
    }

    [Fact]
    public void MoveToNextDisplay_GoesLeftToRight_NotByDisplayNumber()
    {
        // Display 1 is the one at the right, display 2 sits at its left
        var left = new MonitorBounds(-1920, 0, 1920, 1080);
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, left, IsPrimary: false));
        _tracker.RefreshDisplays();
        _desktop.AddWindow(1, 100, GameExe);
        _desktop.WindowMonitors[1] = left;
        Check();

        var outcome = _tracker.MoveToNextDisplay(1, _settings);

        Assert.Equal(new MoveDisplayOutcome(MoveDisplayResult.Moved, 1), outcome);
    }

    [Fact]
    public void MoveToNextDisplay_WhenThatDisplayIsUnplugged_GoesBackToTheConfiguredDisplay()
    {
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.MoveToNextDisplay(1, _settings);
        Check();
        Assert.True(IsInside(window.Rect, SecondMonitor));

        _desktop.Displays.RemoveAt(1);
        _desktop.WindowMonitors[1] = _desktop.Displays[0].Bounds;
        _tracker.RefreshDisplays();
        Check();
        // Plugged in again: the window stays where the settings say, the choice of the hotkey is gone
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        Check();

        Assert.True(IsInside(window.Rect, _desktop.Displays[0].Bounds), $"{window.Rect}");
    }

    [Fact]
    public void MoveToNextDisplay_IsNotSaved_PauseAndResumeGoBackToThePlacement()
    {
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, SecondMonitor, IsPrimary: false));
        _tracker.RefreshDisplays();
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        _tracker.MoveToNextDisplay(1, _settings);
        Check();
        Assert.True(IsInside(window.Rect, SecondMonitor));

        _tracker.Reconcile(_settings with { IsPaused = true });
        Check();

        Assert.False(window.HasFrame);
        Assert.True(IsInside(window.Rect, _desktop.Displays[0].Bounds), $"{window.Rect}");
    }

    [Fact]
    public void MoveToNextDisplay_IsRefused_WithOneDisplay_ForOtherWindows_AndWhilePaused()
    {
        _desktop.AddWindow(1, 100, GameExe);
        _desktop.AddWindow(2, 200, "notepad.exe");
        Check();

        Assert.Equal(MoveDisplayResult.OnlyOneDisplay, _tracker.MoveToNextDisplay(1, _settings).Result);
        Assert.Equal(MoveDisplayResult.NotAGame, _tracker.MoveToNextDisplay(2, _settings).Result);
        Assert.Equal(MoveDisplayResult.Paused, _tracker.MoveToNextDisplay(1, _settings with { IsPaused = true }).Result);
    }

    [Fact]
    public void ResetFightLimits_AlsoEndsTheWaitAfterAFight_ForReapplyNow()
    {
        // The same call the "apply now" hotkey makes, see ResetFightLimits_EndsAFightPause
        var window = _desktop.AddWindow(1, 100, GameExe);
        Check();
        Assert.False(window.HasFrame);

        _tracker.ResetFightLimits();
        window.HasFrame = true;   // the game put its frame back
        Check();

        Assert.False(window.HasFrame);
    }

    [Fact]
    public void PathFilter_OnlyTakesThatFile()
    {
        var game = new GameProfile
        {
            ExecutableName = GameExe,
            ExecutablePath = FakeDesktop.GamesFolder + GameExe,
            MatchExecutablePath = true,
        };
        _settings = new AppSettings { Games = [game] };
        var copy = _desktop.AddWindow(1, 100, GameExe);
        copy.Folder = @"D:\Backup\";
        var real = _desktop.AddWindow(2, 200, GameExe);

        Check();

        Assert.True(copy.HasFrame);
        Assert.False(real.HasFrame);
    }

    [Fact]
    public void GameSize_KeepsTheInnerSize_Centered_AndFollowsTheGame()
    {
        _settings = new AppSettings { DefaultPlacement = new PlacementSettings { Mode = PlacementMode.GameSize }, Games = _settings.Games };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Rect = (100, 100, 100 + 1920 + 16, 100 + 1080 + 39);   // 1920 × 1080 inside its frame

        Check();
        Assert.Equal((760, 180, 2680, 1260), window.Rect);

        // A new resolution picked in the game: the window gets that size, we center it again
        window.Rect = (760, 180, 760 + 2560, 180 + 1440);
        Check();
        Assert.Equal((440, 0, 3000, 1440), window.Rect);

        Check();
        Assert.Equal(2, _desktop.MakeBorderlessCalls);   // and then leave it alone
    }

    [Fact]
    public void OneOffWindow_IsMadeBorderless_AndRestoredByTheHotkeyAgain()
    {
        var window = _desktop.AddWindow(5, 500, "notepad.exe");
        var original = window.Rect;

        Assert.Equal(OneOffResult.Added, _tracker.ToggleOneOff(5, _settings));
        Check();
        Assert.False(window.HasFrame);
        Assert.Empty(_tracker.BuildStatuses());   // no game to show it under

        Check();
        Assert.False(window.HasFrame);   // kept, although no game takes it

        Assert.Equal(OneOffResult.Restored, _tracker.ToggleOneOff(5, _settings));
        Assert.True(window.HasFrame);
        Assert.Equal(original, window.Rect);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneOffWindow_HasItsMovesWatched_LikeAGame(bool withGames)
    {
        _desktop.AddWindow(1, 100, GameExe);
        _desktop.AddWindow(5, 500, "notepad.exe");
        var settings = withGames ? _settings : _settings with { Games = [] };

        _tracker.ToggleOneOff(5, settings);
        var watched = _tracker.Reconcile(settings);

        Assert.Contains(500u, watched);
        Assert.Equal(withGames, watched.Contains(100u));

        // Put back by the hotkey: nothing to watch for it anymore
        _tracker.ToggleOneOff(5, settings);
        Assert.DoesNotContain(500u, _tracker.Reconcile(settings));
    }

    [Fact]
    public void OneOff_DoesNotFollowAReusedHandle_IntoAnotherProgram()
    {
        var first = _desktop.AddWindow(5, 500, "notepad.exe");
        _tracker.ToggleOneOff(5, _settings);
        Check();
        Assert.False(first.HasFrame);

        // Closed without a "destroyed" event, and Windows hands the number to another program's window
        first.Exists = false;
        var other = _desktop.AddWindow(5, 600, "other.exe");
        Check();
        Check();

        Assert.True(other.HasFrame);
    }

    [Fact]
    public void OneOff_ReportsAccessDenied_AndGivesUp()
    {
        var window = _desktop.AddWindow(5, 500, "admin.exe");
        window.AccessDenied = true;

        var result = _tracker.ToggleOneOff(5, _settings);
        Check();

        Assert.Equal(OneOffResult.AccessDenied, _tracker.ConfirmOneOff(5, result));
        Assert.False(_tracker.HasTrackedWindows);

        // Not tried again: the next press is a fresh attempt, not a "put back"
        window.AccessDenied = false;
        Check();
        Assert.True(window.HasFrame);
        Assert.Equal(OneOffResult.Added, _tracker.ToggleOneOff(5, _settings));
    }

    [Fact]
    public void OneOff_ConfirmsWhatWorked()
    {
        _desktop.AddWindow(5, 500, "notepad.exe");

        var added = _tracker.ToggleOneOff(5, _settings);
        Check();
        Assert.Equal(OneOffResult.Added, _tracker.ConfirmOneOff(5, added));

        var restored = _tracker.ToggleOneOff(5, _settings);
        Check();
        Assert.Equal(OneOffResult.Restored, _tracker.ConfirmOneOff(5, restored));
    }

    [Fact]
    public void OneOffWindow_IsForgottenByPause()
    {
        var window = _desktop.AddWindow(5, 500, "notepad.exe");
        _tracker.ToggleOneOff(5, _settings);
        Check();

        _settings = _settings with { IsPaused = true };
        Check();
        Assert.True(window.HasFrame);

        _settings = _settings with { IsPaused = false };
        Check();
        Assert.True(window.HasFrame);
    }

    [Fact]
    public void OneOff_IsRefused_ForGameWindows_FramelessWindows_AndWhilePaused()
    {
        _desktop.AddWindow(1, 100, GameExe);
        _desktop.AddWindow(2, 200, "video.exe", hasFrame: false);
        _desktop.AddWindow(3, 300, "notepad.exe");

        Assert.Equal(OneOffResult.AlreadyAGame, _tracker.ToggleOneOff(1, _settings));
        Assert.Equal(OneOffResult.NoFrame, _tracker.ToggleOneOff(2, _settings));
        Assert.Equal(OneOffResult.Paused, _tracker.ToggleOneOff(3, _settings with { IsPaused = true }));
    }

    [Fact]
    public void IsGameWindow_MatchesEnabledGamesOnly()
    {
        _desktop.AddWindow(1, 100, GameExe);
        _desktop.AddWindow(2, 200, "other.exe");

        Assert.True(_tracker.IsGameWindow(1, _settings));
        Assert.False(_tracker.IsGameWindow(2, _settings));
        Assert.False(_tracker.IsGameWindow(3, _settings));
    }

    [Fact]
    public void IsGameWindow_WhenPausedOrNoGameIsEnabled_IsFalse()
    {
        _desktop.AddWindow(1, 100, GameExe);

        Assert.False(_tracker.IsGameWindow(1, _settings with { IsPaused = true }));
        Assert.False(_tracker.IsGameWindow(1, _settings with { Games = [] }));
        Assert.False(_tracker.IsGameWindow(1, _settings with { Games = [new GameProfile { ExecutableName = GameExe, Enabled = false }] }));
        Assert.True(_tracker.IsGameWindow(1, _settings));
    }

    [Fact]
    public void IsGameWindow_OfOurOwnProcess_IsFalse()
    {
        _desktop.AddWindow(1, (uint)Environment.ProcessId, GameExe);

        Assert.False(_tracker.IsGameWindow(1, _settings));
    }

    [Fact]
    public void GameSize_WithAMenuBar_DoesNotShrinkTheWindowOnEveryCheck()
    {
        _settings = new AppSettings { DefaultPlacement = new PlacementSettings { Mode = PlacementMode.GameSize }, Games = _settings.Games };
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.MenuHeight = 20;   // stays after the frame is gone: the inner area is 20 px shorter than the window
        window.Rect = (100, 100, 100 + 1920 + 16, 100 + 1080 + 39 + 20);   // 1920 × 1080 inside its frame

        Check();
        Assert.Equal((760, 180, 2680, 1260), window.Rect);

        Check();
        Check();
        Check();

        Assert.Equal((760, 180, 2680, 1260), window.Rect);
        Assert.Equal(1, _desktop.MakeBorderlessCalls);
    }

    [Fact]
    public void RefusedWindow_IsNotWrittenToDiskOnEveryCheck()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.AccessDenied = true;   // an elevated game: nothing will ever be changed, so there is nothing to record

        Check();
        var afterFirstCheck = _store.SaveCalls;   // the very first write always happens: the file's state isn't known yet
        Check();
        Check();

        Assert.Equal(afterFirstCheck, _store.SaveCalls);
        Assert.Empty(_store.Records);
    }

    [Fact]
    public void WindowSeenWhileMinimized_ThatThenGoesFramelessBeforeItIsChanged_IsLeftAlone()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Minimized = true;
        Check();   // seen, not changed yet

        // Opened again, but in the game's own fullscreen mode by now
        window.Minimized = false;
        window.HasFrame = false;
        var before = window.Rect;
        Check();

        Assert.Equal(0, _desktop.MakeBorderlessCalls);
        Assert.Equal(before, window.Rect);
        Assert.Equal(GameWindowStatus.NoFrame, StatusOf(GameExe));
    }

    [Fact]
    public void WindowSeenWhileHung_ThatWasResizedMeanwhile_IsRestoredToItsSizeFromBeforeOurChange()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        window.Hung = true;
        Check();   // seen while loading, with its start-up size

        window.Hung = false;
        window.Rect = (200, 200, 1000, 800);   // finished loading, took its real size
        Check();
        Assert.False(window.HasFrame);

        _settings = _settings with { IsPaused = true };
        Check();

        Assert.True(window.HasFrame);
        Assert.Equal((200, 200, 1000, 800), window.Rect);
    }

    [Fact]
    public void Reconcile_AfterExitBegan_DoesNotChangeWindowsAgain()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        _tracker.BeginExit();
        Check();

        Assert.True(window.HasFrame);
        Assert.Equal(0, _desktop.MakeBorderlessCalls);
    }
}
