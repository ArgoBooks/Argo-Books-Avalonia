using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.India;

/// <summary>The UTR, the 12-digit reference a bank gives every UPI payment, as typed on a payment and as printed on a bank statement.</summary>
public static partial class UpiReferences
{
    public const int Length = 12;

    public const string Message = "A UPI reference is the 12-digit UTR in your bank's payment message.";

    /// <summary>The reference as its 12 digits, with any spaces or dashes taken out, or null when it isn't a UTR.</summary>
    public static string? Clean(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
            return null;
        var digits = string.Concat(reference.Where(c => !char.IsWhiteSpace(c) && c != '-'));
        return digits.Length == Length && digits.All(char.IsAsciiDigit) ? digits : null;
    }

    /// <summary>Every run of exactly 12 digits in a statement line's description, in order.</summary>
    public static List<string> InText(string? text) =>
        string.IsNullOrEmpty(text) ? [] : TwelveDigits().Matches(text).Select(m => m.Value).ToList();

    /// <summary>The UTR of a statement line that says it is a UPI transfer, or null for any other line.</summary>
    public static string? OfUpiTransfer(string? description) =>
        description != null && UpiWord().IsMatch(description) && InText(description) is [var utr, ..] ? utr : null;

    [GeneratedRegex(@"(?<!\d)\d{12}(?!\d)")]
    private static partial Regex TwelveDigits();

    [GeneratedRegex(@"(?<![A-Za-z])UPI(?![A-Za-z])", RegexOptions.IgnoreCase)]
    private static partial Regex UpiWord();
}
