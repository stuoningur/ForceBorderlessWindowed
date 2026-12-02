using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;

using Windows.Win32.Foundation;

namespace ForceBorderlessWindowed.Tests;

/// <summary>Mouse lock, taskbar hiding and the black background while a game is in the foreground.</summary>
public class ForegroundEffectsTests
{
    private const nint GameHandle = 100;
    private static readonly HWND Game = new(GameHandle);
    private static readonly HWND Taskbar1 = new(901);
    private static readonly HWND Taskbar2 = new(902);
    private static readonly RECT GameRect = new(440, 0, 3000, 1440);

    private readonly FakeScreen _shell = new();
    private readonly FakeStateStore _store = new();
    private readonly List<FakeBackdrop> _backdrops = [];
    private readonly FakeAudio _audio = new();
    private readonly ForegroundEffects _effects;

    /// <summary>The volume mixer: which processes are muted now, and every request in order.</summary>
    private sealed class FakeAudio : IProcessAudio
    {
        public HashSet<uint> Muted { get; } = [];

        public List<string> Requests { get; } = [];

        public List<uint> UnmutedAll { get; } = [];

        public void SetMuted(uint processId, bool muted)
        {
            Requests.Add($"{(muted ? "mute" : "unmute")} {processId}");
            _ = muted ? Muted.Add(processId) : Muted.Remove(processId);
        }

        public void UnmuteAll(IEnumerable<uint> processIds) => UnmutedAll.AddRange(processIds);
    }

    public ForegroundEffectsTests()
    {
        _shell.WindowRects[Game] = GameRect;
        _shell.Taskbars.AddRange([Taskbar1, Taskbar2]);
        _shell.Visible.UnionWith([Taskbar1, Taskbar2]);
        _shell.Monitors[Taskbar2] = 2;   // the second taskbar belongs to the second display
        _effects = new ForegroundEffects(_shell, _store, () =>
        {
            var backdrop = new FakeBackdrop();
            _backdrops.Add(backdrop);
            return backdrop;
        }, _audio);
    }

    private static bool Same(RECT a, RECT b) => (a.left, a.top, a.right, a.bottom) == (b.left, b.top, b.right, b.bottom);

    private void Foreground(bool lockCursor = false, bool hideTaskbar = false, bool blackBackground = false, bool preventSleep = false) =>
        _effects.Update(GameHandle, lockCursor, hideTaskbar, blackBackground, preventSleep);

    private void NoGame() => _effects.Update(0, false, false, false);

    // ---- mouse lock ----

    [Fact]
    public void MouseLock_ConfinesAFreeMouseToTheGameWindow_AndFreesItWhenTheGameLeavesTheForeground()
    {
        Foreground(lockCursor: true);

        Assert.True(Same(GameRect, _shell.Clip));
        Assert.True(_effects.IsActive);

        NoGame();

        Assert.True(Same(FakeScreen.Screen, _shell.Clip));
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void MouseLock_IsReleased_WhenWindowsClampedTheClipToTheScreen()
    {
        _shell.WindowRects[Game] = new RECT(-50, 0, 3000, 1500);   // reaches past the virtual screen

        Foreground(lockCursor: true);
        Assert.False(Same(_shell.WindowRects[Game], _shell.Clip));   // clamped by Windows

        NoGame();

        Assert.True(Same(FakeScreen.Screen, _shell.Clip));
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void MouseLock_OfAWindowPartlyOffScreen_IsNotSetAgainOnEveryTick_ButFollowsTheWindow()
    {
        _shell.WindowRects[Game] = new RECT(-50, 0, 3000, 1500);   // clamped by Windows, so the clip never equals it

        Foreground(lockCursor: true);
        Foreground(lockCursor: true);
        Foreground(lockCursor: true);

        Assert.Equal(1, _shell.ClipCalls);

        _shell.WindowRects[Game] = new RECT(-80, 0, 3000, 1500);
        Foreground(lockCursor: true);

        Assert.Equal(2, _shell.ClipCalls);   // it moved: set again
    }

    [Fact]
    public void MouseLock_FollowsTheWindow_WhenItMoves()
    {
        Foreground(lockCursor: true);
        var moved = new RECT(0, 0, 2560, 1440);
        _shell.WindowRects[Game] = moved;

        Foreground(lockCursor: true);

        Assert.True(Same(moved, _shell.Clip));
    }

    [Fact]
    public void MouseLock_NeverOverridesAClipTheGameSetItself()
    {
        var gameClip = new RECT(1000, 500, 1010, 510);   // e.g. locked to the center for mouse look
        _shell.Clip = gameClip;

        Foreground(lockCursor: true);
        NoGame();

        Assert.True(Same(gameClip, _shell.Clip));
        Assert.False(_effects.IsActive);   // never ours
    }

    [Fact]
    public void MouseLock_IsNotRemoved_WhenTheGameChangedTheClipSince()
    {
        Foreground(lockCursor: true);
        var gameClip = new RECT(1, 2, 3, 4);
        _shell.Clip = gameClip;

        NoGame();

        Assert.True(Same(gameClip, _shell.Clip));
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void MouseLock_ThatWindowsRefusesToRelease_StaysOursAndIsTriedAgain()
    {
        Foreground(lockCursor: true);
        _shell.ClipRefused = true;

        NoGame();

        Assert.True(Same(GameRect, _shell.Clip));
        Assert.True(_effects.IsActive);   // the re-check timer keeps running

        _shell.ClipRefused = false;
        NoGame();

        Assert.True(Same(FakeScreen.Screen, _shell.Clip));
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void MouseLock_ThatWindowsRefusesToSet_IsNotOurs()
    {
        _shell.ClipRefused = true;

        Foreground(lockCursor: true);
        _shell.ClipRefused = false;
        NoGame();

        Assert.False(_effects.IsActive);
        Assert.Equal(0, _store.Writes);
    }

    [Fact]
    public void MouseLock_IsPutBackAfterWindowsResetsIt()
    {
        Foreground(lockCursor: true);
        _shell.Clip = FakeScreen.Screen;   // e.g. a UAC prompt

        Foreground(lockCursor: true);

        Assert.True(Same(GameRect, _shell.Clip));
    }

    // ---- taskbar ----

    [Fact]
    public void Taskbar_OnlyThatOfTheGamesDisplayIsHidden_AndShownAgainAfterwards()
    {
        Foreground(hideTaskbar: true);

        Assert.Equal([("hide", Taskbar1)], _shell.Requests);
        Assert.Contains(Taskbar2, _shell.Visible);

        NoGame();

        Assert.Equal([("hide", Taskbar1), ("show", Taskbar1)], _shell.Requests);
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void Taskbar_WhoseShowRequestWasRefused_StaysRecorded_AndIsShownOnTheNextUpdate()
    {
        Foreground(hideTaskbar: true);
        _shell.ShowRefused = true;

        NoGame();
        Assert.True(_effects.IsActive);   // still ours: the next update tries again

        _shell.ShowRefused = false;
        NoGame();

        Assert.Contains(Taskbar1, _shell.Visible);
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void Taskbar_ThatIsGone_IsNotKeptForRetry()
    {
        Foreground(hideTaskbar: true);
        _shell.ShowRefused = true;
        _shell.Taskbars.Remove(Taskbar1);   // Explorer restarted

        NoGame();

        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void Taskbar_ThatExplorerShowsAgain_IsHiddenAgain_OnTheNextCheck()
    {
        Foreground(hideTaskbar: true);
        _shell.Visible.Add(Taskbar1);   // a notification, a flash

        Foreground(hideTaskbar: true);

        Assert.Equal(["hide", "hide"], _shell.Requests.Select(r => r.Request));
        Assert.DoesNotContain(Taskbar1, _shell.Visible);
    }

    [Fact]
    public void Taskbar_ThatIsAlreadyHidden_IsNotAskedAgain()
    {
        Foreground(hideTaskbar: true);
        Foreground(hideTaskbar: true);
        Foreground(hideTaskbar: true);

        Assert.Single(_shell.Requests);
    }

    [Fact]
    public void Taskbar_FollowsTheGameToAnotherDisplay()
    {
        Foreground(hideTaskbar: true);
        _shell.Monitors[Game] = 2;

        Foreground(hideTaskbar: true);

        Assert.Equal([("hide", Taskbar1), ("show", Taskbar1), ("hide", Taskbar2)], _shell.Requests);
    }

    [Fact]
    public void Taskbar_AHiddenOneWeDidNotHide_IsLeftAlone()
    {
        _shell.Visible.Remove(Taskbar1);   // hidden by the user (auto-hide, a tool)

        Foreground(hideTaskbar: true);
        NoGame();

        Assert.Empty(_shell.Requests);
    }

    // ---- backdrop opacity and all displays ----

    [Fact]
    public void Backdrop_GetsItsOpacity_AndIsShownAgainWhenItChanges()
    {
        _effects.Update(GameHandle, false, false, true, backdropOpacity: 60);
        _effects.Update(GameHandle, false, false, true, backdropOpacity: 60);
        _effects.Update(GameHandle, false, false, true, backdropOpacity: 80);

        var backdrop = _backdrops.Single();
        Assert.Equal([60, 80], backdrop.Opacities);
    }

    [Fact]
    public void Backdrop_OfAGameThatCoversAllDisplays_TakesTheWholeVirtualScreen()
    {
        _shell.MonitorRect = new RECT(0, 0, 1920, 1080);   // the game's display is only part of the screen
        _effects.Update(GameHandle, false, false, true, dimOtherDisplays: true);

        var shown = Assert.Single(_backdrops.Single().Shown);
        Assert.True(Same(FakeScreen.Screen, shown.Monitor));
    }

    [Fact]
    public void Backdrop_OpacityBelowTheMinimum_IsRaised()
    {
        _effects.Update(GameHandle, false, false, true, backdropOpacity: 0);

        Assert.Equal([ForceBorderlessWindowed.Models.GameProfile.MinBackdropOpacity], _backdrops.Single().Opacities);
    }

    // ---- mute in the background ----

    [Fact]
    public void Mute_MutesTheProcessesAsked_AndGivesThemBackWhenTheyAreNotAskedForAnymore()
    {
        _effects.UpdateMute(new HashSet<uint> { 100, 200 });
        Assert.Equal([100u, 200u], _audio.Muted.Order());

        _effects.UpdateMute(new HashSet<uint> { 200 });

        Assert.Equal([200u], _audio.Muted);
        Assert.True(_effects.IsActive);   // still muted: the timer keeps looking at it

        _effects.UpdateMute(new HashSet<uint>());
        Assert.Empty(_audio.Muted);
        Assert.False(_effects.IsActive);
    }

    [Fact]
    public void Mute_IsRecordedForTheCrashCleanUp_AndTheRecordGoesWhenNothingIsMuted()
    {
        _effects.UpdateMute(new HashSet<uint> { 321 });
        Assert.Equal(["321"], _store.Muted);

        _effects.UpdateMute(new HashSet<uint>());
        Assert.Equal(1, _store.Clears);
    }

    [Fact]
    public void Mute_AskedAgainRightAway_DoesNotTalkToTheMixerAgain()
    {
        _effects.UpdateMute(new HashSet<uint> { 100 });
        _effects.UpdateMute(new HashSet<uint> { 100 });
        _effects.UpdateMute(new HashSet<uint> { 100 });

        Assert.Equal(["mute 100"], _audio.Requests);
    }

    [Fact]
    public void Mute_IsGivenBackOnStop_AndNothingIsMutedAfterwards()
    {
        _effects.UpdateMute(new HashSet<uint> { 100 });

        _effects.Stop();
        _effects.UpdateMute(new HashSet<uint> { 100 });

        Assert.Empty(_audio.Muted);
    }

    // ---- keep awake ----

    [Fact]
    public void KeepAwake_IsOnWhileTheGameIsInTheForeground_AndOffWhenItLeaves()
    {
        Foreground(preventSleep: true);
        Assert.True(_shell.Awake);

        NoGame();
        Assert.False(_shell.Awake);
    }

    [Fact]
    public void KeepAwake_IsNotRequestedForAGameThatDidNotAskForIt()
    {
        Foreground(lockCursor: true);

        Assert.False(_shell.Awake);
    }

    [Fact]
    public void KeepAwake_IsGivenBackOnStop()
    {
        Foreground(preventSleep: true);

        _effects.Stop();

        Assert.False(_shell.Awake);
    }

    // ---- black background ----

    [Fact]
    public void Backdrop_IsShownOnceForTheSameGameAndDisplay_AndFollowsTheGame()
    {
        Foreground(blackBackground: true);
        Foreground(blackBackground: true);

        var backdrop = Assert.Single(_backdrops);
        Assert.Single(backdrop.Shown);

        _shell.MonitorRect = new RECT(3440, 0, 5360, 1080);   // the game moved to another display
        Foreground(blackBackground: true);

        Assert.Equal(2, backdrop.Shown.Count);
        Assert.True(_effects.IsActive);
    }

    [Fact]
    public void Backdrop_ForTheSameGameAndDisplay_IsPutBelowTheGameAgainOnEveryUpdate()
    {
        Foreground(blackBackground: true);
        var backdrop = _backdrops.Single();
        Assert.Empty(backdrop.Reasserted);   // just shown: right below the game already

        Foreground(blackBackground: true);
        Foreground(blackBackground: true);

        Assert.Equal(2, backdrop.Reasserted.Count);
        Assert.Single(backdrop.Shown);
    }

    [Fact]
    public void Backdrop_IsHiddenWhenTheGameLeavesTheForeground_AndDisposedOnStop()
    {
        Foreground(blackBackground: true);
        var backdrop = _backdrops.Single();

        NoGame();

        Assert.Equal(1, backdrop.Hidden);
        Assert.False(_effects.IsActive);

        _effects.Stop();

        Assert.True(backdrop.Disposed);
    }

    [Fact]
    public void Backdrop_IsNotCreatedUntilAGameWantsIt()
    {
        Foreground(lockCursor: true, hideTaskbar: true);

        Assert.Empty(_backdrops);
    }

    // ---- recording what is applied ----

    [Fact]
    public void State_IsRecordedOnlyWhenItChanges_AndClearedWhenNothingIsApplied()
    {
        Foreground(lockCursor: true, hideTaskbar: true);
        Foreground(lockCursor: true, hideTaskbar: true);

        Assert.Equal(1, _store.Writes);
        Assert.Equal("440,0,3000,1440", _store.Clip);
        Assert.Equal(["901"], _store.Taskbars);

        NoGame();
        NoGame();

        Assert.Equal(1, _store.Clears);
        Assert.Null(_store.Clip);
    }

    [Fact]
    public void State_ThatCannotBeWritten_DoesNotStopTheEffects_AndIsTriedAgain()
    {
        _store.Fails = true;

        Foreground(lockCursor: true);

        Assert.True(Same(GameRect, _shell.Clip));   // works without the record
        Assert.Equal(0, _store.Writes);

        _store.Fails = false;
        Foreground(lockCursor: true);

        Assert.Equal(1, _store.Writes);
    }

    // ---- exit ----

    [Fact]
    public void Stop_ReleasesEverything_AndNothingIsAppliedAfterwards()
    {
        Foreground(lockCursor: true, hideTaskbar: true, blackBackground: true);

        _effects.Stop();

        Assert.True(Same(FakeScreen.Screen, _shell.Clip));
        Assert.Contains(Taskbar1, _shell.Visible);
        Assert.False(_effects.IsActive);

        Foreground(lockCursor: true, hideTaskbar: true, blackBackground: true);

        Assert.True(Same(FakeScreen.Screen, _shell.Clip));
        Assert.Contains(Taskbar1, _shell.Visible);
        Assert.False(_effects.IsActive);
    }
}
