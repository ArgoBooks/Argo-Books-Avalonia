using System.Globalization;
using System.Text;

namespace ArgoBooks.Shared.Mobile;

/// <summary>
/// Reads the amounts and date typed on the phone's Review screen. Kept apart from ReviewViewModel
/// so it can be tested without a device.
/// </summary>
public static class ReviewFieldParser
{
    /// <summary>How the Review screen shows a scanned date, which is always read back first.</summary>
    public const string DateFormat = "MMM d, yyyy";

    /// <summary>
    /// Reads an amount whichever of "." and "," the owner uses for cents, ignoring currency signs
    /// and spaces. A lone separator followed by three digits is ambiguous, so the phone's own
    /// number format decides whether "1,250" means 1250 or 1.25.
    /// </summary>
    public static bool TryParseAmount(string? text, CultureInfo culture, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string trimmed = text.Trim();
        bool negative = trimmed.StartsWith('-') || trimmed.StartsWith('−')
            || trimmed.StartsWith(culture.NumberFormat.NegativeSign, StringComparison.Ordinal);

        var kept = new StringBuilder();
        foreach (char c in trimmed)
        {
            if (char.IsAsciiDigit(c) || c == '.' || c == ',') kept.Append(c);
        }
        string number = kept.ToString();
        if (!number.Any(char.IsAsciiDigit)) return false;

        int lastDot = number.LastIndexOf('.');
        int lastComma = number.LastIndexOf(',');
        char? decimalSeparator = null;
        if (lastDot >= 0 && lastComma >= 0)
        {
            decimalSeparator = lastDot > lastComma ? '.' : ',';
        }
        else if (lastDot >= 0 || lastComma >= 0)
        {
            char separator = lastDot >= 0 ? '.' : ',';
            int digitsAfter = number.Length - number.LastIndexOf(separator) - 1;
            bool once = number.IndexOf(separator) == number.LastIndexOf(separator);
            if (once && (digitsAfter != 3 || culture.NumberFormat.NumberDecimalSeparator == separator.ToString()))
            {
                decimalSeparator = separator;
            }
        }

        var normalized = new StringBuilder();
        foreach (char c in number)
        {
            if (char.IsAsciiDigit(c)) normalized.Append(c);
            else if (c == decimalSeparator) normalized.Append('.');
        }
        string result = normalized.ToString();
        if (result.IndexOf('.') != result.LastIndexOf('.')) return false;

        if (!decimal.TryParse(result, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)) return false;

        value = negative ? -parsed : parsed;
        return true;
    }

    /// <summary>Reads a date in the format the screen shows it, or else the way the phone's owner writes dates.</summary>
    public static bool TryParseDate(string? text, CultureInfo culture, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string trimmed = text.Trim();
        return DateTime.TryParseExact(trimmed, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value)
            || DateTime.TryParse(trimmed, culture, DateTimeStyles.AllowWhiteSpaces, out value);
    }
}
