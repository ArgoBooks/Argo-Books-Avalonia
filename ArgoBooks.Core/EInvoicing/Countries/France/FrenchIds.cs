using System.Globalization;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>SIREN and SIRET numbers, the French VAT number made from a SIREN, and the directory address schemes.</summary>
public static class FrenchIds
{
    /// <summary>ISO 6523 scheme of a SIREN in BT-30 and BT-47.</summary>
    public const string SirenScheme = "0002";

    /// <summary>ISO 6523 scheme of a SIRET in BT-29 and BT-46.</summary>
    public const string SiretScheme = "0009";

    /// <summary>The scheme of an address in the French national directory, in BT-34 and BT-49.</summary>
    public const string DirectoryScheme = "0225";

    public static string Digits(string? value) => new((value ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    /// <summary>Nine digits that pass the Luhn check, as INSEE numbers every SIREN.</summary>
    public static bool IsSiren(string? value) => Digits(value) is { Length: 9 } digits && Luhn(digits);

    /// <summary>A SIREN followed by the five-digit establishment number, fourteen digits that pass the Luhn check.</summary>
    public static bool IsSiret(string? value) => Digits(value) is { Length: 14 } digits && Luhn(digits);

    /// <summary>The intra-EU VAT number of a SIREN: FR, a two-digit key, then the SIREN.</summary>
    public static string VatNumber(string siren)
    {
        var digits = Digits(siren);
        var key = (12 + 3 * (long.Parse(digits, CultureInfo.InvariantCulture) % 97)) % 97;
        return $"FR{key:00}{digits}";
    }

    /// <summary>A SIREN printed in groups of three, such as 912 345 676, or a SIRET with its establishment number after.</summary>
    public static string Spaced(string? value)
    {
        var digits = Digits(value);
        return digits.Length switch
        {
            9 => $"{digits[..3]} {digits[3..6]} {digits[6..]}",
            14 => $"{digits[..3]} {digits[3..6]} {digits[6..9]} {digits[9..]}",
            _ => value?.Trim() ?? string.Empty
        };
    }

    /// <summary>The directory address made from a SIREN, used when the business has declared no other.</summary>
    public static string DirectoryAddress(string siren) => $"{DirectoryScheme}:{Digits(siren)}";

    private static bool Luhn(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1)
                digit = digit * 2 is var doubled && doubled > 9 ? doubled - 9 : doubled;
            sum += digit;
        }
        return sum % 10 == 0;
    }
}
