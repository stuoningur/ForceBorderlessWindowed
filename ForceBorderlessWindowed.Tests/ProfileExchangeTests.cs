using System.IO;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>Export and import of the games list.</summary>
public class ProfileExchangeTests
{
    private static GameProfile Game(string exe, string? name = null, string? path = null, string? title = null) =>
        new() { ExecutableName = exe, DisplayName = name, ExecutablePath = path, MatchExecutablePath = path is not null, WindowTitleContains = title };

    private static GamesViewModel Games(params GameProfile[] games) =>
        new(games, new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null),
            new FakeDesktop(), new NoStatuses(), new NoIcons());

    private static IReadOnlyList<GameProfile>? RoundTrip(IReadOnlyList<GameProfile> games, bool includePaths)
    {
        using var file = new MemoryStream(ProfileExchange.Export(games, includePaths));
        return ProfileExchange.TryRead(file);
    }

    [Fact]
    public void Export_WithPaths_KeepsEverything_AndComesBack()
    {
        var game = Game("game.exe", "My Game", @"C:\Games\game.exe", "Main") with { LockCursor = true };

        var back = RoundTrip([game], includePaths: true);

        Assert.Equal(game, Assert.Single(back!));
    }

    [Fact]
    public void Export_WithoutPaths_DropsThePathAndOnlyThisExeFile()
    {
        var back = RoundTrip([Game("game.exe", "My Game", @"C:\Games\game.exe")], includePaths: false)!.Single();

        Assert.Null(back.ExecutablePath);
        Assert.False(back.MatchExecutablePath);
        Assert.Equal("My Game", back.DisplayName);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("{ \"games\": [] }")]
    [InlineData("[1, 2]")]
    [InlineData("{ \"games\": [null] }")]
    [InlineData("{ \"games\": [null, null] }")]
    public void TryRead_OfAFileWithoutGames_IsNull(string content)
    {
        using var file = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content));

        Assert.Null(ProfileExchange.TryRead(file));
    }

    [Fact]
    public void Import_AddsNewGames_WithTheirOwnIds_AndSelectsOne()
    {
        var games = Games(Game("a.exe"));
        var incoming = Game("b.exe", "B");

        var result = games.ImportGames([incoming], replaceExisting: false);

        Assert.Equal(new GamesViewModel.ImportResult(1, 0, 0), result);
        Assert.Equal(2, games.Profiles.Count);
        Assert.NotEqual(incoming.Id, games.SelectedProfile!.Id);
        Assert.Equal("b.exe", games.SelectedProfile.ExecutableName);
    }

    [Fact]
    public void Import_OfAGameThatIsInTheListAlready_CanBeSkipped_OrReplace()
    {
        var games = Games(Game("a.exe", "Old name"));
        var incoming = Game("a.exe", "New name");
        Assert.Equal(1, games.CountConflicts([incoming]));

        var skipped = games.ImportGames([incoming], replaceExisting: false);
        Assert.Equal(new GamesViewModel.ImportResult(0, 0, 1), skipped);
        Assert.Equal("Old name", games.Profiles.Single().DisplayName);

        var replaced = games.ImportGames([incoming], replaceExisting: true);
        Assert.Equal(new GamesViewModel.ImportResult(0, 1, 0), replaced);
        Assert.Equal("New name", games.Profiles.Single().DisplayName);
    }

    [Fact]
    public void Import_SameProgramWithAnotherTitleFilter_IsNotAConflict()
    {
        var games = Games(Game("javaw.exe"));

        var result = games.ImportGames([Game("javaw.exe", title: "Minecraft")], replaceExisting: false);

        Assert.Equal(new GamesViewModel.ImportResult(1, 0, 0), result);
    }
}
