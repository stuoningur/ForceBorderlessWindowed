using System.Globalization;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>Whether custom placement values fit on a display, and what the field errors say if they don't.</summary>
internal static class PlacementFit
{
    /// <summary>Too large for <paramref name="monitor"/>: wider, taller, or (with an exact offset) too far right.</summary>
    public static bool DoesNotFit(int width, int height, int offsetX, bool usesOffset, MonitorBounds monitor,
        int offsetY = 0, bool usesOffsetY = false) =>
        width > monitor.Width || height > monitor.Height || (usesOffset && offsetX + width > monitor.Width)
        || (usesOffsetY && offsetY + height > monitor.Height);

    /// <summary>
    /// The error of each field, null where it fits. Each field is checked as soon as its own number is valid; the
    /// offset only once the width fits, otherwise no offset would help.
    /// </summary>
    /// <param name="widthIsNumber">The width text is a usable number (the others likewise).</param>
    public static (string? Width, string? Height, string? OffsetX, string? OffsetY) Errors(
        int width, int height, int offsetX, bool usesOffset,
        bool widthIsNumber, bool heightIsNumber, bool offsetIsNumber, MonitorBounds monitor,
        int offsetY = 0, bool usesOffsetY = false, bool offsetYIsNumber = true)
    {
        var widthFits = width <= monitor.Width;
        var heightFits = height <= monitor.Height;
        return (
            widthIsNumber && !widthFits ? Format(Formats.Placement_Error_WidthTooLarge, monitor.Width) : null,
            heightIsNumber && height > monitor.Height ? Format(Formats.Placement_Error_HeightTooLarge, monitor.Height) : null,
            usesOffset && widthIsNumber && offsetIsNumber && widthFits && offsetX + width > monitor.Width
                ? Format(Formats.Placement_Error_OffsetTooLarge, monitor.Width - width)
                : null,
            usesOffsetY && heightIsNumber && offsetYIsNumber && heightFits && offsetY + height > monitor.Height
                ? Format(Formats.Placement_Error_OffsetYTooLarge, monitor.Height - height)
                : null);
    }

    private static string Format(System.Text.CompositeFormat format, int value) =>
        string.Format(CultureInfo.CurrentCulture, format, value);
}
