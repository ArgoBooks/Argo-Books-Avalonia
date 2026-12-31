namespace ArgoBooks.Helpers;

/// <summary>
/// The one rule for avatar initials: the first letter of the first and last words, or the
/// first two letters of a single word, leaving out a company's legal form at the end, such as "(Pty) Ltd".
/// </summary>
public static class InitialsHelper
{
    private static readonly HashSet<string> LegalForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Pty", "Pte", "Pvt", "Ltd", "Limited", "Inc", "Incorporated", "LLC", "LLP", "Corp", "Corporation", "GmbH", "SARL", "PLC",
    };

    // These are also people's first names and surnames, such as "Mary Co" or "Ana Sa", so they only count as a legal form after two other words.
    private static readonly HashSet<string> ShortLegalForms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Co", "CC", "AG", "SA", "BV", "NV", "Private",
    };

    public static string From(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "?";

        string[] all = name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        // Words without a letter, such as the "&" in "Smith & Co", give no initial.
        var words = all.Where(w => w.Any(char.IsLetter)).ToList();
        if (words.Count == 0)
            return all[0][..Math.Min(2, all[0].Length)].ToUpperInvariant();

        int count = words.Count;
        while (count > 1 && IsLegalForm(words[count - 1], count - 1))
            count--;

        var initials = count >= 2
            ? $"{FirstLetter(words[0])}{FirstLetter(words[count - 1])}"
            : new string(words[0].Where(char.IsLetter).Take(2).ToArray());
        return initials.ToUpperInvariant();
    }

    public static string From(string? firstName, string? lastName) => From($"{firstName} {lastName}");

    private static char FirstLetter(string word) => word.First(char.IsLetter);

    // Dots, brackets and commas are dropped, so "Pte.", "(Pty)" and "S.A." read as the forms they are.
    private static bool IsLegalForm(string word, int wordsBefore)
    {
        string form = new(word.Where(char.IsLetterOrDigit).ToArray());
        return LegalForms.Contains(form) || (wordsBefore >= 2 && ShortLegalForms.Contains(form));
    }
}
