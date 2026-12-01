using System.Windows.Data;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Tests.Fakes;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>The search text and the status filter above the Games list.</summary>
public class GamesFilterTests
{
    private static GamesViewModel Games(params GameProfile[] games) =>
        new(games, new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null),
            new FakeDesktop(), new NoStatuses(), new NoIcons());

    private static string[] Shown(GamesViewModel vm) =>
        [.. CollectionViewSource.GetDefaultView(vm.Profiles).Cast<GameProfileViewModel>().Select(p => p.ExecutableName)];

    private static GameProfile Game(string exe, string? name = null, bool enabled = true) =>
        new() { ExecutableName = exe, DisplayName = name, Enabled = enabled };

    [Fact]
    public void NoSearchAndNoFilter_ShowsEveryGame()
    {
        var vm = Games(Game("a.exe"), Game("b.exe"));

        Assert.Equal(["a.exe", "b.exe"], Shown(vm));
        Assert.False(vm.IsFiltering);
        Assert.False(vm.NoMatches);
    }

    [Fact]
    public void SearchText_MatchesTheNameAndTheExeName_IgnoringCase()
    {
        var vm = Games(Game("eldenring.exe", "Elden Ring"), Game("hades.exe", "Hades"), Game("sekiro.exe", "Sekiro"));
        vm.SelectedProfile = null;

        vm.FilterText = "HADES";
        Assert.Equal(["hades.exe"], Shown(vm));

        vm.FilterText = "elden";
        Assert.Equal(["eldenring.exe"], Shown(vm));
    }

    [Fact]
    public void TheSelectedGame_StaysInTheList_EvenIfItDoesNotMatch()
    {
        var vm = Games(Game("a.exe"), Game("b.exe"));
        vm.SelectedProfile = vm.Profiles[0];

        vm.FilterText = "b.exe";

        Assert.Equal(["a.exe", "b.exe"], Shown(vm));
    }

    [Fact]
    public void FilterEnabled_HidesTurnedOffGames()
    {
        var vm = Games(Game("a.exe"), Game("off.exe", enabled: false));
        vm.SelectedProfile = null;

        vm.SelectedFilter = vm.FilterOptions.Single(o => o.Filter == GameListFilter.Enabled);

        Assert.Equal(["a.exe"], Shown(vm));
        Assert.True(vm.IsFiltering);
    }

    [Fact]
    public void FilterRunning_ShowsNothing_WhenNothingRuns_AndSaysSo()
    {
        var vm = Games(Game("a.exe"));
        vm.SelectedProfile = null;

        vm.SelectedFilter = vm.FilterOptions.Single(o => o.Filter == GameListFilter.Running);

        Assert.Empty(Shown(vm));
        Assert.True(vm.NoMatches);
    }

    [Fact]
    public void FilteringNeverChangesWhatIsSaved()
    {
        var vm = Games(Game("a.exe"), Game("b.exe"));
        vm.SelectedProfile = null;

        vm.FilterText = "zzz";

        Assert.Equal(2, vm.ToProfiles().Count);
    }
}
