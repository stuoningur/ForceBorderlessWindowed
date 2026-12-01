using System.Globalization;
using System.IO;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;

using Microsoft.Extensions.Logging.Abstractions;

namespace ForceBorderlessWindowed.Tests;

/// <summary>What each global hotkey does once it was pressed: the settings it saves, the sound and the message over the game.</summary>
public class HotkeyActionsTests
{
    private sealed class FakeOverlay : IGameOverlay
    {
        public List<(string Message, OverlayKind Kind)> Shown { get; } = [];

        public (string Message, OverlayKind Kind) Last => Shown[^1];

        public void Show(string message, OverlayKind kind) => Shown.Add((message, kind));
    }

    private sealed class FakeSounds : IHotkeySounds
    {
        public List<string> Played { get; } = [];

        public void Success() => Played.Add("success");

        public void Failure() => Played.Add("failure");
    }

    [Fact]
    public void AccessDeniedFormat_WhenTheAppIsElevated_DoesNotBlameMissingAdministratorRights()
    {
        Assert.Same(Formats.Overlay_OneOffAccessDeniedElevated, HotkeyActions.AccessDeniedFormat(appIsElevated: true));
        Assert.Same(Formats.Overlay_OneOffAccessDenied, HotkeyActions.AccessDeniedFormat(appIsElevated: false));
    }

    private sealed class FakeForeground : IForegroundProgramFinder
    {
        public (nint Window, RunningProgram Program)? Current { get; set; }

        public (nint Window, RunningProgram Program)? Find() => Current;
    }

    /// <summary>The watcher's commands, answering at once with what a test says.</summary>
    private sealed class FakeCommands : IGameWindowCommands
    {
        public OneOffResult OneOff { get; set; } = OneOffResult.Added;

        public ReapplyResult Reapply { get; set; } = ReapplyResult.Done;

        public ReleaseResult Release { get; set; } = ReleaseResult.Released;

        public MoveDisplayOutcome Move { get; set; } = new(MoveDisplayResult.Moved, 2);

        public List<nint> Windows { get; } = [];

        public void ToggleOneOff(nint windowHandle, Action<OneOffResult> done)
        {
            Windows.Add(windowHandle);
            done(OneOff);
        }

        public void ReapplyNow(Action<ReapplyResult> done) => done(Reapply);

        public EffectToggleOutcome Effect { get; set; } = new(EffectToggleResult.Toggled, true);

        public void MoveToPreviousDisplay(nint windowHandle, Action<MoveDisplayOutcome> done) => done(Move);

        public void ToggleEffect(nint windowHandle, GameEffect effect, Action<EffectToggleOutcome> done)
        {
            Windows.Add(windowHandle);
            done(Effect);
        }

        public void ReleaseGame(Guid gameId, Action<ReleaseResult> done) => done(Release);

        public void ReapplyGame(Guid gameId, Action<ReapplyResult> done) => done(Reapply);

        public void ToggleForegroundGame(nint windowHandle, Action<ReleaseResult> done)
        {
            Windows.Add(windowHandle);
            done(Release);
        }

        public void MoveToNextDisplay(nint windowHandle, Action<MoveDisplayOutcome> done)
        {
            Windows.Add(windowHandle);
            done(Move);
        }
    }

    /// <summary>Settings that can't be saved: a locked file, a refused folder.</summary>
    private sealed class LockedSettings(AppSettings initial) : ISettingsService
    {
        public AppSettings Current { get; } = initial;

        public SettingsLoadProblem? LoadProblem => null;

        public string? ActiveLanguage => Current.Language;

        public string SettingsFolder => @"C:\Settings";

        public void Save(AppSettings settings) => throw new IOException("locked");

        public void Update(Func<AppSettings, AppSettings> change) => throw new IOException("locked");

        public event EventHandler? SettingsChanged { add { } remove { } }
    }

    private readonly FakeOverlay _overlay = new();
    private readonly FakeSounds _sounds = new();
    private readonly FakeForeground _foreground = new();
    private readonly FakeCommands _commands = new();
    private FakeSettingsService _settings = new(new AppSettings());
    private HotkeyActions _actions;

    public HotkeyActionsTests() => _actions = Build(_settings);

    private HotkeyActions Build(ISettingsService settings) =>
        new(settings, new NoIcons(), _commands, _overlay, _sounds, _foreground, NullLogger<HotkeyActions>.Instance);

    private void Use(AppSettings settings)
    {
        _settings = new FakeSettingsService(settings);
        _actions = Build(_settings);
    }

    private static RunningProgram Program(string exe = "game.exe", string title = "The Game", string windowClass = "UnityWndClass") =>
        new(100, exe, title, @"C:\Games\" + exe, WindowHandle: 0, WindowClassName: windowClass);

    private void ForegroundIs(RunningProgram program) => _foreground.Current = (42, program);

    private static string Text(System.Text.CompositeFormat format, string name) =>
        string.Format(CultureInfo.CurrentCulture, format, name);

    // ---- pause ----

    [Fact]
    public void TogglePause_PausesAndResumes_WithAMessageEachTime()
    {
        _actions.Run(HotkeyAction.TogglePause);

        Assert.True(_settings.Current.IsPaused);
        Assert.Equal((Strings.Overlay_Paused, OverlayKind.Info), _overlay.Last);

        _actions.Run(HotkeyAction.TogglePause);

        Assert.False(_settings.Current.IsPaused);
        Assert.Equal((Strings.Overlay_Resumed, OverlayKind.Success), _overlay.Last);
    }

    [Fact]
    public void TogglePause_WhenTheSettingsCannotBeSaved_SaysSoOverTheGame_NotWithADialog()
    {
        _actions = Build(new LockedSettings(new AppSettings()));

        _actions.Run(HotkeyAction.TogglePause);

        Assert.Equal((Strings.Overlay_NotSaved, OverlayKind.Warning), _overlay.Last);
        Assert.Equal(["failure"], _sounds.Played);
    }

    // ---- add the game in the foreground ----

    [Fact]
    public void AddForegroundGame_AddsTheProgram_SavesAtOnce_AndSaysSo()
    {
        ForegroundIs(Program());

        _actions.Run(HotkeyAction.AddForegroundGame);

        var added = Assert.Single(_settings.Current.Games);
        Assert.Equal("game.exe", added.ExecutableName);
        Assert.Equal(@"C:\Games\game.exe", added.ExecutablePath);
        Assert.Equal((Text(Formats.Overlay_Added, "The Game"), OverlayKind.Success), _overlay.Last);   // no version info: the title names it
        Assert.Equal(["success"], _sounds.Played);
    }

    [Fact]
    public void AddForegroundGame_WhilePaused_SaysNothingHappensYet()
    {
        Use(new AppSettings { IsPaused = true });
        ForegroundIs(Program());

        _actions.Run(HotkeyAction.AddForegroundGame);

        Assert.Single(_settings.Current.Games);
        Assert.Equal((Text(Formats.Overlay_AddedPaused, "The Game"), OverlayKind.Success), _overlay.Last);
    }

    [Fact]
    public void AddForegroundGame_ForAProgramThatIsAlreadyAGame_AddsNothing_AndStillSoundsFine()
    {
        Use(new AppSettings { Games = [new GameProfile { ExecutableName = "game.exe", DisplayName = "My Game", Enabled = false }] });
        ForegroundIs(Program());

        _actions.Run(HotkeyAction.AddForegroundGame);

        Assert.Single(_settings.Current.Games);
        Assert.Equal((Text(Formats.Overlay_AlreadyAddedOff, "My Game"), OverlayKind.Info), _overlay.Last);
        Assert.Equal(["success"], _sounds.Played);   // it is in the list, which is what was wanted
    }

    [Fact]
    public void AddForegroundGame_WithTwoProfilesTakingIt_NamesTheOneTheWatcherApplies()
    {
        Use(new AppSettings
        {
            Games =
            [
                new GameProfile { ExecutableName = "game.exe", DisplayName = "General" },
                new GameProfile { ExecutableName = "game.exe", DisplayName = "Specific", WindowClassName = "GLFW30" },
            ],
        });
        ForegroundIs(Program("game.exe", windowClass: "GLFW30"));

        _actions.Run(HotkeyAction.AddForegroundGame);

        Assert.Equal((Text(Formats.Overlay_AlreadyAdded, "Specific"), OverlayKind.Info), _overlay.Last);
    }

    [Fact]
    public void AddForegroundGame_ForTheSameExeWithAnotherWindowClass_IsANewGame()
    {
        Use(new AppSettings { Games = [new GameProfile { ExecutableName = "javaw.exe", WindowClassName = "SunAwtFrame" }] });
        ForegroundIs(Program("javaw.exe", windowClass: "GLFW30"));

        _actions.Run(HotkeyAction.AddForegroundGame);

        Assert.Equal(2, _settings.Current.Games.Count);
    }

    [Fact]
    public void AddForegroundGame_WhenTheSettingsCannotBeSaved_AddsNothing_AndSaysSo()
    {
        _actions = Build(new LockedSettings(new AppSettings()));
        ForegroundIs(Program());

        _actions.Run(HotkeyAction.AddForegroundGame);

        Assert.Equal((Strings.Overlay_NotSaved, OverlayKind.Warning), _overlay.Last);
        Assert.Equal(["failure"], _sounds.Played);
    }

    [Theory]
    [InlineData(HotkeyAction.AddForegroundGame)]
    [InlineData(HotkeyAction.ApplyToForeground)]
    [InlineData(HotkeyAction.ToggleForegroundGame)]
    [InlineData(HotkeyAction.MoveToNextDisplay)]
    [InlineData(HotkeyAction.MoveToPreviousDisplay)]
    [InlineData(HotkeyAction.ToggleLockCursor)]
    [InlineData(HotkeyAction.ToggleHideTaskbar)]
    [InlineData(HotkeyAction.ToggleBlackBackground)]
    public void WithoutAUsableForegroundWindow_ItSaysSo_WithTheFailureSound(HotkeyAction action)
    {
        _foreground.Current = null;

        _actions.Run(action);

        Assert.Equal((Strings.Overlay_NoProgram, OverlayKind.Warning), _overlay.Last);
        Assert.Equal(["failure"], _sounds.Played);
        Assert.Empty(_commands.Windows);
        Assert.Empty(_settings.Current.Games);
    }

    // ---- one-off borderless ----

    [Theory]
    [InlineData(OneOffResult.Added, OverlayKind.Success, "success")]
    [InlineData(OneOffResult.Restored, OverlayKind.Success, "success")]
    [InlineData(OneOffResult.AlreadyAGame, OverlayKind.Info, "success")]
    [InlineData(OneOffResult.NoFrame, OverlayKind.Warning, "failure")]
    [InlineData(OneOffResult.AccessDenied, OverlayKind.Warning, "failure")]
    [InlineData(OneOffResult.Failed, OverlayKind.Warning, "failure")]
    [InlineData(OneOffResult.Paused, OverlayKind.Warning, "failure")]
    public void ApplyToForeground_AnswersWithTheMatchingSoundAndMessage(OneOffResult result, OverlayKind kind, string sound)
    {
        ForegroundIs(Program());
        _commands.OneOff = result;

        _actions.Run(HotkeyAction.ApplyToForeground);

        Assert.Equal(kind, _overlay.Last.Kind);
        Assert.Equal([sound], _sounds.Played);
        Assert.Contains("game.exe", _overlay.Last.Message);   // names the program
        Assert.Equal([42], _commands.Windows);
    }

    // ---- apply now ----

    [Theory]
    [InlineData(ReapplyResult.Done, OverlayKind.Success, "success")]
    [InlineData(ReapplyResult.NothingRunning, OverlayKind.Info, "success")]
    [InlineData(ReapplyResult.Paused, OverlayKind.Warning, "failure")]
    public void ReapplyNow_AnswersWithTheMatchingSoundAndMessage(ReapplyResult result, OverlayKind kind, string sound)
    {
        _commands.Reapply = result;

        _actions.Run(HotkeyAction.ReapplyNow);

        Assert.Equal(kind, _overlay.Last.Kind);
        Assert.Equal([sound], _sounds.Played);
    }

    [Fact]
    public void ReapplyNow_NeedsNoForegroundWindow()
    {
        _foreground.Current = null;

        _actions.Run(HotkeyAction.ReapplyNow);

        Assert.Equal((Strings.Overlay_Reapplied, OverlayKind.Success), _overlay.Last);
    }

    // ---- put the game window back ----

    [Theory]
    [InlineData(ReleaseResult.Released, OverlayKind.Success, "success")]
    [InlineData(ReleaseResult.Reapplied, OverlayKind.Success, "success")]
    [InlineData(ReleaseResult.NotAGame, OverlayKind.Warning, "failure")]
    [InlineData(ReleaseResult.NoFrame, OverlayKind.Warning, "failure")]
    [InlineData(ReleaseResult.AccessDenied, OverlayKind.Warning, "failure")]
    [InlineData(ReleaseResult.Failed, OverlayKind.Warning, "failure")]
    [InlineData(ReleaseResult.Paused, OverlayKind.Warning, "failure")]
    public void ToggleForegroundGame_AnswersWithTheMatchingSoundAndMessage(ReleaseResult result, OverlayKind kind, string sound)
    {
        ForegroundIs(Program());
        _commands.Release = result;

        _actions.Run(HotkeyAction.ToggleForegroundGame);

        Assert.Equal(kind, _overlay.Last.Kind);
        Assert.Equal([sound], _sounds.Played);
        Assert.Contains("game.exe", _overlay.Last.Message);
        Assert.Equal([42], _commands.Windows);
    }

    // ---- next display ----

    [Fact]
    public void MoveToNextDisplay_NamesTheGameAndTheDisplay()
    {
        ForegroundIs(Program());
        _commands.Move = new MoveDisplayOutcome(MoveDisplayResult.Moved, 3);

        _actions.Run(HotkeyAction.MoveToNextDisplay);

        Assert.Equal(OverlayKind.Success, _overlay.Last.Kind);
        Assert.Contains("game.exe", _overlay.Last.Message);
        Assert.Contains("3", _overlay.Last.Message);
    }

    [Theory]
    [InlineData(MoveDisplayResult.OnlyOneDisplay)]
    [InlineData(MoveDisplayResult.NotAGame)]
    [InlineData(MoveDisplayResult.Paused)]
    public void MoveToNextDisplay_WhenItIsNotPossible_IsAWarningWithTheFailureSound(MoveDisplayResult result)
    {
        ForegroundIs(Program());
        _commands.Move = new MoveDisplayOutcome(result);

        _actions.Run(HotkeyAction.MoveToNextDisplay);

        Assert.Equal(OverlayKind.Warning, _overlay.Last.Kind);
        Assert.Equal(["failure"], _sounds.Played);
    }

    // ---- settings ----

    [Fact]
    public void WithSoundsTurnedOff_ThereIsNoSound_ButTheMessageStays()
    {
        Use(new AppSettings { Hotkeys = new HotkeySettings { PlaySounds = false } });
        _commands.Reapply = ReapplyResult.Done;

        _actions.Run(HotkeyAction.ReapplyNow);
        _foreground.Current = null;
        _actions.Run(HotkeyAction.AddForegroundGame);

        Assert.Empty(_sounds.Played);
        Assert.Equal(2, _overlay.Shown.Count);
    }

    [Theory]
    [InlineData(HotkeyAction.Save)]
    [InlineData(HotkeyAction.RemoveGame)]
    public void WindowShortcuts_AreNotGlobalHotkeys_NothingHappens(HotkeyAction action)
    {
        _actions.Run(action);

        Assert.Empty(_overlay.Shown);
        Assert.Empty(_sounds.Played);
    }
}
