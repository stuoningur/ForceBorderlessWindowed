using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.Tests;

public class GameMatcherTests
{
    private const string Exe = "javaw.exe";
    private const string Path = @"C:\Games\Java\javaw.exe";

    private static GameProfile Game(string name, string? title = null, bool matchPath = false, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        ExecutableName = Exe,
        DisplayName = name,
        ExecutablePath = Path,
        MatchExecutablePath = matchPath,
        WindowTitleContains = title,
    };

    private static GameProfile? Winner(string windowTitle, params GameProfile[] games) =>
        GameMatcher.FindBest(games, Exe, Path, () => windowTitle);

    [Fact]
    public void ExeFile_BeatsTitle_BeatsExeNameAlone()
    {
        var any = Game("Any");
        var titled = Game("Titled", title: "Minecraft");
        var path = Game("Path", matchPath: true);

        Assert.Same(path, Winner("Minecraft", any, titled, path));
        Assert.Same(titled, Winner("Minecraft", any, titled));
        Assert.Same(any, Winner("Something else", any, titled));
    }

    [Fact]
    public void EquallySpecific_LongerTitleFilterWins_InAnyOrder()
    {
        var shorter = Game("Alpha", title: "Modpack");
        var longer = Game("Beta", title: "Minecraft");

        Assert.Same(longer, Winner("Minecraft Modpack", shorter, longer));
        Assert.Same(longer, Winner("Minecraft Modpack", longer, shorter));
    }

    [Fact]
    public void SameFilterLength_TheWinnerDoesNotDependOnListOrderOrName()
    {
        var low = Game("Zulu", title: "Alpha", id: Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var high = Game("Alpha", title: "Bravo", id: Guid.Parse("00000000-0000-0000-0000-000000000002"));

        Assert.Same(low, Winner("Alpha Bravo", low, high));
        Assert.Same(low, Winner("Alpha Bravo", high, low));

        // A rename moves the game in the A–Z list, but doesn't change the winner
        var renamed = low with { DisplayName = "Aardvark" };
        Assert.Same(renamed, Winner("Alpha Bravo", high, renamed));
    }

    [Fact]
    public void TitleIsOnlyRead_WhenAGameHasATitleFilter()
    {
        var read = 0;
        var result = GameMatcher.FindBest([Game("Any")], Exe, Path, () => { read++; return "x"; });

        Assert.NotNull(result);
        Assert.Equal(0, read);
    }

    private static GameProfile ClassGame(string name, string windowClass, string? title = null) =>
        Game(name, title) with { WindowClassName = windowClass };

    private static GameProfile? WinnerForClass(string windowTitle, string windowClass, params GameProfile[] games) =>
        GameMatcher.FindBest(games, Exe, Path, () => windowTitle, () => windowClass);

    [Fact]
    public void ClassFilter_TakesOnlyWindowsOfThatClass_IgnoringCase()
    {
        var unity = ClassGame("Unity", "UnityWndClass");

        Assert.Same(unity, WinnerForClass("Any title", "UnityWndClass", unity));
        Assert.Same(unity, WinnerForClass("Any title", "unitywndclass", unity));
        Assert.Null(WinnerForClass("Any title", "SDL_app", unity));
        Assert.Null(WinnerForClass("Any title", "UnityWndClass2", unity));
    }

    [Fact]
    public void ClassFilter_NeverMatchesAWindowWhoseClassIsUnknown()
    {
        var unity = ClassGame("Unity", "UnityWndClass");

        Assert.Null(GameMatcher.FindBest([unity], Exe, Path, () => "Title"));
        Assert.False(GameMatcher.Matches(unity, Exe, Path, "Title", programClass: null));
    }

    [Fact]
    public void WindowClass_BeatsTitle_ButNotTheExeFile()
    {
        var any = Game("Any");
        var titled = Game("Titled", title: "Minecraft");
        var classed = ClassGame("Classed", "SDL_app");
        var path = Game("Path", matchPath: true);

        Assert.Same(classed, WinnerForClass("Minecraft", "SDL_app", any, titled, classed));
        Assert.Same(path, WinnerForClass("Minecraft", "SDL_app", any, titled, classed, path));
        Assert.Same(titled, WinnerForClass("Minecraft", "Other", any, titled, classed));
    }

    [Fact]
    public void Class_IsOnlyRead_WhenAGameHasAClassFilter()
    {
        var read = 0;
        Assert.NotNull(GameMatcher.FindBest([Game("Any")], Exe, Path, () => "x", () => { read++; return "c"; }));
        Assert.Equal(0, read);

        Assert.NotNull(GameMatcher.FindBest([ClassGame("Classed", "c")], Exe, Path, () => "x", () => { read++; return "c"; }));
        Assert.Equal(1, read);
    }

    [Fact]
    public void Key_DiffersByClass_AndIgnoresCaseAndSpaces()
    {
        var a = GameMatcher.Key(ClassGame("A", "UnityWndClass"));
        var b = GameMatcher.Key(ClassGame("B", " unitywndclass "));
        var c = GameMatcher.Key(ClassGame("C", "SDL_app"));

        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
        Assert.NotEqual(a, GameMatcher.Key(Game("None")));
    }

    [Fact]
    public void TitleExcludes_RefuseTheLauncherWindow_ButNotTheGame()
    {
        var game = new GameProfile { ExecutableName = "java.exe", WindowTitleExcludes = "Launcher; Crash Report" };

        Assert.False(GameMatcher.Matches(game, "java.exe", null, "My Launcher", null));
        Assert.False(GameMatcher.Matches(game, "java.exe", null, "crash report", null));
        Assert.True(GameMatcher.Matches(game, "java.exe", null, "My Game", null));
    }

    [Fact]
    public void ClassExcludes_RefuseThoseClassesExactly()
    {
        var game = new GameProfile { ExecutableName = "game.exe", WindowClassExcludes = "SplashClass" };

        Assert.False(GameMatcher.Matches(game, "game.exe", null, "x", "splashclass"));
        Assert.True(GameMatcher.Matches(game, "game.exe", null, "x", "SplashClassic"));
        Assert.True(GameMatcher.Matches(game, "game.exe", null, "x", null));   // class unknown: nothing to exclude by
    }

    [Fact]
    public void FindBest_ReadsTheTitle_ForAnExcludeOnlyProfile()
    {
        var game = new GameProfile { ExecutableName = "game.exe", WindowTitleExcludes = "Launcher" };

        Assert.Null(GameMatcher.FindBest([game], "game.exe", null, () => "Game Launcher"));
        Assert.Same(game, GameMatcher.FindBest([game], "game.exe", null, () => "Game"));
    }

    [Fact]
    public void Excludes_MakeProfilesDifferent_SoTheyAreNotDuplicates()
    {
        var plain = new GameProfile { ExecutableName = "game.exe" };
        var excluding = plain with { Id = Guid.NewGuid(), WindowTitleExcludes = "Launcher" };

        Assert.NotEqual(GameMatcher.Key(plain), GameMatcher.Key(excluding));
        Assert.Equal(GameMatcher.Key(excluding), GameMatcher.Key(excluding with { WindowTitleExcludes = "launcher ; " }));
    }

    [Fact]
    public void WithEqualFilters_TheProfileWithExcludesWins()
    {
        var plain = new GameProfile { ExecutableName = "game.exe", Id = new Guid(1, 0, 0, new byte[8]) };
        var excluding = new GameProfile { ExecutableName = "game.exe", WindowTitleExcludes = "Launcher", Id = new Guid(2, 0, 0, new byte[8]) };

        Assert.Same(excluding, GameMatcher.FindBest([plain, excluding], "game.exe", null, () => "Game"));
    }
}
