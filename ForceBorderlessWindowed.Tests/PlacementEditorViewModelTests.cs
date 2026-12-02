using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Tests;

public class PlacementEditorViewModelTests
{
    private static readonly MonitorBounds FullHd = new(0, 0, 1920, 1080);

    private static PlacementEditorViewModel EditorFor(WindowPlacement custom)
    {
        var editor = new PlacementEditorViewModel(new PlacementSettings { Mode = PlacementMode.Custom, Custom = custom }, defaultEditor: null);
        editor.SetDisplays([new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true)], FullHd);
        return editor;
    }

    [Fact]
    public void VerticalOffset_IsSavedAndLoadedWithTheCustomValues()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0, 40));
        editor.Vertical = VerticalAnchor.Offset;

        var settings = editor.ToSettings()!;

        Assert.Equal(new WindowPlacement(1280, 720, 0, 40), settings.Custom);
        Assert.Equal(VerticalAnchor.Offset, settings.Vertical);
        Assert.Equal("40", editor.OffsetYText);
    }

    [Fact]
    public void VerticalOffset_TooFarDownForTheHeight_IsAnError()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0, 0));
        editor.Vertical = VerticalAnchor.Offset;

        editor.OffsetYText = "500";

        Assert.NotNull(editor.OffsetYError);
        Assert.False(editor.IsValid);
        Assert.Equal(SettingsField.OffsetY, editor.FirstInvalidField);
    }

    [Fact]
    public void VerticalOffset_IsNotCounted_WhileAnotherModeIsChosen()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0, 0));
        editor.Vertical = VerticalAnchor.Offset;
        editor.OffsetYText = "500";

        editor.IsAutomatic = true;

        Assert.Null(editor.OffsetYError);
        Assert.True(editor.IsValid);
        Assert.Equal(VerticalAnchor.Center, editor.EffectiveVertical);
    }

    [Fact]
    public void UseWorkArea_ChecksAndSavesAgainstTheAreaWithoutTheTaskbar()
    {
        var editor = EditorFor(new WindowPlacement(1920, 1080, 0));
        editor.SetDisplays([new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true, WorkArea: new MonitorBounds(0, 0, 1920, 1040))], FullHd);
        Assert.True(editor.IsValid);

        editor.UseWorkArea = true;
        editor.HeightText = "1060";

        Assert.NotNull(editor.HeightError);   // taller than the 1040 px that are left
        Assert.True(editor.UseWorkArea);
        Assert.True(editor.ToSettings()!.UseWorkArea);
    }

    [Fact]
    public void VerticalOffset_WhileAnotherModeIsChosen_ShowsAndSavesTheCenter()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0, 40));
        editor.Vertical = VerticalAnchor.Offset;

        editor.IsAutomatic = true;

        Assert.True(editor.IsAnchorCenterY);
        Assert.False(editor.IsAnchorOffsetY);
        Assert.Equal(VerticalAnchor.Center, editor.ToSettings()!.Vertical);
    }

    [Fact]
    public void VerticalOffset_InvalidText_StopsCountingOnceAnotherAnchorIsPicked()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0, 0));
        editor.Vertical = VerticalAnchor.Offset;
        editor.OffsetYText = "500";
        Assert.False(editor.IsValid);

        var changed = new List<string?>();
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        editor.IsAnchorTop = true;

        Assert.Null(editor.OffsetYError);
        Assert.True(editor.IsValid);
        Assert.Contains(nameof(PlacementEditorViewModel.OffsetYError), changed);   // the field's error is told to go
        Assert.Contains(nameof(PlacementEditorViewModel.IsValid), changed);
    }

    [Fact]
    public void FitToDisplay_WithLockedAspect_SetsExactlyTheFittedSize()
    {
        var editor = EditorFor(new WindowPlacement(3000, 1080, 0));
        editor.LockAspect = true;
        Assert.True(editor.CanFitToDisplay);

        editor.FitToDisplayCommand.Execute(null);

        Assert.Equal(new WindowPlacement(1920, 1080, 0), editor.ToSettings()!.Custom);
    }

    [Fact]
    public void FitToDisplay_WithLockedAspect_EditingOneSideAfterwardsKeepsTheNewShape()
    {
        var editor = EditorFor(new WindowPlacement(3000, 1080, 0));
        editor.LockAspect = true;
        editor.FitToDisplayCommand.Execute(null);   // 1920 × 1080

        editor.WidthText = "960";

        Assert.Equal("540", editor.HeightText);
    }

    private static DisplayInfo[] TwoDisplaysWithTaskbar(MonitorBounds ultrawide) =>
    [
        new("a", "A", 1, FullHd, IsPrimary: true),
        new("b", "B", 2, ultrawide, IsPrimary: false, WorkArea: new MonitorBounds(ultrawide.Left, ultrawide.Top, ultrawide.Width, ultrawide.Height - 40)),
    ];

    [Fact]
    public void UseWorkArea_TheDefaultsPreview_FollowsTheGamesMonitorWithoutItsTaskbar()
    {
        var ultrawide = new MonitorBounds(1920, 0, 3440, 1440);
        var defaultEditor = new PlacementEditorViewModel(new PlacementSettings { Display = DisplayTarget.Current, UseWorkArea = true }, defaultEditor: null);
        var usingDefault = new PlacementEditorViewModel(null, defaultEditor);
        foreach (var editor in new[] { defaultEditor, usingDefault })
        {
            editor.SetDisplays(TwoDisplaysWithTaskbar(ultrawide), FullHd);
        }

        usingDefault.GameMonitor = ultrawide;

        Assert.Equal(1400, usingDefault.Preview!.MonitorHeight);
    }

    [Fact]
    public async Task UseWorkArea_ShowOnDisplay_OutlinesTheWorkAreaOfTheGamesMonitor()
    {
        var ultrawide = new MonitorBounds(1920, 0, 3440, 1440);
        var screen = new Fakes.NoScreenPreview();
        var editor = new PlacementEditorViewModel(
            new PlacementSettings { Display = DisplayTarget.Current, UseWorkArea = true }, defaultEditor: null)
        {
            ScreenPreview = screen,
            RunningGameProvider = () => new RunningGameWindow(ultrawide, null),
        };
        editor.SetDisplays(TwoDisplaysWithTaskbar(ultrawide), FullHd);

        await editor.ShowOnDisplayCommand.ExecuteAsync(null);

        var shown = Assert.Single(screen.Shown);
        Assert.Equal(1400, shown.Monitor.Height);
    }

    [Fact]
    public void LockAspect_MakesTheOtherSideFollow()
    {
        var editor = EditorFor(new WindowPlacement(1600, 900, 0));
        editor.LockAspect = true;

        editor.WidthText = "800";
        Assert.Equal(450, editor.Height);

        editor.HeightText = "270";
        Assert.Equal(480, editor.Width);
    }

    [Fact]
    public void WithoutLockAspect_TheSidesAreIndependent()
    {
        var editor = EditorFor(new WindowPlacement(1600, 900, 0));

        editor.WidthText = "800";

        Assert.Equal(900, editor.Height);
    }

    [Theory]
    [InlineData(0.1, 0.1, HorizontalAnchor.Left, VerticalAnchor.Top)]
    [InlineData(0.5, 0.5, HorizontalAnchor.Center, VerticalAnchor.Center)]
    [InlineData(0.9, 0.95, HorizontalAnchor.Right, VerticalAnchor.Bottom)]
    public void ClickOnThePreview_PicksTheSideOrTheMiddle(double x, double y, HorizontalAnchor horizontal, VerticalAnchor vertical)
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0));

        editor.SetAnchorFromPreview(x, y);

        Assert.Equal((horizontal, vertical), (editor.Horizontal, editor.Vertical));
    }

    [Fact]
    public void ClickOnThePreview_DoesNothing_WhileTheDefaultIsInUse()
    {
        var defaultEditor = new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null);
        var editor = new PlacementEditorViewModel(null, defaultEditor);

        editor.SetAnchorFromPreview(0.1, 0.1);

        Assert.True(editor.IsUseDefault);
        Assert.Equal(VerticalAnchor.Center, editor.Vertical);
    }

    [Fact]
    public void IdentifyDisplays_NeedsSeveralDisplays_AndSendsTheirNumbers()
    {
        var screen = new Fakes.NoScreenPreview();
        var editor = new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null) { ScreenPreview = screen };
        editor.SetDisplays([new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true)], FullHd);
        Assert.False(editor.CanIdentify);

        editor.SetDisplays(
            [new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true), new DisplayInfo("b", "B", 2, new MonitorBounds(1920, 0, 1920, 1080), IsPrimary: false)],
            FullHd);
        editor.IdentifyDisplaysCommand.Execute(null);

        Assert.True(editor.CanIdentify);
        Assert.Equal(["1", "2"], screen.Identified.Select(d => d.Label));
    }

    [Fact]
    public void SavedValues_TooLargeForTheDisplay_AreAWarning_NotAnError()
    {
        var editor = EditorFor(new WindowPlacement(2560, 1440, 0));

        Assert.True(editor.IsValid);
        Assert.Null(editor.WidthError);
        Assert.NotNull(editor.FitWarning);
    }

    [Fact]
    public void EditedValues_TooLargeForTheDisplay_AreAnError()
    {
        var editor = EditorFor(new WindowPlacement(2560, 1440, 0));

        editor.WidthText = "2561";

        Assert.False(editor.IsValid);
        Assert.NotNull(editor.WidthError);
        Assert.Null(editor.FitWarning);
    }

    [Fact]
    public void OldCustomSettings_KeepTheirExactOffset()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 100));

        Assert.True(editor.IsAnchorOffset);
        Assert.True(editor.ShowOffsetX);
        Assert.Equal(100, editor.Preview!.X);
        Assert.Equal(HorizontalAnchor.Offset, editor.ToSettings()!.Horizontal);
    }

    [Theory]
    [InlineData(HorizontalAnchor.Left, VerticalAnchor.Top, 0, 0)]
    [InlineData(HorizontalAnchor.Right, VerticalAnchor.Bottom, 640, 360)]
    [InlineData(HorizontalAnchor.Center, VerticalAnchor.Center, 320, 180)]
    public void Anchors_AreSaved_AndShownInThePreview(HorizontalAnchor horizontal, VerticalAnchor vertical, int x, int y)
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 100));

        editor.Horizontal = horizontal;
        editor.Vertical = vertical;

        Assert.False(editor.ShowOffsetX);
        Assert.Equal((x, y), (editor.Preview!.X, editor.Preview.Y));
        Assert.Equal((horizontal, vertical), (editor.ToSettings()!.Horizontal, editor.ToSettings()!.Vertical));
        Assert.True(editor.IsEdit(nameof(PlacementEditorViewModel.Horizontal)));
        Assert.True(editor.IsEdit(nameof(PlacementEditorViewModel.Vertical)));
    }

    [Fact]
    public void WithAnAnchor_TheOffsetNoLongerCounts()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 100));

        editor.OffsetXText = "abc";
        Assert.False(editor.IsValid);

        // The hidden field's error would block saving otherwise; a too large offset doesn't matter either
        editor.Horizontal = HorizontalAnchor.Right;
        Assert.Null(editor.OffsetXError);
        Assert.True(editor.IsValid);
    }

    [Fact]
    public void ExactOffset_IsOnlyForCustom()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 100));

        editor.IsAutomatic = true;

        Assert.True(editor.IsAnchorCenterX);   // Automatic has no offset: centered
        Assert.Equal(HorizontalAnchor.Center, editor.ToSettings()!.Horizontal);

        editor.IsCustom = true;
        Assert.True(editor.IsAnchorOffset);    // still chosen for Custom
    }

    [Theory]
    [InlineData(PlacementPreset.FillDisplay, PlacementMode.Automatic, 0, 0, HorizontalAnchor.Center)]
    [InlineData(PlacementPreset.LeftHalf, PlacementMode.Custom, 960, 1080, HorizontalAnchor.Left)]
    [InlineData(PlacementPreset.RightHalf, PlacementMode.Custom, 960, 1080, HorizontalAnchor.Right)]
    [InlineData(PlacementPreset.Centered16x9, PlacementMode.Automatic, 0, 0, HorizontalAnchor.Center)]
    [InlineData(PlacementPreset.Left16x9, PlacementMode.Automatic, 0, 0, HorizontalAnchor.Left)]
    [InlineData(PlacementPreset.Right16x9, PlacementMode.Automatic, 0, 0, HorizontalAnchor.Right)]
    public void Presets_FillInTheEditor(PlacementPreset preset, PlacementMode mode, int width, int height, HorizontalAnchor horizontal)
    {
        // Start from something else entirely: 4:3, kept shape, bottom
        var editor = new PlacementEditorViewModel(new PlacementSettings
        {
            Mode = PlacementMode.GameSize, AspectRatio = AspectRatio.Standard4x3, KeepAspectRatio = true, Vertical = VerticalAnchor.Bottom,
        }, defaultEditor: null);
        editor.SetDisplays([new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true)], FullHd);

        Assert.True(editor.ApplyPresetCommand.CanExecute(preset));
        editor.ApplyPresetCommand.Execute(preset);

        var settings = editor.ToSettings()!;
        Assert.Equal(mode, settings.Mode);
        Assert.Equal((horizontal, VerticalAnchor.Center), (settings.Horizontal, settings.Vertical));
        if (mode == PlacementMode.Custom)
        {
            Assert.Equal((width, height), (settings.Custom!.Width, settings.Custom.Height));
        }
        else
        {
            var expected = preset == PlacementPreset.FillDisplay ? AspectRatio.FillDisplay : AspectRatio.Widescreen16x9;
            Assert.Equal((expected, false), (settings.AspectRatio, settings.KeepAspectRatio));
        }

        Assert.True(editor.IsValid);
    }

    [Fact]
    public void Presets_NeedTheDisplays()
    {
        var editor = new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null);

        Assert.False(editor.ApplyPresetCommand.CanExecute(PlacementPreset.LeftHalf));
    }

    [Fact]
    public void Summary_SaysWhereTheWindowIs()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 100));
        editor.Horizontal = HorizontalAnchor.Left;
        editor.Vertical = VerticalAnchor.Top;

        Assert.Contains("1280 × 720", editor.Summary);
        Assert.Contains(ForceBorderlessWindowed.Resources.Strings.Placement_Position_Left, editor.Summary);
        Assert.Contains(ForceBorderlessWindowed.Resources.Strings.Placement_Position_Top, editor.Summary);
    }

    [Fact]
    public void PickingAnotherDisplay_KeepsTheCustomValues()
    {
        var ultrawide = new MonitorBounds(1920, 0, 3440, 1440);
        var editor = new PlacementEditorViewModel(
            new PlacementSettings { Mode = PlacementMode.Custom, Custom = new WindowPlacement(1280, 720, 100) }, defaultEditor: null);
        editor.SetDisplays([new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true), new DisplayInfo("b", "B", 2, ultrawide, IsPrimary: false)], FullHd);
        var original = editor.SelectedDisplay;

        editor.SelectedDisplay = editor.DisplayOptions.Single(o => o.Id == "b");
        Assert.Equal(new WindowPlacement(1280, 720, 100), editor.ToSettings()!.Custom);

        editor.SelectedDisplay = original;
        Assert.Equal(new WindowPlacement(1280, 720, 100), editor.ToSettings()!.Custom);
    }

    [Fact]
    public void PickingAnotherDisplay_UpdatesTheHiddenUntouchedPrefill()
    {
        var ultrawide = new MonitorBounds(1920, 0, 3440, 1440);
        var editor = new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null);
        editor.SetDisplays([new DisplayInfo("a", "A", 1, FullHd, IsPrimary: true), new DisplayInfo("b", "B", 2, ultrawide, IsPrimary: false)], FullHd);
        Assert.Equal((1920, 1080), (editor.Width, editor.Height));

        editor.SelectedDisplay = editor.DisplayOptions.Single(o => o.Id == "b");
        editor.IsCustom = true;

        Assert.Equal(new WindowPlacement(2560, 1440, 440), editor.ToSettings()!.Custom);
    }

    [Fact]
    public void FitToDisplay_ShrinksOnlyWhatIsTooLarge()
    {
        var editor = EditorFor(new WindowPlacement(1600, 1440, 500));
        Assert.NotNull(editor.FitWarning);
        Assert.True(editor.CanFitToDisplay);

        editor.FitToDisplayCommand.Execute(null);

        Assert.Equal(new WindowPlacement(1600, 1080, 320), editor.ToSettings()!.Custom);
        Assert.Null(editor.FitWarning);
        Assert.False(editor.CanFitToDisplay);
        Assert.True(editor.IsValid);
    }

    [Fact]
    public void SavedValues_ThatFit_GiveNoWarning()
    {
        var editor = EditorFor(new WindowPlacement(1280, 720, 0));

        Assert.True(editor.IsValid);
        Assert.Null(editor.FitWarning);
    }

    [Fact]
    public void KeepAspectRatio_ChangesTheAutomaticSize_AndIsSaved()
    {
        var editor = new PlacementEditorViewModel(new PlacementSettings(), defaultEditor: null);
        var monitor = new MonitorBounds(0, 0, 1920, 1200);
        editor.SetDisplays([new DisplayInfo("a", "A", 1, monitor, IsPrimary: true)], monitor);

        Assert.Equal(new WindowPlacement(1920, 1200, 0), editor.AutomaticPlacement);

        editor.KeepAspectRatio = true;

        Assert.Equal(new WindowPlacement(1920, 1080, 0), editor.AutomaticPlacement);
        Assert.True(editor.ToSettings()!.KeepAspectRatio);
        Assert.True(editor.IsEdit(nameof(PlacementEditorViewModel.KeepAspectRatio)));
    }

    [Fact]
    public void DisplayTheGameIsOn_PreviewFollowsTheRunningGame_AlsoUnderUseDefault()
    {
        var ultrawide = new MonitorBounds(1920, 0, 3440, 1440);
        DisplayInfo[] displays = [new("a", "A", 1, FullHd, IsPrimary: true), new("b", "B", 2, ultrawide, IsPrimary: false)];

        var defaultEditor = new PlacementEditorViewModel(new PlacementSettings { Display = DisplayTarget.Current }, defaultEditor: null);
        var own = new PlacementEditorViewModel(new PlacementSettings { Display = DisplayTarget.Current }, defaultEditor);
        var usingDefault = new PlacementEditorViewModel(null, defaultEditor);
        foreach (var editor in new[] { defaultEditor, own, usingDefault })
        {
            editor.SetDisplays(displays, FullHd);   // the settings window is on the Full HD monitor
        }

        Assert.Equal(1920, own.Preview!.MonitorWidth);
        Assert.Equal(1920, usingDefault.Preview!.MonitorWidth);

        // The game runs on the ultrawide one
        own.GameMonitor = ultrawide;
        usingDefault.GameMonitor = ultrawide;

        Assert.Equal(3440, own.Preview!.MonitorWidth);
        Assert.Equal(new WindowPlacement(2560, 1440, 440), own.AutomaticPlacement);
        Assert.Equal(3440, usingDefault.Preview!.MonitorWidth);
        Assert.Equal(2560, usingDefault.Preview!.Width);
        Assert.Equal(1920, defaultEditor.Preview!.MonitorWidth);   // the default itself has no game

        // The texts say the same as the preview, not the default's own 1920 × 1080
        const string size = "2560 × 1440";
        Assert.Contains(size, usingDefault.Summary);
        Assert.Contains(size, usingDefault.DefaultSummary);
        Assert.DoesNotContain(size, defaultEditor.Summary);

        // Closed again: back to the guess
        own.GameMonitor = null;
        Assert.Equal(1920, own.Preview!.MonitorWidth);
    }

    [Fact]
    public void MarkSaved_OversizedValuesThatWereSaved_AreAWarningAgain_NotAnError()
    {
        var editor = EditorFor(new WindowPlacement(2560, 1440, 0));
        editor.WidthText = "2561";
        Assert.False(editor.IsValid);   // edited and too large: an error until it is saved

        editor.MarkSaved();

        Assert.True(editor.IsValid);
        Assert.Null(editor.WidthError);
        Assert.NotNull(editor.FitWarning);
    }

    [Fact]
    public void MarkSaved_TakesOverTheDisplayNameOfTheNewlySavedDisplay()
    {
        var other = new MonitorBounds(1920, 0, 2560, 1440);
        var editor = new PlacementEditorViewModel(
            new PlacementSettings { Display = DisplayTarget.Specific, DisplayId = "a", DisplayName = "Name as saved" },
            defaultEditor: null);
        editor.SetDisplays([new DisplayInfo("a", "Renamed A", 1, FullHd, IsPrimary: true), new DisplayInfo("b", "B", 2, other, IsPrimary: false)], FullHd);

        // The saved display keeps its saved name: a changed label alone is no edit
        Assert.Equal("Name as saved", editor.ToSettings()!.DisplayName);

        editor.SelectedDisplay = editor.DisplayOptions.Single(o => o.Id == "b");
        Assert.Equal("B", editor.ToSettings()!.DisplayName);
        editor.MarkSaved();

        // B is the saved one now; going back to A uses A's current name, the old saved name is gone
        editor.SelectedDisplay = editor.DisplayOptions.Single(o => o.Id == "a");
        Assert.Equal("Renamed A", editor.ToSettings()!.DisplayName);
    }
}
