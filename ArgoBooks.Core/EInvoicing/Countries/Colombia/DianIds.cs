using System.Globalization;

namespace ArgoBooks.Core.EInvoicing.Colombian;

/// <summary>Colombian tax numbers: the NIT's check digit (dígito de verificación) and how a NIT is written.</summary>
public static class DianIds
{
    private static readonly int[] Weights = [3, 7, 13, 17, 19, 23, 29, 37, 41, 43, 47, 53, 59, 67, 71];

    /// <summary>The NIT's digits alone, without dots, dashes or a check digit after a dash.</summary>
    public static string Digits(string? nit)
    {
        string text = (nit ?? string.Empty).Trim();
        int dash = text.IndexOf('-');
        if (dash > 0)
            text = text[..dash];
        return new string(text.Where(char.IsDigit).ToArray());
    }

    /// <summary>The check digit DIAN's modulus 11 gives the NIT, or null for a number too long or empty.</summary>
    public static int? CheckDigit(string? nit)
    {
        string digits = Digits(nit);
        if (digits.Length is 0 or > 15)
            return null;
        int sum = 0;
        for (int i = 0; i < digits.Length; i++)
            sum += (digits[digits.Length - 1 - i] - '0') * Weights[i];
        int remainder = sum % 11;
        return remainder < 2 ? remainder : 11 - remainder;
    }

    /// <summary>The check digit written after the NIT, or null when none was typed.</summary>
    public static int? TypedCheckDigit(string? nit)
    {
        string text = (nit ?? string.Empty).Trim();
        int dash = text.LastIndexOf('-');
        return dash > 0 && int.TryParse(text[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int dv) ? dv : null;
    }

    /// <summary>A NIT as invoices print it, such as 901.482.736-8.</summary>
    public static string Format(string? nit)
    {
        string digits = Digits(nit);
        if (digits.Length == 0)
            return string.Empty;
        string grouped = long.Parse(digits, CultureInfo.InvariantCulture).ToString("#,0", Dots);
        return CheckDigit(digits) is { } dv ? $"{grouped}-{dv}" : grouped;
    }

    /// <summary>A cédula as payslips print it, with dots and no check digit.</summary>
    public static string FormatId(string? number)
    {
        string digits = Digits(number);
        return digits.Length == 0 ? string.Empty : long.Parse(digits, CultureInfo.InvariantCulture).ToString("#,0", Dots);
    }

    private static readonly NumberFormatInfo Dots = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };
}
