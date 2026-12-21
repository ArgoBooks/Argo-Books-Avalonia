using System.Globalization;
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
            if (part.PercentOn(today) is { } percent)
            {
                parts.Add($"{part.Name} {percent.ToString("0.####", CultureInfo.InvariantCulture)}%");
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
            PartlyClaimable = rules.Codes.Where(c => ClaimedShare(rules, c) < 1).Select(c => c.Name).ToList(),
            Schemes = schemes,
            ReverseCharge = rules.Codes.Any(c => c.Treatment == TaxTreatment.ReverseCharge),
            CashBasis = cashBasis,
            PricesIncludeTax = rules.PricesIncludeTax,
            Frequencies = rules.Agencies.SelectMany(a => a.Frequencies).Distinct().Select(f => f.ToString()).ToList(),
            Oss = rules.Bloc != null || rules.MemberOf != null,
        };
    }

    // The smallest share of any part the code lets a business claim; a code with no parts is fully claimable.
    private static decimal ClaimedShare(SalesTaxRules rules, TaxCodeRule code) =>
        code.Parts.Select(p => p.ClaimableShare ?? rules.Part(p.PartId)?.ClaimableShare ?? 1m).DefaultIfEmpty(1m).Min();
}
