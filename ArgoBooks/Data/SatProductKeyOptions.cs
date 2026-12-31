using ArgoBooks.Core.EInvoicing.Mexican;

namespace ArgoBooks.Data;

/// <summary>A SAT product or service key as the product window offers it, with its code and official name.</summary>
public sealed record SatProductKeyOption(string Code, string Label)
{
    /// <summary>The option for a saved key, which keeps a key the catalogue doesn't hold rather than dropping it.</summary>
    public static SatProductKeyOption? For(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return null;
        return SatCatalogs.FindProductKey(code) is { } key ? Of(key) : new SatProductKeyOption(code.Trim(), code.Trim());
    }

    /// <summary>What the picker lists for the typed text, best first; with nothing typed, the chosen key, the company's other keys and the common ones.</summary>
    public static IReadOnlyList<SatProductKeyOption> Search(string? text, string? chosen, IEnumerable<string?> companyKeys)
    {
        if (!string.IsNullOrWhiteSpace(text))
            return SatCatalogs.SearchProductKeys(text).Select(Of).ToList();

        var used = companyKeys.OfType<string>().Select(k => k.Trim()).Where(k => k.Length > 0)
            .GroupBy(k => k).OrderByDescending(g => g.Count()).Select(g => g.Key);
        return new[] { chosen }.Concat(used).Concat(SatCatalogs.CommonProductKeys)
            .Select(For)
            .OfType<SatProductKeyOption>()
            .Distinct()
            .ToList();
    }

    private static SatProductKeyOption Of(SatCode key) => new(key.Code, $"{key.Code} · {key.Name}");

    public override string ToString() => Label;
}
