using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.Tests.Fakes;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

/// <summary>What Save does: what it refuses, what it saves, and how a declined autostart change is reported.</summary>
public class SettingsViewModelSaveTests
{
    /// <summary>Autostart whose change result the test decides.</summary>
    private sealed class ScriptedAutostart : IAutostartService
    {
        public AutostartMode Mode { get; private set; } = AutostartMode.Off;

        public AutostartChangeResult Result { get; set; } = AutostartChangeResult.Changed;

        public List<AutostartMode> Requested { get; } = [];

        public bool CanStartElevated => true;

        public Task<AutostartMode> GetModeAsync() => Task.FromResult(Mode);

        public Task<AutostartChangeResult> SetModeAsync(AutostartMode mode)
        {
            Requested.Add(mode);
            if (Result == AutostartChangeResult.Changed)
            {
                Mode = mode;
            }

            return Task.FromResult(Result);
        }

        public Task<bool> IsElevatedCopyOutdatedAsync() => Task.FromResult(false);

        public Task<AutostartChangeResult> UpdateElevatedCopyAsync() => Task.FromResult(AutostartChangeResult.Changed);
    }

    private readonly GameProfile _game = new() { ExecutableName = "game.exe" };
    private readonly FakeSettingsService _settings;
    private readonly ScriptedAutostart _autostart = new();
    private readonly SettingsViewModel _vm;

    public SettingsViewModelSaveTests()
    {
        // The editor writes the horizontal anchor out in full; the real settings service fills it in the same way on load
        _settings = new FakeSettingsService(new AppSettings
        {
            DefaultPlacement = new PlacementSettings { Horizontal = HorizontalAnchor.Center },
            Games = [_game],
        });
        var desktop = new FakeDesktop();
        _vm = new SettingsViewModel(_settings, _autostart, desktop, desktop, new NoStatuses(), new NoIcons(),
            new NoHotkeys(), new FakeShell(), new NoScreenPreview(), desktop, NullLogger<SettingsViewModel>.Instance);
        _vm.UpdateDisplays(1);   // the window does this when it is created: the placement editors need a monitor
    }

    [Fact]
    public async Task HasUnsavedChanges_FollowsEditsAndSaves()
    {
        Assert.False(_vm.HasUnsavedChanges);
        Assert.False(_vm.SaveCommand.CanExecute(null));

        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Dark);
        Assert.True(_vm.HasUnsavedChanges);
        Assert.True(_vm.SaveCommand.CanExecute(null));

        Assert.True(await _vm.SaveChangesAsync());

        Assert.False(_vm.HasUnsavedChanges);
        Assert.Equal(AppTheme.Dark, _settings.Current.Theme);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task Save_WhenTheFileCantBeWritten_SaysSoInTheWindow_AndKeepsTheEdits(Type failure)
    {
        _settings.SaveFailure = (Exception)Activator.CreateInstance(failure, "disk is full")!;
        _vm.General.StartWithWindows = true;
        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Dark);

        var saved = await _vm.SaveChangesAsync();

        Assert.False(saved);
        Assert.Contains("disk is full", _vm.SaveProblem);
        Assert.True(_vm.HasSaveProblem);
        Assert.True(_vm.HasUnsavedChanges);
        Assert.Equal(AppTheme.System, _settings.Current.Theme);
        Assert.Empty(_autostart.Requested);   // nothing else is changed while the settings file can't be written

        // Edited again: the message is outdated, and a save that works now goes through
        _settings.SaveFailure = null;
        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Light);
        Assert.Null(_vm.SaveProblem);
        Assert.True(await _vm.SaveChangesAsync());
        Assert.Equal(AppTheme.Light, _settings.Current.Theme);
    }

    [Theory]
    [InlineData("99999")]
    [InlineData("abc")]
    [InlineData("-1")]
    public async Task Save_WithAnInvalidStartupDelay_SavesNothing_AndSaysWhereTheProblemIs(string text)
    {
        var profile = _vm.Games.Profiles.Single();
        profile.StartupDelayText = text;
        InputErrorLocation? error = null;
        _vm.InputErrorFound += (_, location) => error = location;

        var saved = await _vm.SaveChangesAsync();

        Assert.False(saved);
        Assert.NotNull(error);
        Assert.Equal(SettingsTab.Games, error.Tab);
        Assert.Same(profile, error.Profile);
        Assert.Equal(SettingsField.StartupDelay, error.Field);
        Assert.Equal(0, _settings.Current.Games.Single().StartupDelaySeconds);
        Assert.True(_vm.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_WithAnInvalidField_SavesNothing_AndSaysWhereTheProblemIs()
    {
        var profile = _vm.Games.Profiles.Single();
        profile.ExecutableName = "";
        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Dark);
        InputErrorLocation? error = null;
        _vm.InputErrorFound += (_, location) => error = location;

        var saved = await _vm.SaveChangesAsync();

        Assert.False(saved);
        Assert.NotNull(error);
        Assert.Equal(SettingsTab.Games, error.Tab);
        Assert.Same(profile, error.Profile);
        Assert.Equal(AppTheme.System, _settings.Current.Theme);   // nothing went to the file
        Assert.True(_vm.HasUnsavedChanges);   // the invalid input counts as a change too
    }

    [Fact]
    public async Task Save_AutostartChanged_IsHandedToTheService_AndSavedWithTheRest()
    {
        _vm.General.StartWithWindows = true;
        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Light);

        Assert.True(await _vm.SaveChangesAsync());

        Assert.Equal([AutostartMode.Normal], _autostart.Requested);
        Assert.Equal(AppTheme.Light, _settings.Current.Theme);
        Assert.Null(_vm.SaveProblem);
        Assert.False(_vm.HasUnsavedChanges);
    }

    [Fact]
    public async Task Save_AutostartDeclined_KeepsTheOtherSettings_AndKeepsTheChangeUnsaved()
    {
        _autostart.Result = AutostartChangeResult.NotChanged;
        _vm.General.StartWithWindows = true;
        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Dark);

        var saved = await _vm.SaveChangesAsync();

        Assert.False(saved);
        Assert.Equal(AppTheme.Dark, _settings.Current.Theme);   // the rest is saved
        Assert.Equal(Strings.Settings_AutostartNotChanged_OthersSaved, _vm.SaveProblem);
        Assert.True(_vm.HasUnsavedChanges);   // the checkbox still differs from what is registered
    }

    [Fact]
    public async Task Save_AutostartDeclined_WithNothingElseChanged_UsesTheShortMessage()
    {
        _autostart.Result = AutostartChangeResult.NotChanged;
        _vm.General.StartWithWindows = true;

        await _vm.SaveChangesAsync();

        Assert.Equal(Strings.Settings_AutostartNotChanged, _vm.SaveProblem);
    }

    [Fact]
    public async Task Save_AdminCopyInUse_SaysSo()
    {
        _autostart.Result = AutostartChangeResult.CopyInUse;
        _vm.General.StartWithWindows = true;

        await _vm.SaveChangesAsync();

        Assert.Equal(Strings.Settings_AutostartInUse, _vm.SaveProblem);
    }

    [Fact]
    public async Task EditingAfterAProblem_ClearsTheMessage()
    {
        _autostart.Result = AutostartChangeResult.NotChanged;
        _vm.General.StartWithWindows = true;
        await _vm.SaveChangesAsync();
        Assert.NotNull(_vm.SaveProblem);

        _vm.General.SelectedTheme = _vm.General.Themes.First(t => t.Theme == AppTheme.Dark);

        Assert.Null(_vm.SaveProblem);
    }

    [Fact]
    public void DiscardChanges_BringsEveryTabBackToWhatIsSaved_InPlace()
    {
        var games = _vm.Games;
        var originalProfile = games.Profiles.Single();

        // Edits in all three tabs: a renamed game and a new one, a theme, a hotkey
        originalProfile.DisplayName = "Renamed";
        games.AddManuallyCommand.Execute(null);
        games.Profiles.Last().ExecutableName = "new.exe";
        _vm.General.SelectedTheme = _vm.General.Themes.Single(t => t.Theme == AppTheme.Dark);
        _vm.Hotkeys.PlaySounds = !_settings.Current.Hotkeys.PlaySounds;
        Assert.True(_vm.HasUnsavedChanges);

        _vm.DiscardChanges();

        Assert.False(_vm.HasUnsavedChanges);
        Assert.Same(games, _vm.Games);   // the same view model: the window keeps its bindings
        var back = Assert.Single(games.Profiles);
        Assert.Equal(_game.Id, back.Id);
        Assert.Null(back.DisplayName);
        Assert.Equal(AppTheme.System, _vm.General.SelectedTheme.Theme);
        Assert.Equal(_settings.Current.Hotkeys.PlaySounds, _vm.Hotkeys.PlaySounds);
        Assert.Same(back, games.SelectedProfile);
    }

    [Fact]
    public void DiscardChanges_AfterRemovingTheGame_PutsItBack()
    {
        _vm.Games.RemoveCommand.Execute(null);
        Assert.Empty(_vm.Games.Profiles);

        _vm.DiscardChanges();

        Assert.Equal("game.exe", Assert.Single(_vm.Games.Profiles).ExecutableName);
        Assert.False(_vm.HasUnsavedChanges);
    }
}
