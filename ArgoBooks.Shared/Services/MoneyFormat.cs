using System.Globalization;

namespace ArgoBooks.Core.Services;

/// <summary>
/// How every amount is written out, on the desktop (through <c>CurrencyInfo.Format</c>) and on the
/// phone, which has no currency table of its own and gets the symbol from the snapshot.
/// </summary>
public static class MoneyFormat
{
    // Built from the invariant culture rather than en-IN, because the computer's own Indian culture can put a space after ₹, and Urdu and Marathi group differently.
    private static readonly NumberFormatInfo LakhGrouping = Lakhs();

    /// <summary>
    /// "$1,234.56", "-$1,234.56", or "¥1,235" for a currency without minor units. Invariant grouping and decimal
    /// separators, so the machine's locale never produces a hybrid such as "$1.234,56".
    /// </summary>
    public static string Format(decimal amount, string symbol, int decimalPlaces) =>
        Format(amount, string.Empty, symbol, decimalPlaces);

    /// <summary>
    /// The same as the symbol-only overload, except that rupees are grouped in lakhs and crores the way India
    /// writes them: "₹1,23,45,678.50" and "-₹1,200.00".
    /// </summary>
    public static string Format(decimal amount, string currencyCode, string symbol, int decimalPlaces)
    {
        // Rounded first, so an amount that shows as zero never carries a minus sign.
        var shown = Math.Round(amount, decimalPlaces == 0 ? 0 : 2, MidpointRounding.AwayFromZero);
        var digits = Math.Abs(shown).ToString(decimalPlaces == 0 ? "N0" : "N2", NumbersFor(currencyCode));
        return shown < 0 ? "-" + symbol + digits : symbol + digits;
    }

    /// <summary>An amount without its symbol, grouped the way its currency is written: "4,86,000.00" or "-18,000.00" for rupees.</summary>
    public static string Number(decimal amount, string currencyCode, int decimalPlaces = 2)
    {
        var shown = Math.Round(amount, decimalPlaces, MidpointRounding.AwayFromZero);
        return shown.ToString("N" + decimalPlaces, NumbersFor(currencyCode));
    }

    /// <summary>The separators and grouping a currency's amounts are written with: lakh and crore groups for rupees, thousands for the rest.</summary>
    public static NumberFormatInfo NumbersFor(string? currencyCode) =>
        IsRupees(currencyCode) ? LakhGrouping : CultureInfo.InvariantCulture.NumberFormat;

    public static bool IsRupees(string? currencyCode) => string.Equals(currencyCode, "INR", StringComparison.OrdinalIgnoreCase);

    private static NumberFormatInfo Lakhs()
    {
        var numbers = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        numbers.NumberGroupSizes = numbers.CurrencyGroupSizes = [3, 2];
        numbers.CurrencySymbol = "₹";
        numbers.CurrencyPositivePattern = 0;
        numbers.CurrencyNegativePattern = 1;
        return NumberFormatInfo.ReadOnly(numbers);
    }
}
