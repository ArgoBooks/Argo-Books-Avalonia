using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Summarises the built rules files into the index the website page reads.</summary>
public static class SalesTaxIndexBuilder
{
    public static SalesTaxIndex Build(IEnumerable<SalesTaxRules> rules, IEnumerable<SalesTaxDropped> dropped, DateTime today)
    {
        return new SalesTaxIndex
        {
            GeneratedOn = today,
            Countries = rules.OrderBy(r => r.Country, StringComparer.Ordinal).Select(r => Entry(r, today)).ToList(),
            Dropped = dropped.OrderBy(d => d.Code, StringComparer.Ordinal).ToList(),
        };
    }

    private static SalesTaxIndexEntry Entry(SalesTaxRules rules, DateTime today)
    {
        var parts = new List<string>();
        foreach (TaxPartRule part in rules.Parts)
        {
            if (part.PercentOn(today) is { } percent && !TakenOver(rules, part, today))
            {
                parts.Add($"{part.Name} {TaxCodeNames.Percent(percent)}");
            }
        }

        bool cashBasis = rules.FilingMethods.Any(m => m.CashBasisAllowed);
        var schemes = rules.FilingMethods.Where(m => m.Kind != FilingMethodKind.Regular).Select(m => m.Name).ToList();
        if (cashBasis)
        {
            schemes.Add("Cash basis");
        }

        return new SalesTaxIndexEntry
        {
            Code = rules.Country,
            Name = rules.Name,
            Revision = rules.Revision,
            CheckedOn = rules.CheckedOn,
            ReviewBy = rules.ReviewBy,
            Parts = parts,
            PartlyClaimable = rules.Codes.Where(c => ClaimedShare(rules, c, today) < 1).Select(c => TaxCodeNames.Resolve(rules, c, today)).ToList(),
            Schemes = schemes,
            ReverseCharge = rules.Codes.Any(c => c.Treatment == TaxTreatment.ReverseCharge),
            CashBasis = cashBasis,
            PricesIncludeTax = rules.PricesIncludeTax,
            Frequencies = rules.Agencies.SelectMany(a => a.Frequencies).Distinct().Select(f => f.ToString()).ToList(),
            Oss = rules.Bloc != null || rules.MemberOf != null,
        };
    }

    // A tax split by date into parts of one name, such as Ghana's levies before and after the 2026 reform, is listed once at the rate charged today.
    private static bool TakenOver(SalesTaxRules rules, TaxPartRule part, DateTime today) =>
        part.PercentOn(today) == 0m
        && rules.Parts.Any(other => other != part && other.Name == part.Name && other.PercentOn(today) > 0m
                                    && part.Rates.Any(r => r.Percent != 0m && r.From.Date <= today.Date && other.PercentOn(r.From) is null or 0m));

    // The smallest share the code lets a business claim of any part; a part at 0% today beside one charged today takes nothing, and a code with no parts is fully claimable.
    private static decimal ClaimedShare(SalesTaxRules rules, TaxCodeRule code, DateTime today)
    {
        bool charged = code.Parts.Any(p => rules.Part(p.PartId)?.PercentOn(today) > 0m);
        return code.Parts.Where(p => !charged || rules.Part(p.PartId)?.PercentOn(today) is not 0m)
            .Select(p => p.ClaimableShare ?? rules.Part(p.PartId)?.ClaimableShare ?? 1m).DefaultIfEmpty(1m).Min();
    }
}
