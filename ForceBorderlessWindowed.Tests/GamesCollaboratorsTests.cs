using System.ComponentModel;
using System.Windows.Media;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The parts of the Games tab that decide things without a window: exe names, validation, conflicts, the refresh.</summary>
public class GamesCollaboratorsTests
{
    private static readonly PlacementEditorViewModel DefaultPlacement = new(new PlacementSettings(), defaultEditor: null);

    private static GameProfileViewModel Vm(string exe, string? title = null, string? windowClass = null, bool enabled = true) =>
        new(new GameProfile { ExecutableName = exe, WindowTitleContains = title, WindowClassName = windowClass, Enabled = enabled }, DefaultPlacement);

    // ---- ExecutableNames ----

    [Theory]
    [InlineData("eldenring", "eldenring.exe")]
    [InlineData("eldenring.exe", "eldenring.exe")]
    [InlineData("  game.exe  ", "game.exe")]
    [InlineData("game.exe.", "game.exe")]
    [InlineData("game.exe. .", "game.exe")]
    [InlineData("launcher.bat", "launcher.bat")]   // has an extension: left as it is
    public void SavedName_CompletesAndTrims(string typed, string expected) =>
        Assert.Equal(expected, ExecutableNames.ToSavedName(typed));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("...")]
    [InlineData(@"C:\Games\game.exe")]
    [InlineData("a/b.exe")]
    public void SavedName_ThatIsNotAFileName_IsNull(string typed) =>
        Assert.Null(ExecutableNames.ToSavedName(typed));

    // ---- GamesValidator ----

    private static IReadOnlyList<ExeNameCheck> Check(IEnumerable<GameProfileViewModel> games, params GameProfileViewModel[] quiet) =>
        GamesValidator.Check([.. games], quiet.Contains);

    [Fact]
    public void Validator_EmptyName_IsMissing_UnlessItIsQuietForNow()
    {
        var empty = Vm("");

        Assert.Equal(ExeNameProblem.Missing, Check([empty]).Single().Problem);
        Assert.Equal(ExeNameProblem.None, Check([empty], empty).Single().Problem);
    }

    [Fact]
    public void Validator_APath_IsNotAFileName()
    {
        var check = Check([Vm(@"C:\Games\game.exe")]).Single();

        Assert.Equal(ExeNameProblem.NotFileName, check.Problem);
        Assert.NotNull(GamesValidator.FieldError(check));
    }

    [Fact]
    public void Validator_TheSameNameTwice_IsADuplicate_AlsoWithoutTheExtension()
    {
        var first = Vm("game.exe");
        var second = Vm("GAME");   // is saved as game.exe

        var checks = Check([first, second]);

        Assert.Equal(ExeNameProblem.Duplicate, checks[0].Problem);
        Assert.Same(second, checks[0].SameNameAs);
        Assert.Equal(ExeNameProblem.Duplicate, checks[1].Problem);
        Assert.Same(first, checks[1].SameNameAs);
    }

    [Fact]
    public void Validator_TheSameNameWithOtherFilters_IsFine()
    {
        var checks = Check([Vm("javaw.exe"), Vm("javaw.exe", title: "Minecraft"), Vm("javaw.exe", windowClass: "SDL_app")]);

        Assert.All(checks, c => Assert.Equal(ExeNameProblem.None, c.Problem));
        Assert.Null(GamesValidator.BannerMessage(checks));
    }

    [Fact]
    public void Validator_Banner_NamesTheMostBasicProblemFirst()
    {
        var missing = Vm("");
        var duplicateA = Vm("a.exe");
        var duplicateB = Vm("a.exe");

        var both = GamesValidator.BannerMessage(Check([duplicateA, duplicateB, missing]));
        var onlyDuplicates = GamesValidator.BannerMessage(Check([duplicateA, duplicateB]));

        Assert.Contains(missing.Title, both);
        Assert.DoesNotContain(duplicateA.Title, both ?? "");
        Assert.Contains(duplicateA.Title, onlyDuplicates);
        Assert.Contains(duplicateB.Title, onlyDuplicates);
    }

    [Fact]
    public void Validator_FieldError_IsNullForAGameWithoutAProblem() =>
        Assert.Null(GamesValidator.FieldError(Check([Vm("game.exe")]).Single()));

    // ---- MatchConflicts ----

    private static RunningProgram Running(string exe, string title, string windowClass = "") =>
        new(1, exe, title, @"C:\Games\" + exe, WindowHandle: 1, WindowClassName: windowClass);

    [Fact]
    public void Conflict_AGameThatLosesItsWindowToAMoreSpecificOne_IsWarned()
    {
        var general = Vm("notepad.exe", title: "Notepad");
        var specific = Vm("notepad.exe", title: "Untitled - Notepad");

        var conflicts = MatchConflicts.Find([general, specific], [Running("notepad.exe", "Untitled - Notepad")]);

        Assert.Contains(specific.Title, conflicts[general]);
        Assert.False(conflicts.ContainsKey(specific));
    }

    [Fact]
    public void Conflict_AClassFilterBeatsATitleFilter()
    {
        var byTitle = Vm("game.exe", title: "Game");
        var byClass = Vm("game.exe", windowClass: "UnityWndClass");

        var conflicts = MatchConflicts.Find([byTitle, byClass], [Running("game.exe", "Game", "UnityWndClass")]);

        Assert.True(conflicts.ContainsKey(byTitle));
        Assert.False(conflicts.ContainsKey(byClass));
    }

    [Fact]
    public void Conflict_TurnedOffGamesAndGamesThatWinAWindow_HaveNone()
    {
        var general = Vm("notepad.exe", title: "Notepad");
        var specific = Vm("notepad.exe", title: "Untitled", enabled: false);   // off: doesn't take windows

        Assert.Empty(MatchConflicts.Find([general, specific], [Running("notepad.exe", "Untitled - Notepad")]));

        // A second window that only the general game takes: it wins that one, so there is no conflict
        var on = Vm("notepad.exe", title: "Untitled");
        var programs = new[] { Running("notepad.exe", "Untitled - Notepad"), Running("notepad.exe", "Notes - Notepad") };
        Assert.False(MatchConflicts.Find([general, on], programs).ContainsKey(general));
    }

    // ---- RunningProgramsReader ----

    private sealed class RecordingIcons : IGameIconService
    {
        public List<(string Exe, string Path)> Remembered { get; } = [];

        public ImageSource? GetIcon(string executableName, string? executablePath = null) => null;

        public ImageSource? Remember(string executableName, string executablePath)
        {
            Remembered.Add((executableName, executablePath));
            return null;
        }

        public ImageSource? GetIconForFile(string path) => null;
    }

    private static readonly MonitorBounds Left = new(0, 0, 1920, 1080);
    private static readonly MonitorBounds Right = new(1920, 0, 2560, 1440);

    private static DisplayInfo Display(int number, MonitorBounds bounds) =>
        new($"id-{number}", $"Monitor {number}", number, bounds, IsPrimary: number == 1);

    private static RunningProgram Program(int id, string exe, nint handle) =>
        new(id, exe, exe + " window", @"C:\Games\" + exe, handle);

    [Fact]
    public void Reader_ReturnsProgramsWithTheirIcons_AndRemembersTheIconsOfConfiguredGames()
    {
        var desktop = new FakeDesktop();
        desktop.RunningPrograms.AddRange([Program(1, "game.exe", 11), Program(2, "other.exe", 12)]);
        var icons = new RecordingIcons();
        var reader = new RunningProgramsReader(desktop, icons, runningGame: null, windowMonitor: null);

        var snapshot = reader.Read(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "game.exe" }, [],
            [("saved.exe", @"C:\Games\saved.exe")], [Display(1, Left)]);

        Assert.Equal(2, snapshot.Programs.Count);
        Assert.Equal(2, snapshot.Icons.Count);
        Assert.Contains(("saved.exe", @"C:\Games\saved.exe"), icons.Remembered);
        Assert.Contains(("game.exe", @"C:\Games\game.exe"), icons.Remembered);
        Assert.DoesNotContain(icons.Remembered, r => r.Exe == "other.exe");
    }

    [Fact]
    public void Reader_AsksForTheDisplayOfAWindow_OnlyWithSeveralDisplays()
    {
        var desktop = new FakeDesktop();
        desktop.RunningPrograms.Add(Program(1, "game.exe", 11));
        desktop.WindowMonitors[11] = Right;
        var reader = new RunningProgramsReader(desktop, new RecordingIcons(), null, desktop.GetMonitorForWindow);

        var one = reader.Read(new HashSet<string>(), [], [], [Display(1, Left)]);
        var two = reader.Read(new HashSet<string>(), [], [], [Display(1, Left), Display(2, Right)]);

        Assert.Equal([null], one.ProgramMonitors);
        Assert.Equal([Right], two.ProgramMonitors);
    }

    [Fact]
    public void Reader_FindsTheWindowOfRunningGamesOnly_AndSurvivesAWindowThatClosed()
    {
        var desktop = new FakeDesktop();
        desktop.RunningPrograms.Add(Program(1, "game.exe", 11));
        var asked = new List<string>();
        var reader = new RunningProgramsReader(desktop, new RecordingIcons(), profile =>
        {
            asked.Add(profile.ExecutableName);
            return profile.ExecutableName == "closing.exe"
                ? throw new Win32Exception(5)   // closed while we looked
                : new RunningGameWindow(Right, (1280, 720));
        }, windowMonitor: null);
        var running = (Guid.NewGuid(), new GameProfile { ExecutableName = "game.exe" }, false);
        var notRunning = (Guid.NewGuid(), new GameProfile { ExecutableName = "off.exe" }, false);
        var seenByWatcher = (Guid.NewGuid(), new GameProfile { ExecutableName = "untitled.exe" }, true);   // no titled window
        var closing = (Guid.NewGuid(), new GameProfile { ExecutableName = "closing.exe" }, true);

        var snapshot = reader.Read(new HashSet<string>(), [running, notRunning, seenByWatcher, closing], [], [Display(1, Left)]);

        Assert.Equal(["game.exe", "untitled.exe", "closing.exe"], asked);   // not off.exe
        Assert.Equal(Right, snapshot.GameMonitors[running.Item1]);
        Assert.Equal(Right, snapshot.GameMonitors[seenByWatcher.Item1]);
        Assert.False(snapshot.GameMonitors.ContainsKey(closing.Item1));
        Assert.False(snapshot.GameMonitors.ContainsKey(notRunning.Item1));
    }
}
