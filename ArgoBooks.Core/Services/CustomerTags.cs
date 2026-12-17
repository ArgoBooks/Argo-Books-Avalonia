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

    /// <summary>Every tag the company has, each once, in alphabetical order.</summary>
    public static IReadOnlyList<string> InUse(CompanyData data) => Counts(data).Select(x => x.Tag).ToList();

    /// <summary>Whether any customer has the tag, or it was saved with a colour, in any case.</summary>
    public static bool Exists(CompanyData data, string tag) =>
        data.Customers.Any(c => c.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
        || data.Settings.CustomerTagColors.Keys.Contains(tag, StringComparer.OrdinalIgnoreCase);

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

    /// <summary>
    /// Every tag once, alphabetically, with how many customers have it. A tag saved with a colour stays
    /// listed with no customers until it is deleted.
    /// </summary>
    public static IReadOnlyList<(string Tag, int Customers)> Counts(CompanyData data) =>
        data.Customers
            .SelectMany(c => c.Tags.Distinct(StringComparer.OrdinalIgnoreCase))
            .Select(t => (Tag: t, Customers: 1))
            .Concat(data.Settings.CustomerTagColors.Keys.Select(t => (Tag: t, Customers: 0)))
            .GroupBy(x => x.Tag, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Tag: g.First().Tag, Customers: g.Sum(x => x.Customers)))
            .OrderBy(x => x.Tag, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Whether the name matches, in any case, a tag the company has other than <paramref name="from"/>.</summary>
    public static bool IsOtherTag(CompanyData data, string from, string to) =>
        !string.Equals(from, to, StringComparison.OrdinalIgnoreCase) && Exists(data, to);

    /// <summary>
    /// Renames the tag on every customer, keeping its place; a customer that already has the new name just
    /// loses the old one. Returns how many customers changed.
    /// </summary>
    public static int Rename(CompanyData data, string from, string to)
    {
        var combine = IsOtherTag(data, from, to);
        var target = combine ? Spelling(data, to) : to;
        var changed = 0;

        foreach (var customer in data.Customers)
        {
            var tags = customer.Tags;
            var index = tags.FindIndex(t => string.Equals(t, from, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                continue;

            if (combine && tags.Contains(target, StringComparer.OrdinalIgnoreCase))
                tags.RemoveAt(index);
            else if (tags[index] != target)
                tags[index] = target;
            else
                continue;
            changed++;
        }

        var colors = data.Settings.CustomerTagColors;
        var hadColor = colors.Keys.Any(k => string.Equals(k, from, StringComparison.OrdinalIgnoreCase));
        var color = ColorOf(data.Settings, from);
        DropColor(data.Settings, from);
        if (hadColor && !combine)
            SetColor(data.Settings, target, color);
        return changed;
    }

    /// <summary>Takes the tag off every customer and drops its colour. Returns how many customers changed.</summary>
    public static int Remove(CompanyData data, string tag)
    {
        var changed = 0;
        foreach (var customer in data.Customers)
        {
            if (customer.Tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase)) > 0)
                changed++;
        }
        DropColor(data.Settings, tag);
        return changed;
    }

    private static void DropColor(CompanySettings settings, string tag)
    {
        foreach (var name in settings.CustomerTagColors.Keys.Where(k => string.Equals(k, tag, StringComparison.OrdinalIgnoreCase)).ToList())
            settings.CustomerTagColors.Remove(name);
    }

    /// <summary>The customer's tags that show in red, in the order the customer has them.</summary>
    public static IReadOnlyList<string> RedTags(CompanySettings settings, Customer? customer) =>
        customer == null
            ? []
            : customer.Tags.Where(t => ColorOf(settings, t) == CustomerTagColor.Red).ToList();
}
