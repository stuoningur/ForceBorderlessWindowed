using System.ComponentModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;

namespace ForceBorderlessWindowed.ViewModels;

public enum PlacementChoice
{
    UseDefault,
    Automatic,
    Custom,
    GameSize,
}

/// <summary>Common placements the editor can fill in at once, see <see cref="PlacementEditorViewModel.ApplyPresetCommand"/>.</summary>
public enum PlacementPreset
{
    FillDisplay,
    Centered16x9,
    Left16x9,
    Right16x9,
    LeftHalf,
    RightHalf,
}

/// <summary>An entry of the presets menu.</summary>
public sealed record PresetOption(PlacementPreset Preset, string Label);

/// <summary>
/// Editor for a <see cref="PlacementSettings"/>. Used for the global default (no "Use default" option)
/// and for each game (with "Use default", which then shows what the default currently resolves to).
/// </summary>
public partial class PlacementEditorViewModel : ObservableObject
{
    private readonly PlacementEditorViewModel? _defaultEditor;
    private bool _customValuesInitialized;

    /// <summary>The custom values as saved; null if there were none. See <see cref="IsSavedCustomUnchanged"/>.</summary>
    private WindowPlacement? _savedCustom;

    /// <summary>The saved display choice, used until the display list is known (and to keep "not connected" ones).</summary>
    private (DisplayTarget Target, string? Id, string? Name) _savedDisplay;

    private IReadOnlyList<DisplayInfo> _displays = [];

    /// <summary>True while SetDisplays replaces the list: selection changes then don't come from the user.</summary>
    private bool _rebuildingOptions;
    private MonitorBounds? _windowMonitor;

    /// <summary>The monitor the selected display resolves to: basis for the preview (see also _fitMonitor).</summary>
    private MonitorBounds? _monitor;

    /// <param name="settings">The saved placement; null = "Use default".</param>
    /// <param name="defaultEditor">The editor of the global default, or null if this IS the global default.</param>
    public PlacementEditorViewModel(PlacementSettings? settings, PlacementEditorViewModel? defaultEditor)
    {
        _defaultEditor = defaultEditor;

        Choice = ChoiceFor(settings);

        // Kept while Custom is selected (and saved with it), so switching back to Automatic restores it
        SelectedAspectRatio = AspectRatios.FirstOrDefault(r => r.Ratio == settings?.AspectRatio) ?? AspectRatios[0];
        KeepAspectRatio = settings?.KeepAspectRatio ?? false;

        // As saved; older files without it get what they did back then (Custom: its offset, the rest: centered)
        Horizontal = settings?.EffectiveHorizontal() ?? HorizontalAnchor.Center;
        Vertical = settings?.Vertical ?? VerticalAnchor.Center;
        UseWorkArea = settings?.UseWorkArea ?? false;

        _savedCustom = settings is { Mode: PlacementMode.Custom } ? settings.Custom : null;

        if (settings?.Custom is { } custom)
        {
            // Through the texts: a saved value equal to the number's default (an offset of 0) wouldn't count as a
            // change of the number, and the field would stay empty
            WidthText = custom.Width.ToString(CultureInfo.CurrentCulture);
            HeightText = custom.Height.ToString(CultureInfo.CurrentCulture);
            OffsetXText = custom.OffsetX.ToString(CultureInfo.CurrentCulture);
            OffsetYText = custom.OffsetY.ToString(CultureInfo.CurrentCulture);
            _customValuesInitialized = true;
        }

        _savedDisplay = settings is null
            ? (DisplayTarget.Primary, null, null)
            : (settings.Display, settings.DisplayId, settings.DisplayName);

        if (defaultEditor is not null)
        {
            // Keep "Currently: ..." up to date while the default is being edited on the other tab
            defaultEditor.PropertyChanged += OnDefaultEditorChanged;
        }
    }

    public bool CanUseDefault => _defaultEditor is not null;

    private PlacementChoice ChoiceFor(PlacementSettings? settings) => settings switch
    {
        null when CanUseDefault => PlacementChoice.UseDefault,
        { Mode: PlacementMode.Custom } => PlacementChoice.Custom,
        { Mode: PlacementMode.GameSize } => PlacementChoice.GameSize,
        _ => PlacementChoice.Automatic,
    };

    /// <summary>
    /// Puts every choice back to <paramref name="settings"/>, as an edit: it takes effect with Save, and Close without
    /// saving undoes it (used by "Reset to defaults"). Without custom values the custom fields get the automatic values
    /// of the display, as on a fresh game.
    /// </summary>
    public void ResetTo(PlacementSettings settings)
    {
        Choice = ChoiceFor(settings);
        SelectedAspectRatio = AspectRatios.FirstOrDefault(r => r.Ratio == settings.AspectRatio) ?? AspectRatios[0];
        KeepAspectRatio = settings.KeepAspectRatio;
        Horizontal = settings.EffectiveHorizontal();
        Vertical = settings.Vertical;
        UseWorkArea = settings.UseWorkArea;
        if (DisplayOptions.Count > 0)
        {
            SelectedDisplay = DisplayOptions.FirstOrDefault(o => o.Matches(settings.Display, settings.DisplayId)) ?? DisplayOptions[0];
        }

        if (settings.Custom is { } custom)
        {
            Prefill(custom);
            _prefill = null;   // real values, not a pre-fill
        }
        else if (AutomaticPlacement is { } automatic)
        {
            Prefill(automatic);
        }
    }

    /// <summary>For "Show on display"; null = no such button (set by the tab that owns this editor).</summary>
    public IScreenPreview? ScreenPreview
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(CanShowOnDisplay));
            OnPropertyChanged(nameof(CanIdentify));
            IdentifyDisplaysCommand.NotifyCanExecuteChanged();
            ShowOnDisplayCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>
    /// The game's window right now (its monitor and inner size), for "Show on display"; null if it isn't running.
    /// Only for a game's editor (the default has no game). Asks Windows, so only called on a click.
    /// </summary>
    public Func<RunningGameWindow?>? RunningGameProvider { get; set; }

    /// <summary>
    /// The monitor the game's window is on, while it runs (refreshed with the running markers); null otherwise and
    /// for the default's editor. For "the display the game is on" it replaces the settings window's monitor as the
    /// guess, so preview, summary and "Show on display" show where the watcher really puts the window.
    /// </summary>
    public MonitorBounds? GameMonitor
    {
        get;
        set
        {
            if (field == value)
            {
                return;
            }

            field = value;
            UpdateMonitor();
            OnSummaryChanged();
            OnPropertyChanged(nameof(DefaultSummary));   // "Use default" on the game's display: see DefaultOnGameMonitor
        }
    }

    /// <summary>Whether the game runs: "Show on display" for the game's own size needs its window.</summary>
    public bool IsGameRunning
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnShowOnDisplayChanged();
            }
        }
    }

    /// <summary>The editor whose choice applies: the default's for "Use default".</summary>
    private PlacementEditorViewModel Effective => Choice == PlacementChoice.UseDefault && _defaultEditor is not null ? _defaultEditor : this;

    public bool CanShowOnDisplay => ScreenPreview is not null;

    /// <summary>The game's own size, but no running game to take it from: says why the button is off.</summary>
    public bool ShowOnDisplayNeedsGame =>
        ScreenPreview is not null && Effective.Choice == PlacementChoice.GameSize && !(IsGameRunning && RunningGameProvider is not null);

    private void OnShowOnDisplayChanged()
    {
        OnPropertyChanged(nameof(ShowUseGameSize));
        UseGameSizeCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(ShowOnDisplayNeedsGame));
        ShowOnDisplayCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Puts each display's number on it for a moment, so "Display 2" can be told from "Display 3" on a desk of monitors.</summary>
    [RelayCommand(CanExecute = nameof(CanIdentifyDisplays))]
    private void IdentifyDisplays() =>
        ScreenPreview?.Identify([.. _displays.Select(d => (d.Bounds, d.Number.ToString(CultureInfo.CurrentCulture)))]);

    private bool CanIdentifyDisplays() => ScreenPreview is not null && _displays.Count > 1;

    /// <summary>Several displays: the numbers button is worth showing.</summary>
    public bool CanIdentify => ScreenPreview is not null && _displays.Count > 1;

    /// <summary>The running game's current size goes into the width and height fields (Custom).</summary>
    [RelayCommand(CanExecute = nameof(CanUseGameSize))]
    private async Task UseGameSizeAsync()
    {
        if (RunningGameProvider is not { } provider)
        {
            return;
        }

        RunningGameWindow? game = null;
        try
        {
            game = await Task.Run(provider);   // asks another program's window: not on the UI thread
        }
        catch (Win32Exception)
        {
            // The window went away or a display change is going on: nothing to take
        }

        if (game?.ClientSize is { Width: > 0, Height: > 0 } size)
        {
            SetSize(size.Width, size.Height);
        }
    }

    /// <summary>
    /// Width and height set in code (a preset, "Fit to display", the game's size): both are taken as they are, not made
    /// to follow the locked ratio one after the other. The ratio then is the new one, as if the lock had just been switched on.
    /// </summary>
    private void SetSize(int width, int height)
    {
        _adjusting = true;
        try
        {
            WidthText = width.ToString(CultureInfo.CurrentCulture);
            HeightText = height.ToString(CultureInfo.CurrentCulture);
        }
        finally
        {
            _adjusting = false;
        }

        _lockedRatio = LockAspect && Width > 0 && Height > 0 ? (double)Width / Height : 0;
    }

    private bool CanUseGameSize() => IsGameRunning && RunningGameProvider is not null;

    /// <summary>"Use current game size" is only offered while the game runs and Custom is chosen.</summary>
    public bool ShowUseGameSize => RunningGameProvider is not null && IsGameRunning;

    /// <summary>
    /// Width and height keep their ratio while one of them is edited. The ratio is the one the two fields have when it is
    /// switched on (and again when one of them is typed to a different shape while it is off).
    /// </summary>
    [ObservableProperty]
    public partial bool LockAspect { get; set; }

    private double _lockedRatio;
    private bool _adjusting;

    partial void OnLockAspectChanged(bool value) => _lockedRatio = value && Width > 0 && Height > 0 ? (double)Width / Height : 0;

    /// <summary>One side was edited with the ratio locked: the other follows.</summary>
    private void FollowRatio(bool widthChanged, int value)
    {
        if (!LockAspect || _adjusting || _lockedRatio <= 0 || value <= 0)
        {
            return;
        }

        _adjusting = true;
        try
        {
            if (widthChanged)
            {
                Height = Math.Max(1, (int)Math.Round(value / _lockedRatio));
            }
            else
            {
                Width = Math.Max(1, (int)Math.Round(value * _lockedRatio));
            }
        }
        finally
        {
            _adjusting = false;
        }
    }

    /// <summary>Outlines the effective placement on the real monitor for a moment (see IScreenPreview).</summary>
    [RelayCommand(CanExecute = nameof(CanShowOnDisplayNow))]
    private async Task ShowOnDisplayAsync()
    {
        var source = Effective;
        if (ScreenPreview is not { } screen || source._monitor is not { } monitor)
        {
            return;
        }

        // Looking for the game's window asks Windows about other programs' windows, which can wait for a game that
        // hangs: not on the UI thread
        RunningGameWindow? game = null;
        if (RunningGameProvider is { } provider)
        {
            try
            {
                game = await Task.Run(provider);
            }
            catch (Win32Exception)
            {
                // Asked in the middle of a display change, or the window just went away: the settings window's
                // monitor stands in, as for a game that isn't running
            }
        }

        // "The display the game is on": the game's monitor if it runs (the watcher uses that one too), otherwise the
        // settings window's monitor stands in, as in the preview above
        if (source.SelectedDisplay?.Target == DisplayTarget.Current && game is not null)
        {
            monitor = PlacementCalculator.AreaOf(new PlacementSettings { UseWorkArea = source.UseWorkArea }, game.Monitor, source._displays);
        }

        // The game's own size needs the running game's size (the button is off without it)
        if (source.ToSettings() is not { } settings
            || (settings.Mode == PlacementMode.GameSize && game?.ClientSize is null))
        {
            return;
        }

        // The same calculation as the watcher's
        var placement = PlacementCalculator.Resolve(settings, settings, monitor, game?.ClientSize);
        screen.Show(monitor, placement, string.Format(CultureInfo.CurrentCulture, "{0} × {1}", placement.Width, placement.Height));
    }

    private bool CanShowOnDisplayNow()
    {
        var source = Effective;
        return ScreenPreview is not null && source._monitor is not null
            && (source.Choice != PlacementChoice.Custom || source.IsValid)
            && !ShowOnDisplayNeedsGame;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUseDefault), nameof(IsAutomatic), nameof(IsCustom), nameof(IsGameSize),
        nameof(ShowDisplaySelection), nameof(EffectiveHorizontal), nameof(IsAnchorLeft), nameof(IsAnchorCenterX),
        nameof(IsAnchorRight), nameof(IsAnchorOffset), nameof(ShowOffsetX), nameof(EffectiveVertical), nameof(IsAnchorTop),
        nameof(IsAnchorCenterY), nameof(IsAnchorBottom), nameof(IsAnchorOffsetY), nameof(ShowOffsetY))]
    public partial PlacementChoice Choice { get; set; }

    // One bool per RadioButton: IsChecked binds to bools, and setting false is ignored,
    // because the RadioButton group unchecks the old one when another one is checked.
    public bool IsUseDefault
    {
        get => Choice == PlacementChoice.UseDefault;
        set { if (value) { Choice = PlacementChoice.UseDefault; } }
    }

    public bool IsAutomatic
    {
        get => Choice == PlacementChoice.Automatic;
        set { if (value) { Choice = PlacementChoice.Automatic; } }
    }

    public bool IsCustom
    {
        get => Choice == PlacementChoice.Custom;
        set { if (value) { Choice = PlacementChoice.Custom; } }
    }

    public bool IsGameSize
    {
        get => Choice == PlacementChoice.GameSize;
        set { if (value) { Choice = PlacementChoice.GameSize; } }
    }

    public IReadOnlyList<AspectRatioOption> AspectRatios { get; } =
    [
        new(AspectRatio.Widescreen16x9, Strings.Placement_AspectRatio_16x9, "16:9"),
        new(AspectRatio.Widescreen16x10, "16:10", "16:10"),
        new(AspectRatio.Ultrawide21x9, Strings.Placement_AspectRatio_21x9, "21:9"),
        new(AspectRatio.SuperUltrawide32x9, Strings.Placement_AspectRatio_32x9, "32:9"),
        new(AspectRatio.Standard3x2, "3:2", "3:2"),
        new(AspectRatio.Standard4x3, "4:3", "4:3"),
        new(AspectRatio.Standard5x4, "5:4", "5:4"),
        new(AspectRatio.Portrait9x16, Strings.Placement_AspectRatio_9x16, "9:16"),
        new(AspectRatio.FillDisplay, Strings.Placement_AspectRatio_Fill, Strings.Placement_AspectRatio_FillShort),
    ];

    /// <summary>Shape of the window for "Automatic".</summary>
    [ObservableProperty]
    public partial AspectRatioOption SelectedAspectRatio { get; set; }

    /// <summary>See <see cref="PlacementSettings.KeepAspectRatio"/>: the shape also on narrower displays.</summary>
    [ObservableProperty]
    public partial bool KeepAspectRatio { get; set; }

    partial void OnKeepAspectRatioChanged(bool value)
    {
        UpdateMonitor();
        OnSummaryChanged();
    }

    // Same monitor, new shape: recalculate the automatic size. The summary names the ratio, so it changes
    // even where the size doesn't (a monitor narrower than both ratios gets the full monitor either way).
    partial void OnSelectedAspectRatioChanged(AspectRatioOption value)
    {
        UpdateMonitor();
        OnSummaryChanged();
    }

    /// <summary>
    /// Where the window sits horizontally, as chosen. <see cref="HorizontalAnchor.Offset"/> stays chosen while another
    /// mode is selected (so going back to Custom keeps it), but only Custom has an offset: see <see cref="EffectiveHorizontal"/>.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveHorizontal), nameof(IsAnchorLeft), nameof(IsAnchorCenterX), nameof(IsAnchorRight),
        nameof(IsAnchorOffset), nameof(ShowOffsetX))]
    public partial HorizontalAnchor Horizontal { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnchorTop), nameof(IsAnchorCenterY), nameof(IsAnchorBottom), nameof(IsAnchorOffsetY),
        nameof(ShowOffsetY), nameof(EffectiveVertical))]
    public partial VerticalAnchor Vertical { get; set; }

    /// <summary>The vertical position that applies to the selected mode: an exact offset only exists for Custom.</summary>
    public VerticalAnchor EffectiveVertical => Vertical == VerticalAnchor.Offset && Choice != PlacementChoice.Custom ? VerticalAnchor.Center : Vertical;

    public bool IsAnchorOffsetY
    {
        get => EffectiveVertical == VerticalAnchor.Offset;
        set { if (value) { Vertical = VerticalAnchor.Offset; } }
    }

    /// <summary>The Offset Y field: only for Custom with an exact vertical offset.</summary>
    public bool ShowOffsetY => IsAnchorOffsetY;

    /// <summary>Place the window in the work area (without the taskbar) instead of on the whole display.</summary>
    [ObservableProperty]
    public partial bool UseWorkArea { get; set; }

    partial void OnUseWorkAreaChanged(bool value)
    {
        UpdateMonitor();
        OnSummaryChanged();
    }

    /// <summary>The horizontal position that applies to the selected mode (and gets saved).</summary>
    public HorizontalAnchor EffectiveHorizontal =>
        Horizontal == HorizontalAnchor.Offset && Choice != PlacementChoice.Custom ? HorizontalAnchor.Center : Horizontal;

    // One bool per RadioButton, like the modes above
    public bool IsAnchorLeft
    {
        get => EffectiveHorizontal == HorizontalAnchor.Left;
        set { if (value) { Horizontal = HorizontalAnchor.Left; } }
    }

    public bool IsAnchorCenterX
    {
        get => EffectiveHorizontal == HorizontalAnchor.Center;
        set { if (value) { Horizontal = HorizontalAnchor.Center; } }
    }

    public bool IsAnchorRight
    {
        get => EffectiveHorizontal == HorizontalAnchor.Right;
        set { if (value) { Horizontal = HorizontalAnchor.Right; } }
    }

    public bool IsAnchorOffset
    {
        get => EffectiveHorizontal == HorizontalAnchor.Offset;
        set { if (value) { Horizontal = HorizontalAnchor.Offset; } }
    }

    public bool IsAnchorTop
    {
        get => EffectiveVertical == VerticalAnchor.Top;
        set { if (value) { Vertical = VerticalAnchor.Top; } }
    }

    public bool IsAnchorCenterY
    {
        get => EffectiveVertical == VerticalAnchor.Center;
        set { if (value) { Vertical = VerticalAnchor.Center; } }
    }

    public bool IsAnchorBottom
    {
        get => EffectiveVertical == VerticalAnchor.Bottom;
        set { if (value) { Vertical = VerticalAnchor.Bottom; } }
    }

    /// <summary>The Offset X field: only for Custom with an exact offset; the anchors need no number.</summary>
    public bool ShowOffsetX => IsAnchorOffset;

    partial void OnHorizontalChanged(HorizontalAnchor value)
    {
        OnValidationChanged();   // the offset only counts for the exact offset
        OnSummaryChanged();
    }

    partial void OnVerticalChanged(VerticalAnchor value)
    {
        OnValidationChanged();   // the offset only counts for the exact offset
        OnSummaryChanged();
    }

    public IReadOnlyList<PresetOption> Presets { get; } =
    [
        new(PlacementPreset.FillDisplay, Strings.Placement_Preset_FillDisplay),
        new(PlacementPreset.Centered16x9, Strings.Placement_Preset_Centered16x9),
        new(PlacementPreset.Left16x9, Strings.Placement_Preset_Left16x9),
        new(PlacementPreset.Right16x9, Strings.Placement_Preset_Right16x9),
        new(PlacementPreset.LeftHalf, Strings.Placement_Preset_LeftHalf),
        new(PlacementPreset.RightHalf, Strings.Placement_Preset_RightHalf),
    ];

    /// <summary>
    /// Fills in a common placement, once: afterwards the mode, size and position are ordinary choices that can be
    /// changed. Sizes in pixels (the halves, the whole display) come from the previewed display.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyPreset))]
    private void ApplyPreset(PlacementPreset preset)
    {
        if (_monitor is not { } monitor)
        {
            return;
        }

        switch (preset)
        {
            case PlacementPreset.FillDisplay:
                // Not the pixels of the previewed display: the ratio "fill the display" follows whatever display the game
                // ends up on, also after a resolution or monitor change
                Choice = PlacementChoice.Automatic;
                SelectedAspectRatio = AspectRatios.First(r => r.Ratio == AspectRatio.FillDisplay);
                KeepAspectRatio = false;
                Horizontal = HorizontalAnchor.Center;
                break;
            case PlacementPreset.LeftHalf or PlacementPreset.RightHalf:
                FillCustom(monitor.Width / 2, monitor.Height,
                    preset == PlacementPreset.LeftHalf ? HorizontalAnchor.Left : HorizontalAnchor.Right);
                break;
            default:
                Choice = PlacementChoice.Automatic;
                SelectedAspectRatio = AspectRatios.First(r => r.Ratio == AspectRatio.Widescreen16x9);
                KeepAspectRatio = false;
                Horizontal = preset switch
                {
                    PlacementPreset.Left16x9 => HorizontalAnchor.Left,
                    PlacementPreset.Right16x9 => HorizontalAnchor.Right,
                    _ => HorizontalAnchor.Center,
                };
                break;
        }

        Vertical = VerticalAnchor.Center;
    }

    private bool CanApplyPreset() => _monitor is not null;

    private void FillCustom(int width, int height, HorizontalAnchor horizontal)
    {
        SetSize(width, height);
        Choice = PlacementChoice.Custom;
        Horizontal = horizontal;
    }

    /// <summary>Where a window of this size goes on <paramref name="monitor"/> with this editor's position choice.</summary>
    private WindowRect Place(WindowPlacement size, MonitorBounds monitor) =>
        PlacementCalculator.Position(size, EffectiveHorizontal, EffectiveVertical, monitor);

    /// <summary>"Use default" takes the display from the default too, so the selection is only shown otherwise.</summary>
    public bool ShowDisplaySelection => Choice != PlacementChoice.UseDefault;

    /// <summary>
    /// In place of the selection while "Use default" is chosen: which display that is. Takes the selection's room,
    /// so the options below don't move when switching between "Use default" and the others.
    /// </summary>
    public string DefaultDisplayText =>
        _defaultEditor?.SelectedDisplay is { } display
            ? string.Format(CultureInfo.CurrentCulture, Formats.Placement_DisplayFromDefault, display.Label)
            : "";

    /// <summary>Primary, "the game's display", every connected display, plus the saved one if it's not connected.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DisplayOption> DisplayOptions { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(Preview))]
    public partial DisplayOption? SelectedDisplay { get; set; }

    // The numbers are the last valid input: preview, summary and what gets saved. The fields bind to the
    // *Text properties instead, so text that isn't a valid number shows up here as an error, instead of
    // silently leaving the old number in place (which Save would then have stored).

    // Validation (errors, IsValid, preview outline) is raised by OnValidationChanged, see the partial methods below

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial int Width { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial int Height { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial int OffsetX { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial int OffsetY { get; set; }

    [ObservableProperty]
    public partial string OffsetYText { get; set; } = "";

    [ObservableProperty]
    private partial string? OffsetYInputError { get; set; }

    /// <summary>Only while the field is shown (see <see cref="UsesOffsetY"/>): a hidden error would block saving.</summary>
    public string? OffsetYError => UsesOffsetY ? OffsetYInputError ?? FitErrors.OffsetY : null;

    private bool UsesOffsetY => Choice == PlacementChoice.Custom && Vertical == VerticalAnchor.Offset;

    /// <summary>What the width field shows, exactly as typed.</summary>
    [ObservableProperty]
    public partial string WidthText { get; set; } = "";

    [ObservableProperty]
    public partial string HeightText { get; set; } = "";

    [ObservableProperty]
    public partial string OffsetXText { get; set; } = "";

    /// <summary>The width text isn't a usable number; null = it is (the number is then in <see cref="Width"/>).</summary>
    [ObservableProperty]
    private partial string? WidthInputError { get; set; }

    [ObservableProperty]
    private partial string? HeightInputError { get; set; }

    [ObservableProperty]
    private partial string? OffsetXInputError { get; set; }

    /// <summary>What's wrong with the width field, shown right below it; null = fine.</summary>
    public string? WidthError => WidthInputError ?? FitErrors.Width;

    public string? HeightError => HeightInputError ?? FitErrors.Height;

    /// <summary>Only while the field is shown (see <see cref="UsesOffset"/>): a hidden error would block saving.</summary>
    public string? OffsetXError => UsesOffset ? OffsetXInputError ?? FitErrors.OffsetX : null;

    /// <summary>
    /// The monitor custom values must fit on, or null if there is nothing reliable to check against:
    /// the displays aren't known yet, or the selected specific display is unplugged (it falls back to the
    /// primary display, whose size says nothing about the unplugged one; the watcher shrinks the window then).
    /// For "the display the game is on": the largest connected display (see UpdateMonitor).
    /// </summary>
    private MonitorBounds? _fitMonitor;

    /// <summary>
    /// Custom values that don't fit on the display: errors like an invalid number, so they can't be saved.
    /// Each field is checked as soon as its own number is valid; the offset only once the width fits,
    /// otherwise no offset would help.
    /// </summary>
    private (string? Width, string? Height, string? OffsetX, string? OffsetY) FitErrors
    {
        get
        {
            // Saved values that don't fit this display (anymore): a warning, not an error. The watcher shrinks the
            // window to fit anyway, and an error would block saving anything else (and count as an unsaved change
            // as soon as the window opens, e.g. after lowering the resolution).
            if (Choice != PlacementChoice.Custom || _fitMonitor is not { } monitor || IsSavedCustomUnchanged)
            {
                return default;
            }

            return PlacementFit.Errors(Width, Height, OffsetX, UsesOffset,
                widthIsNumber: WidthInputError is null, heightIsNumber: HeightInputError is null,
                offsetIsNumber: OffsetXInputError is null, monitor,
                OffsetY, UsesOffsetY, offsetYIsNumber: OffsetYInputError is null);
        }
    }

    /// <summary>
    /// Custom with an exact offset: only then the Offset X field is shown and counts (its errors, the fit check). With
    /// an anchor the number is kept as it is, for switching back.
    /// </summary>
    private bool UsesOffset => Choice == PlacementChoice.Custom && EffectiveHorizontal == HorizontalAnchor.Offset;

    /// <summary>The custom numbers are exactly the saved ones (and the fields in use hold valid numbers).</summary>
    private bool IsSavedCustomUnchanged =>
        _savedCustom is { } saved
        && WidthInputError is null && HeightInputError is null
        && (Width, Height) == (saved.Width, saved.Height)
        && (!UsesOffset || (OffsetXInputError is null && OffsetX == saved.OffsetX))
        && (!UsesOffsetY || (OffsetYInputError is null && OffsetY == saved.OffsetY));

    /// <summary>Too large for <paramref name="monitor"/>: wider, taller, or (with an exact offset) too far right.</summary>
    private bool DoesNotFit(MonitorBounds monitor) =>
        PlacementFit.DoesNotFit(Width, Height, OffsetX, UsesOffset, monitor, OffsetY, UsesOffsetY);

    /// <summary>
    /// Saved custom values that don't fit the display: the game window is shrunk to fit. Shown below the fields;
    /// doesn't block saving. Editing them turns it into the usual field errors.
    /// </summary>
    public string? FitWarning =>
        Choice == PlacementChoice.Custom && IsSavedCustomUnchanged && _fitMonitor is { } monitor && DoesNotFit(monitor)
            ? string.Format(CultureInfo.CurrentCulture, Formats.Placement_Warning_DoesNotFit, monitor.Width, monitor.Height)
            : null;

    /// <summary>What "Automatic" results in on the selected display (preview only).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(Preview))]
    public partial WindowPlacement? AutomaticPlacement { get; private set; }

    public bool IsValid => FirstInvalidField is null;

    /// <summary>The first field (in reading order) whose input can't be saved; null if all are fine or not used.</summary>
    public SettingsField? FirstInvalidField =>
        Choice != PlacementChoice.Custom ? null
        : WidthError is not null ? SettingsField.Width
        : HeightError is not null ? SettingsField.Height
        : OffsetXError is not null ? SettingsField.OffsetX
        : OffsetYError is not null ? SettingsField.OffsetY
        // Not filled in yet (the display isn't known yet): the numbers are still 0
        : !WindowPlacement.IsValidSize(Width, Height, UsesOffset ? OffsetX : 0, UsesOffsetY ? OffsetY : 0) ? SettingsField.Width
        : null;

    /// <summary>
    /// Outline color of the preview: the custom window doesn't fit on the monitor drawn. Unlike the fit errors
    /// also for an unplugged display, where the preview shows the primary display instead.
    /// </summary>
    private bool ExceedsMonitor(MonitorBounds monitor) =>
        Choice == PlacementChoice.Custom
        && WidthInputError is null && HeightInputError is null && (!UsesOffset || OffsetXInputError is null)
        && (!UsesOffsetY || OffsetYInputError is null)
        && DoesNotFit(monitor);

    /// <summary>
    /// What the preview drawing shows: the effective placement on its monitor. For "Use default" that is
    /// the default's. null until the displays are known.
    /// </summary>
    public PlacementPreviewData? Preview
    {
        get
        {
            if (Choice == PlacementChoice.UseDefault)
            {
                return DefaultOnGameMonitor is { } gameMonitor
                    ? _defaultEditor!.BuildPreview(gameMonitor)
                    : _defaultEditor?.Preview;
            }

            return _monitor is { } monitor ? BuildPreview(monitor) : null;
        }
    }

    /// <summary>
    /// The default's "display the game is on" is this game's monitor while it runs (the default has no game):
    /// that monitor then, so preview and summary of "Use default" describe the same window. null = the default's own.
    /// </summary>
    private MonitorBounds? DefaultOnGameMonitor =>
        _defaultEditor is { SelectedDisplay.Target: DisplayTarget.Current } defaults && GameMonitor is { } gameMonitor
            ? PlacementCalculator.AreaOf(new PlacementSettings { UseWorkArea = defaults.UseWorkArea }, gameMonitor, defaults._displays)   // the work area, if asked for
            : null;

    /// <summary>This editor's placement drawn on the given monitor.</summary>
    private PlacementPreviewData BuildPreview(MonitorBounds monitor)
    {
        // The game decides the size: an example window at three quarters of the monitor, labeled as such
        if (Choice == PlacementChoice.GameSize)
        {
            var example = Place(PlacementCalculator.CenterOnMonitor((monitor.Width * 3 / 4, monitor.Height * 3 / 4), monitor), monitor);
            return new PlacementPreviewData(monitor.Width, monitor.Height, example.OffsetX, example.OffsetY, example.Width,
                example.Height, Exceeds: false, Strings.Placement_GameSize_PreviewLabel);
        }

        // Custom as typed, not shrunk to fit: the drawing shows the overflow in the caution color
        var window = Place(Choice == PlacementChoice.Custom ? new WindowPlacement(Width, Height, OffsetX, OffsetY) : AutomaticOn(monitor), monitor);
        return new PlacementPreviewData(monitor.Width, monitor.Height, window.OffsetX, window.OffsetY, window.Width, window.Height,
            ExceedsMonitor(monitor));
    }

    /// <summary>The automatic size on <paramref name="monitor"/>: <see cref="AutomaticPlacement"/> for the previewed one.</summary>
    private WindowPlacement AutomaticOn(MonitorBounds monitor) =>
        monitor == _monitor && AutomaticPlacement is { } own
            ? own
            : PlacementCalculator.CalculateAutomatic(monitor, SelectedAspectRatio.Ratio, KeepAspectRatio);

    /// <summary>Short description of the effective placement, e.g. "Automatic 16:9 – 2560 × 1440, left, primary display".</summary>
    public string Summary => SummaryOn(null);

    /// <summary>The summary, with the automatic size calculated for <paramref name="monitor"/> instead of the previewed one.</summary>
    /// <param name="monitor">null = the previewed monitor (<see cref="AutomaticPlacement"/>).</param>
    private string SummaryOn(MonitorBounds? monitor)
    {
        var automatic = monitor is { } other && other != _monitor
            ? PlacementCalculator.CalculateAutomatic(other, SelectedAspectRatio.Ratio, KeepAspectRatio)
            : AutomaticPlacement;

        var placement = PlacementSummary.Describe(
            Choice, SelectedAspectRatio, automatic, Width, Height, OffsetX, EffectiveHorizontal, EffectiveVertical, OffsetY);

        return placement is null
            ? DefaultEffectiveSummary   // already includes the default's display
            : PlacementSummary.WithDisplay(placement, SelectedDisplay);
    }

    /// <summary>The default's summary as it applies to this game: on the same monitor as the preview.</summary>
    private string DefaultEffectiveSummary => _defaultEditor?.SummaryOn(DefaultOnGameMonitor) ?? "";

    /// <summary>Shown under "Use default", e.g. "Currently: Automatic – 2560 × 1440 at X 1280, primary display".</summary>
    public string DefaultSummary =>
        _defaultEditor is null ? "" : string.Format(CultureInfo.CurrentCulture, Formats.Placement_CurrentDefault, DefaultEffectiveSummary);

    /// <summary>
    /// Called when the settings window opens, moves to another monitor, or the displays change.
    /// <paramref name="windowMonitor"/> is the settings window's monitor: the best guess for
    /// "the display the game is on", since the editor doesn't know where the game will be.
    /// </summary>
    public void SetDisplays(IReadOnlyList<DisplayInfo> displays, MonitorBounds windowMonitor)
    {
        _displays = displays;
        _windowMonitor = windowMonitor;

        // Keep the current choice (or the saved one on the first call) across rebuilds of the list
        var keep = SelectedDisplay is { } selected ? (selected.Target, selected.Id, selected.Name) : _savedDisplay;
        var options = PlacementDisplayOptions.Build(displays, keep);

        // Replacing the list makes the ComboBox clear its selection, then we select the matching new entry.
        // Neither is a choice by the user, so it must not reset the custom values (see OnSelectedDisplayChanged).
        _rebuildingOptions = true;
        try
        {
            DisplayOptions = options;
            SelectedDisplay = options.FirstOrDefault(o => o.Matches(keep.Target, keep.Id)) ?? options[0];
        }
        finally
        {
            _rebuildingOptions = false;
        }

        UpdateMonitor();
        OnPropertyChanged(nameof(CanIdentify));
        IdentifyDisplaysCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// A click on the drawing of the display: the nearest side or the center, by thirds. Not for "Use default" (that
    /// shows the default's placement, which is not edited here).
    /// </summary>
    public void SetAnchorFromPreview(double x, double y)
    {
        if (Choice == PlacementChoice.UseDefault)
        {
            return;
        }

        Horizontal = x < 1.0 / 3 ? HorizontalAnchor.Left : x > 2.0 / 3 ? HorizontalAnchor.Right : HorizontalAnchor.Center;
        Vertical = y < 1.0 / 3 ? VerticalAnchor.Top : y > 2.0 / 3 ? VerticalAnchor.Bottom : VerticalAnchor.Center;
    }

    /// <summary>
    /// Whether a change of this property is an edit of what gets saved (see <see cref="ToSettings"/>). Everything else
    /// (preview, summary, errors, the display list) also changes by itself: the settings window moved to another
    /// monitor, a display was plugged in, the default changed. A display picked in the list counts, the list being
    /// rebuilt doesn't.
    /// </summary>
    public bool IsEdit(string? propertyName) => propertyName switch
    {
        nameof(Choice) or nameof(SelectedAspectRatio) or nameof(KeepAspectRatio) or nameof(WidthText) or nameof(HeightText)
            or nameof(OffsetXText) or nameof(OffsetYText) or nameof(Horizontal) or nameof(Vertical) or nameof(UseWorkArea) => true,
        nameof(SelectedDisplay) => !_rebuildingOptions,
        _ => false,
    };

    /// <summary>
    /// What is shown now has been saved (the window stays open after Save): it is the new "as saved". Otherwise the
    /// old custom values would still pass as "unchanged" (a warning instead of an error) and the display's old name
    /// would be kept.
    /// </summary>
    public void MarkSaved()
    {
        var saved = ToSettings();
        _savedCustom = saved is { Mode: PlacementMode.Custom } ? saved.Custom : null;
        _savedDisplay = saved is null
            ? (DisplayTarget.Primary, null, null)
            : (saved.Display, saved.DisplayId, saved.DisplayName);
        OnPropertyChanged(nameof(FitWarning));
    }

    public PlacementSettings? ToSettings()
    {
        if (Choice == PlacementChoice.UseDefault)
        {
            return null;
        }

        var (target, id, name) = SelectedDisplay is { } display ? (display.Target, display.Id, display.Name) : _savedDisplay;
        var isSpecific = target == DisplayTarget.Specific;

        // The name is only a label for when the display is unplugged. For the saved display it stays as saved: names
        // change by themselves (language, driver, "Display 2" after re-plugging), and that alone isn't an edit
        if (isSpecific && _savedDisplay.Target == DisplayTarget.Specific && _savedDisplay.Name is not null
            && string.Equals(id, _savedDisplay.Id, StringComparison.OrdinalIgnoreCase))
        {
            name = _savedDisplay.Name;
        }

        return new PlacementSettings
        {
            Mode = Choice switch
            {
                PlacementChoice.Custom => PlacementMode.Custom,
                PlacementChoice.GameSize => PlacementMode.GameSize,
                _ => PlacementMode.Automatic,
            },
            AspectRatio = SelectedAspectRatio.Ratio,
            KeepAspectRatio = KeepAspectRatio,
            Custom = Choice == PlacementChoice.Custom ? new WindowPlacement(Width, Height, OffsetX, OffsetY) : null,
            Horizontal = EffectiveHorizontal,
            Vertical = EffectiveVertical,
            UseWorkArea = UseWorkArea,
            Display = target,
            DisplayId = isSpecific ? id : null,
            DisplayName = isSpecific ? name : null,
        };
    }

    partial void OnChoiceChanged(PlacementChoice value)
    {
        OnSummaryChanged();
        OnValidationChanged();
        OnShowOnDisplayChanged();
    }

    // Typed text → the number (only if valid) and the field's error
    partial void OnWidthTextChanged(string value) => WidthInputError = PlacementInput.Parse(value, minimum: 1, v => Width = v);

    partial void OnHeightTextChanged(string value) => HeightInputError = PlacementInput.Parse(value, minimum: 1, v => Height = v);

    partial void OnOffsetXTextChanged(string value) => OffsetXInputError = PlacementInput.Parse(value, minimum: 0, v => OffsetX = v);

    partial void OnWidthInputErrorChanged(string? value) => OnValidationChanged();

    partial void OnHeightInputErrorChanged(string? value) => OnValidationChanged();

    partial void OnOffsetXInputErrorChanged(string? value) => OnValidationChanged();

    partial void OnOffsetYTextChanged(string value) => OffsetYInputError = PlacementInput.Parse(value, minimum: 0, v => OffsetY = v);

    partial void OnOffsetYInputErrorChanged(string? value) => OnValidationChanged();

    partial void OnOffsetYChanged(int value)
    {
        OffsetYText = PlacementInput.Sync(OffsetYText, value);
        OnValidationChanged();
    }

    // Number set in code (loaded, or filled with the automatic values) → the field shows it
    partial void OnWidthChanged(int value)
    {
        FollowRatio(widthChanged: true, value);
        WidthText = PlacementInput.Sync(WidthText, value);
        OnValidationChanged();
    }

    partial void OnHeightChanged(int value)
    {
        FollowRatio(widthChanged: false, value);
        HeightText = PlacementInput.Sync(HeightText, value);
        OnValidationChanged();
    }

    partial void OnOffsetXChanged(int value)
    {
        OffsetXText = PlacementInput.Sync(OffsetXText, value);
        OnValidationChanged();
    }

    /// <summary>
    /// Everything that depends on the numbers, their input errors, the choice and the monitor. One place,
    /// because the fit check ties the fields together: a new width can move the error to the offset field.
    /// </summary>
    private void OnValidationChanged()
    {
        ShowOnDisplayCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(WidthError));
        OnPropertyChanged(nameof(HeightError));
        OnPropertyChanged(nameof(OffsetXError));
        OnPropertyChanged(nameof(OffsetYError));
        OnPropertyChanged(nameof(FitWarning));
        OnPropertyChanged(nameof(IsValid));
        OnPropertyChanged(nameof(FirstInvalidField));
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(CanFitToDisplay));
        FitToDisplayCommand.NotifyCanExecuteChanged();
        ApplyPresetCommand.NotifyCanExecuteChanged();   // needs the monitor, which is set right before this
    }

    /// <summary>Summary and preview describe the same thing, so they always change together.</summary>
    private void OnSummaryChanged()
    {
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(Preview));
    }

    partial void OnSelectedDisplayChanged(DisplayOption? oldValue, DisplayOption? newValue)
    {
        // The user picked another display. Custom values the user has seen stay as they are: the fit warning or the
        // field errors say if they don't fit, and "Fit to display" shrinks them. Only the untouched pre-fill of
        // hidden custom fields follows the display, so choosing Custom afterwards starts from this display's values.
        var chosenByUser = !_rebuildingOptions && oldValue is not null && newValue is not null;
        var refillPrefill = chosenByUser && Choice != PlacementChoice.Custom && IsUntouchedPrefill;
        UpdateMonitor();
        if (refillPrefill && AutomaticPlacement is { } automatic)
        {
            Prefill(automatic);
        }
    }

    /// <summary>The custom values pre-filled from the automatic result, or null once there are saved or typed ones.</summary>
    private WindowPlacement? _prefill;

    private bool IsUntouchedPrefill =>
        _prefill is { } prefill
        && WidthInputError is null && HeightInputError is null && OffsetXInputError is null && OffsetYInputError is null
        && (Width, Height, OffsetX, OffsetY) == (prefill.Width, prefill.Height, prefill.OffsetX, prefill.OffsetY);

    /// <summary>
    /// Fills the custom fields with a starting point. Through the texts, not the numbers: that also clears the fields'
    /// errors. Setting only the numbers would leave an error (and its invalid text) in place wherever the number
    /// didn't change, e.g. a mistyped offset next to an automatic offset of 0.
    /// </summary>
    private void Prefill(WindowPlacement values)
    {
        SetSize(values.Width, values.Height);
        OffsetXText = values.OffsetX.ToString(CultureInfo.CurrentCulture);
        OffsetYText = values.OffsetY.ToString(CultureInfo.CurrentCulture);
        _prefill = values;
    }

    /// <summary>
    /// Custom values that are too large for the display they're checked against (the fit warning for saved ones, the
    /// field errors for edited ones): "Fit to display" shrinks them, see <see cref="FitToDisplay"/>.
    /// </summary>
    public bool CanFitToDisplay => Choice == PlacementChoice.Custom && _fitMonitor is { } monitor && ExceedsMonitor(monitor);

    /// <summary>Shrinks the custom values to fit the display, as the watcher would: only what's too large changes.</summary>
    [RelayCommand(CanExecute = nameof(CanFitToDisplay))]
    private void FitToDisplay()
    {
        if (_fitMonitor is { } monitor)
        {
            var fitted = PlacementCalculator.FitToMonitor(new WindowPlacement(Width, Height, OffsetX, OffsetY), monitor);
            SetSize(fitted.Width, fitted.Height);
            OffsetXText = fitted.OffsetX.ToString(CultureInfo.CurrentCulture);
            OffsetYText = fitted.OffsetY.ToString(CultureInfo.CurrentCulture);
        }
    }

    /// <summary>Recalculates preview and warning for the selected display. Never changes custom values the user has seen.</summary>
    private void UpdateMonitor()
    {
        if (_windowMonitor is not { } windowMonitor || SelectedDisplay is not { } display)
        {
            return;
        }

        var selection = new PlacementSettings { Display = display.Target, DisplayId = display.Id };
        var (displayBounds, found) = PlacementCalculator.ResolveDisplay(selection, _displays, GameMonitor ?? windowMonitor);
        var monitor = PlacementCalculator.AreaOf(new PlacementSettings { UseWorkArea = UseWorkArea }, displayBounds, _displays);
        _monitor = monitor;

        // "The display the game is on": the settings window's monitor is only a guess, good for the preview but
        // not as a limit (moving this window to a smaller monitor would make saved values invalid). Values that
        // fit no connected display at all are still wrong; anything else the watcher fits to the game's monitor.
        _fitMonitor = display.Target == DisplayTarget.Current ? PlacementDisplayOptions.Largest(_displays, windowMonitor)
            : found ? monitor
            : null;

        var automatic = PlacementCalculator.CalculateAutomatic(monitor, SelectedAspectRatio.Ratio, KeepAspectRatio);
        AutomaticPlacement = automatic;
        OnValidationChanged();   // the monitor size may have changed without anything else changing

        // Without saved custom values, pre-fill the custom fields with the automatic result as a starting point.
        // Never just because the settings window moved to another monitor: that would silently change values.
        if (!_customValuesInitialized)
        {
            Prefill(automatic);
            _customValuesInitialized = true;
        }
    }

    /// <summary>
    /// The game was removed from the list: stop following the default editor, which lives as long as the
    /// settings window and would otherwise keep this editor alive and updating.
    /// </summary>
    public void Detach()
    {
        if (_defaultEditor is not null)
        {
            _defaultEditor.PropertyChanged -= OnDefaultEditorChanged;
        }
    }

    private void OnDefaultEditorChanged(object? sender, PropertyChangedEventArgs e)
    {
        // "Use default" follows the default's choice, also for "Show on display"
        if (e.PropertyName is nameof(Choice) or nameof(IsValid) && Choice == PlacementChoice.UseDefault)
        {
            OnShowOnDisplayChanged();
        }

        if (e.PropertyName is nameof(Summary) or nameof(Preview))
        {
            OnPropertyChanged(nameof(DefaultSummary));
            OnPropertyChanged(nameof(DefaultDisplayText));
            if (Choice == PlacementChoice.UseDefault)
            {
                OnSummaryChanged();
            }
        }
    }
}

/// <summary>A running game's window for "Show on display": the monitor it is on, and its inner size (null if unknown).</summary>
public sealed record RunningGameWindow(MonitorBounds Monitor, (int Width, int Height)? ClientSize);
