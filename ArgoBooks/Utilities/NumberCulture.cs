using System.Globalization;

namespace ArgoBooks.Utilities;

/// <summary>
/// The computer's culture with the decimal point, grouping and minus sign money is shown with,
/// since a number box only accepts "." and every amount it holds is read back with this culture.
/// </summary>
public static class NumberCulture
{
    public static CultureInfo For(CultureInfo computer)
    {
        var culture = (CultureInfo)computer.Clone();
        var numbers = culture.NumberFormat;
        var money = CultureInfo.InvariantCulture.NumberFormat;

        numbers.NumberDecimalSeparator = numbers.CurrencyDecimalSeparator = numbers.PercentDecimalSeparator = money.NumberDecimalSeparator;
        numbers.NumberGroupSeparator = numbers.CurrencyGroupSeparator = numbers.PercentGroupSeparator = money.NumberGroupSeparator;
        numbers.NumberGroupSizes = numbers.CurrencyGroupSizes = numbers.PercentGroupSizes = [3];
        numbers.NegativeSign = money.NegativeSign;
        numbers.PositiveSign = money.PositiveSign;
        return culture;
    }

    /// <summary>The decimal separator of the computer's own region, which people still type in money boxes.</summary>
    public static char ComputerDecimalSeparator { get; private set; } = '.';

    /// <summary>Makes it the culture of this thread and of every thread started after it.</summary>
    public static void Apply()
    {
        ComputerDecimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator.FirstOrDefault('.');
        var culture = For(CultureInfo.CurrentCulture);
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
    }
}
