using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ForceBorderlessWindowed.Views;

/// <summary>Reusable editor for a placement. DataContext: a PlacementEditorViewModel.</summary>
public partial class PlacementEditor : UserControl
{
    public PlacementEditor()
    {
        InitializeComponent();
        Preview.DisplayClicked += (_, point) =>
        {
            if (DataContext is ViewModels.PlacementEditorViewModel editor)
            {
                editor.SetAnchorFromPreview(point.X, point.Y);
            }
        };
    }

    /// <summary>"Use default" shows the default placement: this goes to where it is edited (General tab).</summary>
    private void OnEditDefaultClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is SettingsWindow window)
        {
            window.ShowDefaultPlacement();
        }
    }

    /// <summary>The presets button opens its menu below itself on a click, like the Add button of the Games tab.</summary>
    private void OnPresetsClick(object sender, RoutedEventArgs e)
    {
        if (PresetsButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = PresetsButton;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
