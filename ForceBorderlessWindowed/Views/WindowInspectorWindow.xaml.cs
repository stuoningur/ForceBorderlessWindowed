using System.Windows;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;
using ForceBorderlessWindowed.Services;
using ForceBorderlessWindowed.ViewModels;

namespace ForceBorderlessWindowed.Views;

/// <summary>
/// The windows that are open now, with what this app makes of each: whether it has a frame, its class and size, and which
/// game takes it or why none does. For finding out why a game isn't picked up.
/// </summary>
public partial class WindowInspectorWindow : Window
{
    private readonly Func<IReadOnlyList<GameProfile>> _games;
    private IReadOnlyList<InspectorRow> _rows = [];

    /// <param name="games">The games list as it is now: asked again at every refresh, so edits made meanwhile count.</param>
    public WindowInspectorWindow(Func<IReadOnlyList<GameProfile>> games, Window owner)
    {
        _games = games;
        Owner = owner;
        InitializeComponent();

        // Wide on purpose (many columns), but never wider than the monitor it opens on, whatever its scaling
        if (OwnerWorkArea.Of(owner) is { } room)
        {
            Width = OwnerWorkArea.Fit(Width, room.Width);
            Height = OwnerWorkArea.Fit(Height, room.Height);
        }

        AccessKeyCues.ShowOnlyWhileAltHeld(this);
        TitleBarIcon.Attach(this);
        Loaded += async (_, _) => await RefreshAsync();
    }

    /// <summary>Windows are asked on a background thread: a program that is busy must not freeze this window.</summary>
    private async Task RefreshAsync()
    {
        var games = _games();   // on this thread: the list belongs to the settings window
        _rows = await Task.Run(() => InspectorRow.Build(WindowInspector.Collect(), games));
        Rows.ItemsSource = _rows;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, _rows.Select(row => row.AsText())));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Another program holds the clipboard right now: nothing was copied
        }
    }
}
