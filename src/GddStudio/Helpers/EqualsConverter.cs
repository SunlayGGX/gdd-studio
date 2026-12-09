using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace GddStudio.Helpers;

/// <summary>
/// value == parameter, as a bool or a Visibility depending on the target.
/// ConvertBack returns the parameter when checked, so a RadioButton can drive a string property.
/// </summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var equal = Equals(value?.ToString(), parameter?.ToString());
        return targetType == typeof(Visibility) ? equal ? Visibility.Visible : Visibility.Collapsed : equal;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : Binding.DoNothing;
}
