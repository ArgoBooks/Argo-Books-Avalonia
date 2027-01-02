using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Localization;
using Avalonia.Data.Converters;

namespace ArgoBooks.Converters;

/// <summary>Shows a pay frequency by its translated name, such as "Semi-monthly", while the bound value stays the enum.</summary>
public class PayFrequencyNameConverter : IValueConverter
{
    public static readonly PayFrequencyNameConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PayFrequency frequency ? frequency.DisplayName().Translate() : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException("The combo box binds the enum directly; only display goes through here.");
}
