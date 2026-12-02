using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The Games tab's running list, the "Add a game" dialog that shows it, and the match conflict hint.</summary>
public class AddGameTests
{
    private static readonly MonitorBounds Left = new(0, 0, 1920, 1080);
    private static readonly MonitorBounds Right = new(1920, 0, 2560, 1440);

    private static async Task<GamesViewModel> GamesWith(FakeDesktop desktop, params GameProfile[] games)
    {
        var defaultPlacement = new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null);
        var vm = new GamesViewModel(games, defaultPlacement, desktop, new NoStatuses(), new NoIcons(),
            windowMonitor: desktop.GetMonitorForWindow);
        vm.SetDisplays(desktop.GetDisplays(), Left);
        await vm.RefreshRunningAsync();
        return vm;
    }

    // Without awaiting: the list's collection view belongs to the thread that made it, and a test continues on another one
    private static GamesViewModel SyncGames(params GameProfile[] games) =>
        new(games, new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null), new FakeDesktop(), new NoStatuses(), new NoIcons());

    private static RunningProgram Program(int id, string exe, string title) =>
        new(id, exe, title, @"C:\Games\" + exe, WindowHandle: id);

    private static FakeDesktop DesktopWith(params RunningProgram[] programs)
    {
        var desktop = new FakeDesktop();
        desktop.RunningPrograms.AddRange(programs);
        return desktop;
    }

    [Fact]
    public async Task RunningList_SaysWhichGameTakesAWindow_ByTheWatchersRule()
    {
        var desktop = DesktopWith(Program(1, "javaw.exe", "Minecraft Modpack"), Program(2, "other.exe", "Other"));
        var games = await GamesWith(desktop,
            new GameProfile { ExecutableName = "javaw.exe", DisplayName = "Any Java" },
            new GameProfile { ExecutableName = "javaw.exe", DisplayName = "Modpack", WindowTitleContains = "Modpack" });

        var java = games.RunningPrograms.Single(i => i.Program.ExecutableName == "javaw.exe");
        Assert.Equal("Modpack", java.UsedBy);   // the more specific one, not the first
        Assert.True(java.IsAlreadyAdded);
        Assert.False(games.RunningPrograms.Single(i => i.Program.ExecutableName == "other.exe").IsAlreadyAdded);
    }

    [Fact]
    public async Task RunningList_NamesTheDisplay_OnlyWithSeveralDisplays()
    {
        var desktop = DesktopWith(Program(1, "game.exe", "Game"));
        Assert.Null((await GamesWith(desktop)).RunningPrograms[0].DisplayLabel);

        desktop.Displays.Clear();
        desktop.Displays.Add(new DisplayInfo("a", "Left one", 1, Left, IsPrimary: true));
        desktop.Displays.Add(new DisplayInfo("b", "Right one", 2, Right, IsPrimary: false));
        desktop.WindowMonitors[1] = Right;

        var item = (await GamesWith(desktop)).RunningPrograms[0];
        Assert.Contains("Right one", item.DisplayLabel);
        Assert.Contains("Right one", item.Details);
        Assert.Contains("game.exe", item.AccessibleName);
    }

    [Fact]
    public async Task Dialog_FiltersByTitleOrExe_AndSelectsTheFirstAddableMatch()
    {
        var desktop = DesktopWith(
            Program(1, "eldenring.exe", "ELDEN RING"), Program(2, "game.exe", "Elden Ring Launcher"), Program(3, "notes.exe", "Notes"));
        var games = await GamesWith(desktop, new GameProfile { ExecutableName = "eldenring.exe", DisplayName = "Elden Ring" });
        using var dialog = new AddGameDialogViewModel(games);

        dialog.SearchText = "elden";
        Assert.Equal(2, dialog.Items.Count);
        Assert.Equal(2, dialog.SelectedItem!.Program.ProcessId);   // the first one is already in the list
        Assert.True(dialog.CanAdd);

        dialog.SearchText = "NOTES.EXE";
        Assert.Equal(3, Assert.Single(dialog.Items).Program.ProcessId);

        dialog.SearchText = "nothing like it";
        Assert.False(dialog.HasItems);
        Assert.False(dialog.CanAdd);
        Assert.Contains("nothing like it", dialog.EmptyText);
    }

    [Fact]
    public async Task Dialog_KeepsTheSelection_WhenTheListRefreshes()
    {
        var desktop = DesktopWith(Program(1, "a.exe", "A"), Program(2, "b.exe", "B"));
        var games = await GamesWith(desktop);
        using var dialog = new AddGameDialogViewModel(games);
        dialog.SelectedItem = dialog.Items.Single(i => i.Program.ProcessId == 2);

        desktop.RunningPrograms.Insert(0, Program(3, "c.exe", "C"));
        await games.RefreshRunningAsync();

        Assert.Equal(3, dialog.Items.Count);
        Assert.Equal(2, dialog.SelectedItem!.Program.ProcessId);
    }

    [Fact]
    public async Task Dialog_HidingAlreadyAdded_LeavesNothing_SaysThat_NotThatNothingMatchesAnEmptySearch()
    {
        var desktop = DesktopWith(Program(1, "game.exe", "Game"));
        var games = await GamesWith(desktop, new GameProfile { ExecutableName = "game.exe" });
        using var dialog = new AddGameDialogViewModel(games);

        dialog.HideAlreadyAdded = true;

        Assert.False(dialog.HasItems);
        Assert.Equal(Resources.Strings.Games_Add_AllAlreadyAdded, dialog.EmptyText);
    }

    [Fact]
    public async Task Dialog_OpensWithNothingSelected_SoAddWaitsForAChoice()
    {
        var desktop = DesktopWith(Program(1, "discord.exe", "Discord"), Program(2, "game.exe", "Game"));
        var games = await GamesWith(desktop);
        using var dialog = new AddGameDialogViewModel(games);

        Assert.Null(dialog.SelectedItem);
        Assert.False(dialog.CanAdd);

        dialog.SelectedItem = dialog.Items.Single(i => i.Program.ProcessId == 2);
        Assert.True(dialog.CanAdd);
    }

    [Fact]
    public async Task Dialog_SearchMatchingOnlyAddedPrograms_SelectsOne_AndAddsItWithAFilter()
    {
        var desktop = DesktopWith(Program(1, "game.exe", "Game"));
        var games = await GamesWith(desktop, new GameProfile { ExecutableName = "game.exe" });
        using var dialog = new AddGameDialogViewModel(games);

        dialog.SearchText = "game";

        Assert.NotNull(dialog.SelectedItem);
        Assert.True(dialog.CanAdd);
        Assert.True(dialog.AddsWithFilter);
    }

    [Fact]
    public async Task ProgramWithSeveralWindows_OffersEachOfThemForTheTitleAndClassChoice()
    {
        var desktop = DesktopWith(
            new RunningProgram(1, "javaw.exe", "Launcher", @"C:\Games\javaw.exe", WindowHandle: 1, WindowClassName: "SunAwtFrame"),
            new RunningProgram(2, "javaw.exe", "Minecraft", @"C:\Games\javaw.exe", WindowHandle: 2, WindowClassName: "GLFW30"));
        var games = await GamesWith(desktop, new GameProfile { ExecutableName = "javaw.exe" });
        var profile = games.Profiles.Single();

        Assert.True(profile.HasSeveralWindows);
        profile.UseWindowClassCommand.Execute(profile.CurrentWindows.Single(w => w.Title == "Minecraft"));

        Assert.Equal("GLFW30", profile.WindowClassName);
    }

    [Fact]
    public async Task Dialog_HideAlreadyAdded_LeavesOnlyProgramsThatAreNew()
    {
        var desktop = DesktopWith(Program(1, "game.exe", "Game"), Program(2, "new.exe", "New"));
        var games = await GamesWith(desktop, new GameProfile { ExecutableName = "game.exe" });
        using var dialog = new AddGameDialogViewModel(games);
        Assert.Equal(2, dialog.Items.Count);

        dialog.HideAlreadyAdded = true;

        Assert.Equal(["new.exe"], dialog.Items.Select(i => i.Program.ExecutableName));
    }

    [Fact]
    public void AddingAProgramThatAGameTakesAlready_MakesAnotherGame_ToldApartByItsWindowClass()
    {
        var games = SyncGames(new GameProfile { ExecutableName = "javaw.exe" });
        var item = new RunningProgramItem(
            new RunningProgram(1, "javaw.exe", "Minecraft", @"C:\Games\javaw.exe", WindowHandle: 1, WindowClassName: "GLFW30"),
            "javaw", null, null);

        games.AddRunningCommand.Execute(item);

        Assert.Equal(2, games.Profiles.Count);
        Assert.Equal("GLFW30", games.SelectedProfile!.WindowClassName);
    }

    [Fact]
    public void Duplicate_CopiesTheSelectedGame_WithItsOwnId()
    {
        var games = SyncGames(new GameProfile { ExecutableName = "game.exe", DisplayName = "Game" });
        var original = games.SelectedProfile!;

        games.DuplicateCommand.Execute(null);

        Assert.Equal(2, games.Profiles.Count);
        Assert.NotEqual(original.Id, games.SelectedProfile!.Id);
        Assert.Equal("game.exe", games.SelectedProfile.ExecutableName);
    }

    [Fact]
    public void ToggleEnabled_TurnsTheSelectedGameOffAndOn_AndTheMenuTextFollows()
    {
        var games = SyncGames(new GameProfile { ExecutableName = "game.exe" });
        Assert.Equal(ForceBorderlessWindowed.Resources.Strings.Games_Menu_TurnOff, games.ToggleEnabledText);

        games.ToggleEnabledCommand.Execute(null);

        Assert.False(games.SelectedProfile!.Enabled);
        Assert.Equal(ForceBorderlessWindowed.Resources.Strings.Games_Menu_TurnOn, games.ToggleEnabledText);
    }

    [Fact]
    public void ResetPlacement_GoesBackToTheDefault()
    {
        var own = new PlacementSettings { Mode = PlacementMode.Custom, Custom = new WindowPlacement(800, 600, 0) };
        var games = SyncGames(new GameProfile { ExecutableName = "game.exe", Placement = own });
        Assert.NotEqual(PlacementChoice.UseDefault, games.SelectedProfile!.Placement.Choice);

        games.ResetPlacementCommand.Execute(null);

        Assert.Equal(PlacementChoice.UseDefault, games.SelectedProfile.Placement.Choice);
    }

    [Fact]
    public async Task MatchConflict_IsShown_ForTheGameThatLosesTheWindow()
    {
        var desktop = DesktopWith(Program(1, "notepad.exe", "Untitled - Notepad"));
        var games = await GamesWith(desktop,
            new GameProfile { ExecutableName = "notepad.exe", DisplayName = "A", WindowTitleContains = "Untitled" },
            new GameProfile { ExecutableName = "notepad.exe", DisplayName = "B", WindowTitleContains = "Notepad" });

        var a = games.Profiles.Single(p => p.Title == "A");
        var b = games.Profiles.Single(p => p.Title == "B");
        Assert.Null(a.MatchConflictText);
        Assert.Contains("\"A\"", b.MatchConflictText!.Replace('“', '"').Replace('”', '"').Replace('„', '"'));   // English and German quotes

        // Turned off, A no longer takes it: no conflict for B
        a.Enabled = false;
        Assert.Null(b.MatchConflictText);
    }

    [Fact]
    public void ExcludeFields_WhenEdited_RecheckTheDuplicatesRightAway()
    {
        var games = SyncGames(
            new GameProfile { ExecutableName = "game.exe", DisplayName = "A", WindowTitleExcludes = "Launcher" },
            new GameProfile { ExecutableName = "game.exe", DisplayName = "B" });
        Assert.False(games.HasValidationMessage);   // the exclude makes them different games

        games.Profiles.Single(p => p.Title == "A").WindowTitleExcludes = null;

        Assert.True(games.HasValidationMessage);   // now the same: no need for another edit to see it
    }
}
