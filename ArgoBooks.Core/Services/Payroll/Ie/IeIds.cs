using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Checks PPSNs, employer registration numbers, Employment IDs and IBANs, and masks a PPSN or IBAN for display.</summary>
public static partial class IeIds
{
    private const string CheckLetters = "WABCDEFGHIJKLMNOPQRSTUV";

    [GeneratedRegex(@"^[0-9]{7}[A-W][A-Z]?$")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_\-]{1,20}$")]
    private static partial Regex EmploymentIdPattern();

    [GeneratedRegex(@"^[A-Z]{2}[0-9]{2}[A-Z0-9]{11,30}$")]
    private static partial Regex IbanPattern();

    /// <summary>The value without spaces and in capitals, as the checks read it and the files carry it.</summary>
    public static string Normalize(string? value) => (value ?? string.Empty).Replace(" ", string.Empty).Trim().ToUpperInvariant();

    /// <summary>Seven digits and one or two letters, the shape a PPSN and an employer registration number share.</summary>
    public static bool HasNumberShape(string? value) => NumberPattern().IsMatch(Normalize(value));

    /// <summary>The check letter for seven digits and an optional second letter: weights 8 to 2 on the digits, 9 on the second letter, the remainder of 23, with 0 as W.</summary>
    public static char CheckLetter(string digits, char? secondLetter = null)
    {
        int sum = 0;
        for (int i = 0; i < 7; i++) sum += (digits[i] - '0') * (8 - i);
        if (secondLetter is char letter && letter is >= 'A' and <= 'Z') sum += (letter - 'A' + 1) * 9;
        return CheckLetters[sum % 23];
    }

    /// <summary>Whether the number has the shape and its check letter matches its digits.</summary>
    public static bool CheckLetterMatches(string? value)
    {
        string number = Normalize(value);
        if (!NumberPattern().IsMatch(number)) return false;
        char? second = number.Length == 9 ? number[8] : null;
        return CheckLetter(number[..7], second) == number[7];
    }

    /// <summary>Whether the PPSN has the shape and a matching check letter.</summary>
    public static bool IsPpsn(string? ppsn) => CheckLetterMatches(ppsn);

    /// <summary>Whether the employer registration number has the shape and a matching check letter.</summary>
    public static bool IsEmployerNumber(string? number) => CheckLetterMatches(number);

    /// <summary>Up to 20 letters, digits, underscores and hyphens, as Revenue takes an Employment ID.</summary>
    public static bool IsEmploymentId(string? id) => id != null && EmploymentIdPattern().IsMatch(id.Trim());

    /// <summary>Whether the IBAN has the shape, Ireland's 22 characters when it is Irish, and passes the mod 97 check.</summary>
    public static bool IsIban(string? iban)
    {
        string value = Normalize(iban);
        if (!IbanPattern().IsMatch(value) || value.Length > 34) return false;
        if (value.StartsWith("IE", StringComparison.Ordinal) && value.Length != 22) return false;

        int remainder = 0;
        foreach (char c in value[4..] + value[..4])
        {
            int digit = c is >= '0' and <= '9' ? c - '0' : c - 'A' + 10;
            remainder = digit >= 10 ? (remainder * 100 + digit) % 97 : (remainder * 10 + digit) % 97;
        }
        return remainder == 1;
    }

    /// <summary>The PPSN with all but its last three characters hidden, such as *****03F.</summary>
    public static string MaskPpsn(string? ppsn)
    {
        string value = Normalize(ppsn);
        if (value.Length == 0) return string.Empty;
        return value.Length <= 3 ? new string('*', value.Length) : "*****" + value[^3..];
    }

    /// <summary>The IBAN with only its country, check digits and last four shown, such as IE29 ···· 5678.</summary>
    public static string MaskIban(string? iban)
    {
        string value = Normalize(iban);
        if (value.Length == 0) return string.Empty;
        return value.Length <= 8 ? new string('*', value.Length) : $"{value[..4]} \u00B7\u00B7\u00B7\u00B7 {value[^4..]}";
    }

    /// <summary>The reference Revenue's files carry for an employee without a PPSN.</summary>
    public static string EmployerReference(int number) => $"ARGO-{number}";
}
