namespace ArgoBooks.Helpers;

/// <summary>
/// The one rule for avatar initials: the first letter of the first and last words, or the
/// first two letters of a single word, leaving out a company's legal form at the end, such as "(Pty) Ltd".
/// </summary>
public static class InitialsHelper
{
    private static readonly HashSet<string> LegalForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pty", "Pte", "Ltd", "Limited", "Inc", "Incorporated", "LLC", "LLP", "Corp", "Corporation", "Co", "CC",
        "GmbH", "AG", "SA", "SARL", "BV", "NV", "Pvt", "Private", "PLC",
    };

    public static string From(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "?";

        var words = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int count = words.Length;
        while (count > 1 && IsLegalForm(words[count - 1]))
            count--;

        var initials = count >= 2
            ? $"{words[0][0]}{words[count - 1][0]}"
            : words[0][..Math.Min(2, words[0].Length)];
        return initials.ToUpperInvariant();
    }

    public static string From(string? firstName, string? lastName) => From($"{firstName} {lastName}");

    // Dots, brackets and commas are dropped, so "Pte.", "(Pty)" and "S.A." read as the forms they are.
    private static bool IsLegalForm(string word) => LegalForms.Contains(new string(word.Where(char.IsLetterOrDigit).ToArray()));
}
