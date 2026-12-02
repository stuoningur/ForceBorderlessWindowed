using System.Globalization;
using System.Windows.Input;
using System.Windows.Media;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>The small badge on a game's icon in the tray menu. Only for running games.</summary>
public enum TrayBadge
{
    /// <summary>Not running.</summary>
    None,

    /// <summary>Running, nothing to report: waiting, no frame of its own, turned off.</summary>
    Neutral,

    /// <summary>Running while detection is paused.</summary>
    Paused,

    Success,
    Warning,
    Error,
}

/// <summary>
/// One game in the tray's "Games" submenu: icon with a status badge, name, a short status at the right, and a
/// checkmark that turns it on or off right away (saved like the Pause item). A placeholder says there are no games.
/// </summary>
public sealed class TrayGameItem : ObservableObject
{
    private readonly Action<TrayGameItem, bool>? _toggle;

    internal TrayGameItem(
        Guid id, string title, string? titleFilter, string? windowClass, ImageSource? icon, string? statusText, TrayBadge badge, bool enabled,
        Action<TrayGameItem, bool> toggle, Action<Guid>? openSettings = null)
    {
        OpenSettingsCommand = new RelayCommand(() => openSettings?.Invoke(id));
        Id = id;
        Title = title;
        TitleFilter = titleFilter;
        WindowClass = windowClass;
        _icon = icon;
        _statusText = statusText;
        _badge = badge;
        _enabled = enabled;
        _isOn = enabled;
        _toggle = toggle;
    }

    private TrayGameItem(string title)
    {
        Title = title;
        IsPlaceholder = true;
    }

    /// <summary>"No games yet": disabled, no checkmark.</summary>
    internal static TrayGameItem Placeholder(string title) => new(title);

    public Guid Id { get; }

    /// <summary>Opens the settings window on this game (the "Game settings" submenu).</summary>
    public ICommand OpenSettingsCommand { get; } = new RelayCommand(() => { });

    public string Title { get; }

    /// <summary>
    /// The game's "window title contains", null = none. Shown after the name: two games with the same exe and name
    /// would otherwise look the same in the menu.
    /// </summary>
    public string? TitleFilter { get; }

    /// <summary>The game's "window class", null = any. Like the title filter, it tells games with the same exe apart.</summary>
    public string? WindowClass { get; }

    /// <summary>The class and the title filter as in the Games list's second line; null = neither.</summary>
    public string? FilterText
    {
        get
        {
            var parts = new[]
            {
                WindowClass is null ? null : string.Format(CultureInfo.CurrentCulture, Formats.Games_ListClassFilter, WindowClass),
                TitleFilter is null ? null : string.Format(CultureInfo.CurrentCulture, Formats.Games_ListTitleFilter, TitleFilter),
            }.Where(part => part is not null);
            return parts.Any() ? string.Join(" · ", parts) : null;
        }
    }

    /// <summary>
    /// What a screen reader says for the item, e.g. "StarCraft II, No frame". Without it, it read the class name.
    /// The checkmark is announced by the menu item itself.
    /// </summary>
    public string AccessibleName => string.Join(", ", new[]
    {
        Title,
        WindowClass is null ? null : string.Format(CultureInfo.CurrentCulture, Formats.Games_Accessible_ClassFilter, WindowClass),
        TitleFilter is null ? null : string.Format(CultureInfo.CurrentCulture, Formats.Games_Accessible_TitleFilter, TitleFilter),
        StatusText,
    }.Where(part => !string.IsNullOrEmpty(part)));

    private ImageSource? _icon;
    private string? _statusText;
    private TrayBadge _badge;
    private bool _isOn;

    /// <summary>The program's icon; null = the generic game glyph (not seen this session).</summary>
    public ImageSource? Icon => _icon;

    /// <summary>Shown at the right of the item, like a shortcut, e.g. "Borderless", "Off"; null = nothing to say.</summary>
    public string? StatusText => _statusText;

    public TrayBadge Badge => _badge;

    public bool IsPlaceholder { get; }

    /// <summary>As saved: the icon of a game that is off is faded.</summary>
    public bool IsOn => _isOn;

    /// <summary>
    /// The same game with new state. The menu keeps its items while it is open (replacing them would pull the item
    /// under the mouse away), so a status that changed is told to the item instead. Not a toggle: nothing is saved.
    /// </summary>
    internal void Update(ImageSource? icon, string? statusText, TrayBadge badge, bool enabled)
    {
        SetProperty(ref _icon, icon, nameof(Icon));
        if (SetProperty(ref _statusText, statusText, nameof(StatusText)))
        {
            OnPropertyChanged(nameof(AccessibleName));
        }

        SetProperty(ref _badge, badge, nameof(Badge));
        SetProperty(ref _isOn, enabled, nameof(IsOn));
        if (_enabled != enabled)
        {
            _enabled = enabled;
            OnPropertyChanged(nameof(Enabled));
        }
    }

    private bool _enabled;

    /// <summary>The checkmark. Set by the menu: saves right away (see TrayIconViewModel).</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled != value)
            {
                _enabled = value;
                _toggle?.Invoke(this, value);
            }
        }
    }
}
