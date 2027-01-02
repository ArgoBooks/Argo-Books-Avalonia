using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Pairs the taxes a seller set up in Square with the company's own sales tax codes.</summary>
public class SquareTaxCodes(CompanyData data, TaxCodeCatalog catalog, SalesTaxRulesService? rules = null)
{
    private const decimal RateTolerance = 0.001m;

    private readonly SupplyPlace _home = BlocDistanceSales.HomePlace(data, rules ?? SalesTaxRulesService.Shared);

    /// <summary>The company's sales code of the tax's rate, preferring one named like the tax and one for the whole country, or null when it has none.</summary>
    public string? BestCode(SquareTaxRate tax, DateTime date) =>
        Candidates(date)
            .Where(c => Pair(c, [tax]) != null)
            .OrderByDescending(c => c.Parts.Any(p => SameName(p.Name, tax.Name)) || c.Name.StartsWith(tax.Name, StringComparison.OrdinalIgnoreCase))
            .ThenBy(c => string.IsNullOrWhiteSpace(c.Region) ? 0 : 1)
            .FirstOrDefault()?.Id;

    /// <summary>The code for a line with these Square taxes and each tax's part in it: the one chosen for them all, else one whose parts pair, else the largest tax's.</summary>
    public (ResolvedTaxCode? Code, ResolvedPart?[] Parts) For(IReadOnlyList<SquareTaxRate> taxes, IReadOnlyList<SquareTaxSetting> settings, DateTime date)
    {
        var chosen = taxes.Select(t => settings.FirstOrDefault(s => s.SquareTaxId == t.Key)?.TaxCodeId).ToList();
        if (chosen.Distinct().Count() == 1 && catalog.Resolve(chosen[0], date) is { } same)
        {
            if (Pair(same, taxes) is { } paired)
                return (same, paired);
            if (taxes.Count == 1)
                return (same, [same.Parts.Count == 1 ? same.Parts[0] : Closest(same, taxes[0])]);
        }

        if (taxes.Count > 1)
        {
            foreach (var code in Candidates(date).OrderBy(c => SameRegion(c) ? 0 : 1))
            {
                if (Pair(code, taxes) is { } paired)
                    return (code, paired);
            }
        }

        var largest = taxes.Select((t, i) => (Tax: t, Code: chosen[i])).OrderByDescending(t => t.Tax.Percent).First();
        if (catalog.Resolve(largest.Code, date) is { } fallback)
            return (fallback, taxes.Select(t => Closest(fallback, t)).ToArray());
        return (null, new ResolvedPart?[taxes.Count]);
    }

    /// <summary>The sales codes charged at home: not reverse charge, with at least one part, for the country and either no region or the company's.</summary>
    private IEnumerable<ResolvedTaxCode> Candidates(DateTime date) =>
        catalog.ForSales(date).Where(c =>
            c.Treatment != TaxTreatment.ReverseCharge
            && c.Parts.Count > 0
            && string.Equals(c.Country, _home.Country, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(c.Region) || SameRegion(c)));

    private bool SameRegion(ResolvedTaxCode code) =>
        !string.IsNullOrWhiteSpace(code.Region)
        && string.Equals(RegionCodes.Normalize(code.Country, code.Region), _home.Region, StringComparison.OrdinalIgnoreCase);

    /// <summary>The code's part for each tax, one to one by rate and preferring a part named like the tax, or null when they don't pair.</summary>
    private static ResolvedPart?[]? Pair(ResolvedTaxCode code, IReadOnlyList<SquareTaxRate> taxes)
    {
        if (code.Parts.Count != taxes.Count)
            return null;

        var paired = new ResolvedPart?[taxes.Count];
        var used = new bool[code.Parts.Count];
        foreach (var i in Enumerable.Range(0, taxes.Count).OrderByDescending(i => taxes[i].Percent))
        {
            var part = Enumerable.Range(0, code.Parts.Count)
                .Where(p => !used[p] && Math.Abs(code.Parts[p].Percent - taxes[i].Percent) <= RateTolerance)
                .OrderByDescending(p => SameName(code.Parts[p].Name, taxes[i].Name))
                .Select(p => (int?)p)
                .FirstOrDefault();
            if (part is not { } index)
                return null;
            used[index] = true;
            paired[i] = code.Parts[index];
        }
        return paired;
    }

    private static ResolvedPart? Closest(ResolvedTaxCode code, SquareTaxRate tax) =>
        code.Parts.Where(p => Math.Abs(p.Percent - tax.Percent) <= RateTolerance)
            .OrderByDescending(p => SameName(p.Name, tax.Name))
            .FirstOrDefault();

    private static bool SameName(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
