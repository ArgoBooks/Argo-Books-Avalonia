namespace ArgoBooks.Core.EInvoicing.Poland;

/// <summary>The Polish tax number (NIP): ten digits, the last a check digit.</summary>
public static class PolishNip
{
    private static readonly int[] Weights = [6, 5, 7, 2, 3, 4, 5, 6, 7];

    /// <summary>The ten digits of a NIP typed with spaces, dashes or a PL prefix, or null when it isn't ten digits.</summary>
    public static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var text = value.Trim().ToUpperInvariant();
        if (text.StartsWith("PL", StringComparison.Ordinal))
            text = text[2..];
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        return digits.Length == 10 && text.All(c => char.IsAsciiDigit(c) || c is ' ' or '-' or '.') ? digits : null;
    }

    /// <summary>Whether the ten digits carry a correct check digit and match the FA(3) pattern for a NIP.</summary>
    public static bool IsValid(string? value)
    {
        if (Clean(value) is not { } nip || nip[0] == '0' || (nip[1] == '0' && nip[2] == '0'))
            return false;
        var sum = 0;
        for (var i = 0; i < 9; i++)
            sum += (nip[i] - '0') * Weights[i];
        var check = sum % 11;
        return check != 10 && check == nip[9] - '0';
    }

    /// <summary>The NIP shown the way Polish invoices print it, such as 525-287-03-41.</summary>
    public static string Format(string nip) => nip.Length == 10 ? $"{nip[..3]}-{nip[3..6]}-{nip[6..8]}-{nip[8..]}" : nip;
}
