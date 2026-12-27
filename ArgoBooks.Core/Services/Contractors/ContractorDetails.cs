using System.Text.RegularExpressions;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;

namespace ArgoBooks.Core.Services.Contractors;

/// <summary>What is wrong with a contractor's tax number, if anything.</summary>
public enum TaxNumberIssue
{
    None,
    Missing,
    BadSin,
    PartialBusinessNumber,
    BadBusinessNumber,
    NotNineDigits,
    BadAbn
}

/// <summary>Cleans, checks and formats the tax numbers and names a contractor slip carries.</summary>
public static partial class ContractorDetails
{
    [GeneratedRegex(@"^\d{9}[A-Z]{2}\d{4}$")]
    private static partial Regex BusinessNumberPattern();

    private static bool KeepsLetters(ContractorKind kind, bool unitedStates) =>
        !unitedStates && kind != ContractorKind.Person;

    /// <summary>Keeps digits, plus upper-cased letters for a Canadian business number.</summary>
    public static string Normalize(string? value, ContractorKind kind, bool unitedStates)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var letters = KeepsLetters(kind, unitedStates);
        return new string(value
            .Where(c => char.IsAsciiDigit(c) || (letters && char.IsAsciiLetter(c)))
            .Select(char.ToUpperInvariant)
            .ToArray());
    }

    /// <summary>Finds the first problem with a stored tax number, or <see cref="TaxNumberIssue.None"/>.</summary>
    public static TaxNumberIssue Check(string? number, ContractorKind kind, bool unitedStates)
    {
        if (string.IsNullOrEmpty(number)) return TaxNumberIssue.Missing;

        var nineDigits = number.Length == 9 && number.All(char.IsAsciiDigit);
        if (unitedStates)
            return nineDigits ? TaxNumberIssue.None : TaxNumberIssue.NotNineDigits;

        if (kind == ContractorKind.Person)
            return nineDigits && PassesLuhn(number) ? TaxNumberIssue.None : TaxNumberIssue.BadSin;

        if (nineDigits) return TaxNumberIssue.PartialBusinessNumber;
        return BusinessNumberPattern().IsMatch(number) ? TaxNumberIssue.None : TaxNumberIssue.BadBusinessNumber;
    }

    /// <summary>Lays a stored tax number out the way the slip prints it.</summary>
    public static string Format(string number, ContractorKind kind, bool unitedStates)
    {
        var nineDigits = number.Length == 9 && number.All(char.IsAsciiDigit);

        if (unitedStates)
        {
            if (!nineDigits) return number;
            return kind == ContractorKind.Person
                ? $"{number[..3]}-{number[3..5]}-{number[5..]}"
                : $"{number[..2]}-{number[2..]}";
        }

        if (kind == ContractorKind.Person)
            return nineDigits ? $"{number[..3]} {number[3..6]} {number[6..]}" : number;

        return BusinessNumberPattern().IsMatch(number)
            ? $"{number[..9]} {number[9..11]} {number[11..]}"
            : number;
    }

    /// <summary>The US recipient copy hides all but the last four digits.</summary>
    public static string Truncated(string number, ContractorKind kind)
    {
        var last = number.Length >= 4 ? number[^4..] : number;
        return kind == ContractorKind.Person ? $"***-**-{last}" : $"**-***{last}";
    }

    /// <summary>Keeps only the digits of an Australian business number.</summary>
    public static string NormalizeAbn(string? value) =>
        string.IsNullOrEmpty(value) ? string.Empty : new string(value.Where(char.IsAsciiDigit).ToArray());

    /// <summary>Finds the problem with a stored Australian business number, or <see cref="TaxNumberIssue.None"/>.</summary>
    public static TaxNumberIssue CheckAbn(string? number)
    {
        if (string.IsNullOrEmpty(number)) return TaxNumberIssue.Missing;
        return IsAbn(number) ? TaxNumberIssue.None : TaxNumberIssue.BadAbn;
    }

    /// <summary>Whether eleven digits pass the ATO's check: take one from the first digit, weight each digit, and the sum divides by 89.</summary>
    public static bool IsAbn(string number)
    {
        if (number.Length != 11 || !number.All(char.IsAsciiDigit)) return false;

        int[] weights = [10, 1, 3, 5, 7, 9, 11, 13, 15, 17, 19];
        var sum = 0;
        for (var i = 0; i < 11; i++)
        {
            var digit = number[i] - '0' - (i == 0 ? 1 : 0);
            sum += digit * weights[i];
        }
        return sum % 89 == 0;
    }

    /// <summary>Groups an ABN the way the ATO writes it, such as 51 824 753 556.</summary>
    public static string FormatAbn(string number) =>
        number.Length == 11 && number.All(char.IsAsciiDigit)
            ? $"{number[..2]} {number[2..5]} {number[5..8]} {number[8..]}"
            : number;

    /// <summary>The name a business or corporation is filed under.</summary>
    public static string LegalName(Supplier s) =>
        string.IsNullOrWhiteSpace(s.TaxLegalName) ? s.Name : s.TaxLegalName;

    /// <summary>The name printed on the slip.</summary>
    public static string DisplayName(Supplier s)
    {
        if (s.ContractorKind != ContractorKind.Person) return LegalName(s);
        var person = $"{s.TaxGivenName} {s.TaxSurname}".Trim();
        return person.Length > 0 ? person : s.Name;
    }

    private static bool PassesLuhn(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
        }
        return sum % 10 == 0;
    }
}
