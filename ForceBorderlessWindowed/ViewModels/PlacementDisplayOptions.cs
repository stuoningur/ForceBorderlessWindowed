using System.Globalization;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>The entries of the placement editor's display list, and the size limit that goes with "the game's display".</summary>
internal static class PlacementDisplayOptions
{
    /// <summary>The widest and the tallest connected display combined: the largest size any display allows.</summary>
    public static MonitorBounds Largest(IReadOnlyList<DisplayInfo> displays, MonitorBounds fallback) =>
        displays.Count == 0
            ? fallback
            : new MonitorBounds(0, 0, displays.Max(d => d.Bounds.Width), displays.Max(d => d.Bounds.Height));

    /// <summary>Primary, "the game's display", every connected display, plus the kept one if it's not connected.</summary>
    /// <param name="keep">The choice to keep across rebuilds: the selected display, or the saved one on the first call.</param>
    public static List<DisplayOption> Build(
        IReadOnlyList<DisplayInfo> displays, (DisplayTarget Target, string? Id, string? Name) keep)
    {
        var options = new List<DisplayOption>();

        var primaryLabel = displays.FirstOrDefault(d => d.IsPrimary) is { } primary
            ? string.Format(CultureInfo.CurrentCulture, Formats.Placement_Display_PrimaryOption,
                primary.Name, primary.Bounds.Width, primary.Bounds.Height)
            : Strings.Placement_Display_PrimaryShort;
        options.Add(new DisplayOption(DisplayTarget.Primary, null, null, primaryLabel, Strings.Placement_Display_PrimaryShort));

        options.Add(new DisplayOption(DisplayTarget.Current, null, null,
            Strings.Placement_Display_Current, Strings.Placement_Display_CurrentShort));

        foreach (var display in displays)
        {
            var label = string.Format(CultureInfo.CurrentCulture, Formats.Placement_Display_Option,
                display.Number, display.Name, display.Bounds.Width, display.Bounds.Height);
            options.Add(new DisplayOption(DisplayTarget.Specific, display.Id, display.Name, label, display.Name));
        }

        // A saved display that is unplugged right now stays selectable, so the setting isn't lost
        if (keep.Target == DisplayTarget.Specific && !options.Any(o => o.Matches(keep.Target, keep.Id)))
        {
            var name = keep.Name ?? keep.Id ?? "?";
            var label = string.Format(CultureInfo.CurrentCulture, Formats.Placement_Display_NotConnected, name);
            options.Add(new DisplayOption(DisplayTarget.Specific, keep.Id, keep.Name, label, label));
        }

        return options;
    }
}
