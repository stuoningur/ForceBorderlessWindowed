using System.Globalization;
using System.Windows.Data;

namespace ForceBorderlessWindowed.Views;

/// <summary>A number times the converter parameter, e.g. 0.75 of the screen height for the most a submenu may take.</summary>
public sealed class ScaleConverter : IValueConverter
{
    public static ScaleConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double number && double.TryParse(parameter as string, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor)
            ? number * factor
            : Binding.DoNothing;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
