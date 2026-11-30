using System.Globalization;

using ForceBorderlessWindowed.Models;
using ForceBorderlessWindowed.Resources;

namespace ForceBorderlessWindowed.ViewModels;

/// <summary>
/// What the number fields of the placement editor do with typed text: which number it means and what is wrong with it.
/// Pure functions, so the rules can be tested without an editor.
/// </summary>
internal static class PlacementInput
{
    /// <summary>Hands a valid number to <paramref name="apply"/>; returns the field's error, or null.</summary>
    public static string? Parse(string text, int minimum, Action<int> apply)
    {
        // long: "99999999999" is a number that's too big, not "not a number"
        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var number))
        {
            return Strings.Placement_Error_NotANumber;
        }

        if (number < minimum || number > WindowPlacement.MaxCoordinate)
        {
            return string.Format(CultureInfo.CurrentCulture, Formats.Placement_Error_Range, minimum, WindowPlacement.MaxCoordinate);
        }

        apply((int)number);
        return null;
    }

    /// <summary>Keeps the text as typed while it already means this number (e.g. " 1920"), otherwise formats it.</summary>
    public static string Sync(string text, int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var current) && current == value
            ? text
            : value.ToString(CultureInfo.CurrentCulture);
}
