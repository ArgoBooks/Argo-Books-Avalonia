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

    /// <summary>Reads a typed percent such as "2.7", "2,7" or "2.7%", taking a lone "." or "," as the decimal point, since a percent never needs a thousands separator.</summary>
    public static bool TryParsePercent(string? text, out decimal percent)
    {
        percent = 0m;
        string typed = (text ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (typed.Count(c => c is '.' or ',') > 1)
        {
            return false;
        }

        return decimal.TryParse(typed.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out percent);
    }
}
