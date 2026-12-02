using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>What the Window Inspector says about a window.</summary>
public class WindowInspectorTests
{
    private static InspectedWindow Window(string exe = "game.exe", string title = "My Game", string windowClass = "UnityWndClass", string? path = @"C:\Games\game.exe") =>
        new(1, 100, exe, path, title, windowClass, 0, 0, 1280, 720, HasFrame: true, IsPopup: false, IsMinimized: false, IsMaximized: false);

    private static MatchOutcome Outcome(IReadOnlyList<GameProfile> games, InspectedWindow window) => MatchExplainer.Explain(games, window).Outcome;

    [Fact]
    public void AProgramThatIsNotInTheList_IsNoGame() =>
        Assert.Equal(MatchOutcome.NoGameForProgram, Outcome([new GameProfile { ExecutableName = "other.exe" }], Window()));

    [Fact]
    public void AGameThatTakesIt_IsNamed()
    {
        var game = new GameProfile { ExecutableName = "game.exe", DisplayName = "My Game" };

        var (outcome, found) = MatchExplainer.Explain([game], Window());

        Assert.Equal(MatchOutcome.Matched, outcome);
        Assert.Same(game, found);
    }

    [Fact]
    public void ATurnedOffGame_IsSaidToBeOff() =>
        Assert.Equal(MatchOutcome.GameIsOff, Outcome([new GameProfile { ExecutableName = "game.exe", Enabled = false }], Window()));

    [Fact]
    public void FiltersThatKeepTheWindowOut_AreNamed()
    {
        Assert.Equal(MatchOutcome.WrongClass, Outcome([new GameProfile { ExecutableName = "game.exe", WindowClassName = "SDL_app" }], Window()));
        Assert.Equal(MatchOutcome.WrongTitle, Outcome([new GameProfile { ExecutableName = "game.exe", WindowTitleContains = "Launcher" }], Window()));
        Assert.Equal(MatchOutcome.Excluded, Outcome([new GameProfile { ExecutableName = "game.exe", WindowTitleExcludes = "My Game" }], Window()));
        Assert.Equal(MatchOutcome.WrongFile,
            Outcome([new GameProfile { ExecutableName = "game.exe", ExecutablePath = @"D:\Other\game.exe", MatchExecutablePath = true }], Window()));
    }

    [Fact]
    public void AProgramWindowsDoesNotTellUs_CannotBeMatched() =>
        Assert.Equal(MatchOutcome.UnknownProgram, Outcome([new GameProfile { ExecutableName = "game.exe" }], Window(path: null)));

    [Fact]
    public void Rows_AreSortedByProgram_AndSayWhatWasFound()
    {
        var rows = InspectorRow.Build(
            [Window("zeta.exe"), Window("alpha.exe", title: "A")],
            [new GameProfile { ExecutableName = "alpha.exe", DisplayName = "Alpha Game" }]);

        Assert.Equal(["alpha.exe", "zeta.exe"], rows.Select(r => r.Program));
        Assert.Contains("Alpha Game", rows[0].Result);
        Assert.Equal(ForceBorderlessWindowed.Resources.Strings.Inspector_NoGame, rows[1].Result);
        Assert.Contains("1280 × 720", rows[0].Size);
    }
}
