using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;

using Microsoft.Extensions.Logging.Abstractions;

namespace ForceBorderlessWindowed.Tests;

/// <summary>
/// The real watcher thread (its own dispatcher, timers and window event hooks) on a fake desktop: when it checks, how it
/// reacts to saves and pause, and the hotkey commands. The tracker's own rules are tested in <see cref="WindowTrackerTests"/>.
/// </summary>
public sealed class GameWindowWatcherTests : IAsyncDisposable
{
    private const string GameExe = "game.exe";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private sealed class FakeEffects : IForegroundEffects
    {
        public int Leftovers { get; private set; }

        public bool Stopped { get; private set; }

        public bool IsActive => false;

        public void Update(nint gameWindow, bool lockCursor, bool hideTaskbar, bool blackBackground, bool preventSleep = false, int backdropOpacity = 100, bool dimOtherDisplays = false)
        {
        }

        public void UpdateMute(IReadOnlySet<uint> processIds)
        {
        }

        public void Stop() => Stopped = true;

        public void UndoLeftovers() => Leftovers++;
    }

    private readonly FakeDesktop _desktop = new();
    private readonly FakeSettingsService _settings;
    private readonly FakeEffects _effects = new();
    private readonly GameWindowWatcher _watcher;
    private readonly GameProfile _game = new() { ExecutableName = GameExe };
    private bool _started;

    public GameWindowWatcherTests()
    {
        _settings = new FakeSettingsService(new AppSettings { Games = [_game] });
        var tracker = new WindowTracker(_desktop, _desktop, _desktop, _desktop, new FakeChangedWindowsStore(), new FakeTime(),
            NullLogger<WindowTracker>.Instance);
        _watcher = new GameWindowWatcher(_settings, tracker, _effects, NullLogger<GameWindowWatcher>.Instance,
            pollInterval: TimeSpan.FromMilliseconds(100));
    }

    public async ValueTask DisposeAsync()
    {
        if (_started)
        {
            await _watcher.StopAsync(CancellationToken.None);
        }
    }

    private async Task StartAsync()
    {
        await _watcher.StartAsync(CancellationToken.None);
        _started = true;
    }

    private static async Task WaitFor(Func<bool> condition, string what)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!condition())
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started) > Timeout)
            {
                Assert.Fail($"Timed out waiting for: {what}");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>The result of a command, which the watcher thread reports through its callback.</summary>
    private static async Task<T> Result<T>(Action<Action<T>> command)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        command(done.SetResult);
        return await done.Task.WaitAsync(Timeout);
    }

    [Fact]
    public async Task Start_ChangesAGameThatIsAlreadyRunning_PublishesItsStatus_AndUndoesLeftoversOfACrash()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);

        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the window to be made borderless");

        Assert.Equal(1, _effects.Leftovers);
        await WaitFor(() => _watcher.GetStatuses().GetValueOrDefault(_game.Id) == GameWindowStatus.Borderless, "the status");
    }

    [Fact]
    public async Task Start_TellsTheUiWhenTheStatusChanges()
    {
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _watcher.StatusesChanged += (_, _) => changed.TrySetResult();
        _desktop.AddWindow(1, 100, GameExe);

        await StartAsync();

        await changed.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SavingNewSettings_IsAppliedRightAway_WithoutWaitingForThePoll()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the first change");
        var custom = new PlacementSettings { Mode = PlacementMode.Custom, Custom = new WindowPlacement(1280, 720, 0) };

        _settings.Save(_settings.Current with { Games = [_game with { Placement = custom }] });

        await WaitFor(() => window.Rect.Right - window.Rect.Left == 1280, "the new size");
    }

    [Fact]
    public async Task Pause_PutsTheWindowBack_AndResumeMakesItBorderlessAgain()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the first change");

        _settings.Save(_settings.Current with { IsPaused = true });
        await WaitFor(() => window.HasFrame, "the window to be put back");

        _settings.Save(_settings.Current with { IsPaused = false });
        await WaitFor(() => !window.HasFrame, "the window to be changed again");
    }

    [Fact]
    public async Task ANewGameWindow_IsFoundByThePoll_WithoutAnyEvent()
    {
        await StartAsync();
        await WaitFor(() => _watcher.GetStatuses().Count == 0, "the first check");

        var window = _desktop.AddWindow(1, 100, GameExe);   // no window event reaches the watcher in the test

        // The poll is every 5 seconds: slower than the other tests, but it is the safety net that matters here
        await WaitFor(() => !window.HasFrame, "the poll to find the window");
    }

    [Fact]
    public async Task ReapplyNow_ChecksAtOnce_AndSaysWhetherAnythingWasThere()
    {
        await StartAsync();
        await WaitFor(() => _watcher.GetStatuses().Count == 0, "the first check");

        Assert.Equal(ReapplyResult.NothingRunning, await Result<ReapplyResult>(_watcher.ReapplyNow));

        var window = _desktop.AddWindow(1, 100, GameExe);
        Assert.Equal(ReapplyResult.Done, await Result<ReapplyResult>(_watcher.ReapplyNow));
        Assert.False(window.HasFrame);   // done before the answer

        _settings.Save(_settings.Current with { IsPaused = true });
        Assert.Equal(ReapplyResult.Paused, await Result<ReapplyResult>(_watcher.ReapplyNow));
    }

    [Fact]
    public async Task ToggleForegroundGame_PutsTheWindowBack_ThenMakesItBorderlessAgain()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the first change");

        var first = await Result<ReleaseResult>(done => _watcher.ToggleForegroundGame(1, done));
        Assert.Equal(ReleaseResult.Released, first);
        Assert.True(window.HasFrame);

        var second = await Result<ReleaseResult>(done => _watcher.ToggleForegroundGame(1, done));
        Assert.Equal(ReleaseResult.Reapplied, second);
        Assert.False(window.HasFrame);
    }

    [Fact]
    public async Task ToggleForegroundGame_OnAWindowThatIsNoGame_SaysSo()
    {
        var other = _desktop.AddWindow(1, 100, "notepad.exe");
        await StartAsync();
        await WaitFor(() => _watcher.GetStatuses().Count == 0, "the first check");

        Assert.Equal(ReleaseResult.NotAGame, await Result<ReleaseResult>(done => _watcher.ToggleForegroundGame(1, done)));
        Assert.True(other.HasFrame);
    }

    [Fact]
    public async Task MoveToNextDisplay_MovesTheWindow_AndRefusesWithOneDisplay()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the first change");

        var one = await Result<MoveDisplayOutcome>(done => _watcher.MoveToNextDisplay(1, done));
        Assert.Equal(MoveDisplayResult.OnlyOneDisplay, one.Result);

        var second = new MonitorBounds(3440, 0, 1920, 1080);
        _desktop.Displays.Add(new DisplayInfo("monitor-2", "Monitor 2", 2, second, IsPrimary: false));
        _settings.Save(_settings.Current);   // any save: the next check looks at the displays again

        // The poll refreshes the displays: wait until the watcher knows the second one
        await WaitFor(() => TryMove().Result is MoveDisplayResult.Moved, "the move to the second display");

        await WaitFor(() => window.Rect.Left >= second.Left, "the window on the second display");

        MoveDisplayOutcome TryMove() => Result<MoveDisplayOutcome>(done => _watcher.MoveToNextDisplay(1, done)).GetAwaiter().GetResult();
    }

    [Fact]
    public async Task Stop_PutsEveryWindowBack_ReleasesTheEffects_AndStopsReactingToSaves()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the first change");

        await _watcher.StopAsync(CancellationToken.None);
        _started = false;

        Assert.True(window.HasFrame);
        Assert.True(_effects.Stopped);

        // No longer subscribed: a save doesn't reach the stopped watcher (nothing happens, nothing throws)
        _settings.Save(_settings.Current with { IsPaused = false });
        Assert.True(window.HasFrame);
    }

    [Fact]
    public async Task Stop_WhileThePollRunsOften_NeverMakesTheWindowBorderlessAgain()
    {
        var window = _desktop.AddWindow(1, 100, GameExe);
        await StartAsync();
        await WaitFor(() => !window.HasFrame, "the first change");

        await _watcher.StopAsync(CancellationToken.None);
        _started = false;

        // The poll runs every 100 ms: a check that was already queued must not undo the restore
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Assert.True(window.HasFrame);
    }

    [Fact]
    public async Task CommandsBeforeTheWatcherStarted_AreIgnoredQuietly()
    {
        var called = false;

        _watcher.ReapplyNow(_ => called = true);
        _watcher.ToggleForegroundGame(1, _ => called = true);
        _watcher.MoveToNextDisplay(1, _ => called = true);
        await Task.Delay(50, TestContext.Current.CancellationToken);

        Assert.False(called);
    }
}
