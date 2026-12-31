using System.Globalization;

namespace ArgoBooks.Core.Services.Czech;

/// <summary>The QR Platba code a Czech invoice prints, in the Short Payment Descriptor format of the ČBA standard v1.2.</summary>
public static class QrPlatba
{
    /// <summary>The caption printed with the code, so a customer knows their banking app can read it.</summary>
    public const string Caption = "QR Platba";

    /// <summary>The descriptor a banking app reads: the account as an IBAN, the amount, the currency, the variable symbol, the due date and a message.</summary>
    public static string Spayd(string iban, decimal amount, string? variableSymbol, DateTime? due, string? message)
    {
        var parts = new List<string> { "SPD*1.0", "ACC:" + iban, "AM:" + amount.ToString("0.00", CultureInfo.InvariantCulture), "CC:CZK" };
        if (VariableSymbol(variableSymbol) is { } symbol)
            parts.Add("X-VS:" + symbol);
        if (due is { } date)
            parts.Add("DT:" + date.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(message))
            parts.Add("MSG:" + Value(message, 60));
        return string.Join('*', parts);
    }

    /// <summary>The variable symbol for an invoice number: its digits, up to the 10 the standard allows, or null when it has none.</summary>
    public static string? VariableSymbol(string? invoiceNumber)
    {
        var digits = string.Concat((invoiceNumber ?? "").Where(char.IsAsciiDigit)).TrimStart('0');
        return digits.Length == 0 ? null : digits.Length > 10 ? digits[^10..] : digits;
    }

    // The standard reserves the asterisk as the separator and cuts a long value to its maximum.
    private static string Value(string text, int max)
    {
        var value = text.Trim().Replace("*", "%2A");
        return value.Length > max ? value[..max] : value;
    }
}
