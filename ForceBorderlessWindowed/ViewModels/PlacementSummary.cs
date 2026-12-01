using System.Globalization;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>
/// The short description of a placement, e.g. "Automatic 16:9 – 2560 × 1440, left, primary display". Pure functions of
/// the editor's choices, so the wording can be tested without an editor.
/// </summary>
internal static class PlacementSummary
{
    /// <summary>
    /// The placement without its display: null for "Use default" (the caller describes the default instead), "" for
    /// "Automatic" while the automatic size isn't known yet.
    /// </summary>
    /// <param name="automatic">What "Automatic" results in on the previewed display; null if not known yet.</param>
    public static string? Describe(
        PlacementChoice choice, AspectRatioOption aspectRatio, WindowPlacement? automatic,
        int width, int height, int offsetX, HorizontalAnchor horizontal, VerticalAnchor vertical, int offsetY = 0)
    {
        var position = PositionText(horizontal, vertical, offsetX, offsetY);
        return choice switch
        {
            PlacementChoice.UseDefault => null,
            PlacementChoice.Custom => string.Format(CultureInfo.CurrentCulture, Formats.Placement_Summary_Custom, width, height, position),
            PlacementChoice.GameSize => string.Format(CultureInfo.CurrentCulture, Formats.Placement_Summary_GameSize, position),
            _ when automatic is not null =>
                string.Format(CultureInfo.CurrentCulture, Formats.Placement_Summary_Automatic,
                    aspectRatio.ShortLabel, automatic.Width, automatic.Height, position),
            _ => "",
        };
    }

    /// <summary>The placement text with the display it goes to; without a selected display just the placement.</summary>
    public static string WithDisplay(string placement, DisplayOption? display) =>
        display is not null
            ? string.Format(CultureInfo.CurrentCulture, Formats.Placement_Summary_WithDisplay, placement, display.ShortLabel)
            : placement;

    /// <summary>The position part of the summary, e.g. "left", "X 100" or "centered, top".</summary>
    public static string PositionText(HorizontalAnchor horizontal, VerticalAnchor vertical, int offsetX, int offsetY = 0)
    {
        var horizontalText = horizontal switch
        {
            HorizontalAnchor.Left => Strings.Placement_Position_Left,
            HorizontalAnchor.Right => Strings.Placement_Position_Right,
            HorizontalAnchor.Offset => string.Format(CultureInfo.CurrentCulture, Formats.Placement_Position_Offset, offsetX),
            _ => Strings.Placement_Position_Centered,
        };
        var verticalText = vertical switch
        {
            VerticalAnchor.Top => Strings.Placement_Position_Top,
            VerticalAnchor.Bottom => Strings.Placement_Position_Bottom,
            VerticalAnchor.Offset => string.Format(CultureInfo.CurrentCulture, Formats.Placement_Position_OffsetY, offsetY),
            _ => null,
        };
        return verticalText is null ? horizontalText : $"{horizontalText}, {verticalText}";   // a list, like the rest of the summary
    }
}
