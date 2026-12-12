using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Entities;

namespace ArgoBooks.Core.Services;

/// <summary>
/// The rules every customer tag follows, wherever it is typed or imported, and the company-wide
/// colour each tag shows in.
/// </summary>
public static partial class CustomerTags
{
    public const int MaxLength = 30;

    private static readonly char[] Separators = [',', ';'];

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>
    /// The tag as it is stored: separators removed, spaces tidied and cut to the length limit.
    /// Null when nothing is left.
    /// </summary>
    public static string? Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        // A tag never holds a separator, so a spreadsheet cell of joined tags always splits back into the same tags.
        var text = Whitespace().Replace(new string(raw.Where(c => !Separators.Contains(c)).ToArray()), " ").Trim();
        if (text.Length > MaxLength)
            text = text[..MaxLength].TrimEnd();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Splits text such as "Red Flag, 2026; MLC Jan" into clean tags, dropping repeats.</summary>
    public static List<string> Parse(string? text)
    {
        var tags = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return tags;

        foreach (var part in text.Split(Separators))
        {
            if (Clean(part) is { } tag)
                Add(tags, tag);
        }
        return tags;
    }

    public static string Join(IEnumerable<string> tags) => string.Join(", ", tags);

    /// <summary>Adds the tag unless the list already has it in any case. Returns whether it was added.</summary>
    public static bool Add(List<string> tags, string tag)
    {
        if (tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            return false;
        tags.Add(tag);
        return true;
    }

    /// <summary>Every tag any customer has, each once, in alphabetical order.</summary>
    public static IReadOnlyList<string> InUse(CompanyData data) =>
        data.Customers
            .SelectMany(c => c.Tags)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>The spelling the company already uses for this tag, so "red flag" joins "Red Flag".</summary>
    public static string Spelling(CompanyData data, string tag) =>
        data.Customers.SelectMany(c => c.Tags)
            .Concat(data.Settings.CustomerTagColors.Keys)
            .FirstOrDefault(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))
        ?? tag;

    /// <summary>Cleans each tag, takes the company's spelling and drops repeats.</summary>
    public static List<string> Normalize(CompanyData data, IEnumerable<string> tags)
    {
        var result = new List<string>();
        foreach (var raw in tags)
        {
            if (Clean(raw) is { } tag)
                Add(result, Spelling(data, tag));
        }
        return result;
    }

    public static CustomerTagColor ColorOf(CompanySettings settings, string tag)
    {
        foreach (var (name, color) in settings.CustomerTagColors)
        {
            if (string.Equals(name, tag, StringComparison.OrdinalIgnoreCase))
                return color;
        }
        return CustomerTagColor.Gray;
    }

    public static void SetColor(CompanySettings settings, string tag, CustomerTagColor color)
    {
        foreach (var name in settings.CustomerTagColors.Keys.Where(k => string.Equals(k, tag, StringComparison.OrdinalIgnoreCase)).ToList())
            settings.CustomerTagColors.Remove(name);
        settings.CustomerTagColors[tag] = color;
    }

    /// <summary>The customer's tags that show in red, in the order the customer has them.</summary>
    public static IReadOnlyList<string> RedTags(CompanySettings settings, Customer? customer) =>
        customer == null
            ? []
            : customer.Tags.Where(t => ColorOf(settings, t) == CustomerTagColor.Red).ToList();
}
