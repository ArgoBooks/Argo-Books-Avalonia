using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>Matches the tax lines printed on a scanned receipt to a tax code, so each printed tax is kept as its own part.</summary>
public static class ScannedTaxMatcher
{
    // A printed rate is often shortened, such as 9.98% for 9.975%.
    private const decimal RateTolerance = 0.01m;

    // A printed amount is the part's rate on the amount before tax, give or take the receipt's own rounding.
    private const decimal AmountTolerance = 0.02m;

    /// <summary>The code whose parts are named by every scanned line one to one, its parts taking the scanned amounts on the amount before tax; otherwise the fallback, the chooser's code, scaled to the total tax. Either way the parts add up to the total tax exactly.</summary>
    public static (string? CodeId, List<RecordedTaxPart> Parts) Match(
        IReadOnlyList<ScannedTaxLine> lines,
        IEnumerable<ResolvedTaxCode> candidates,
        ResolvedTaxCode? fallback,
        decimal totalTax,
        decimal taxable,
        SalesTaxRulesService? rules = null)
    {
        SalesTaxRulesService service = rules ?? SalesTaxRulesService.Shared;
        List<ScannedTaxLine> charged = lines.Where(l => TaxPartMath.Round(l.Amount) != 0).ToList();
        decimal before = TaxPartMath.Round(taxable);

        if (charged.Count > 0)
        {
            var best = candidates
                // A part at 0% on the date charges nothing, so only the parts charged then are named by the lines.
                .Where(c => c.Treatment != TaxTreatment.ReverseCharge && c.Parts.Count(p => p.Percent != 0) == charged.Count)
                .Select(c => (Code: c, LineOfPart: Pair(c, charged, service)))
                .Where(m => m.LineOfPart != null)
                .OrderByDescending(m => PrintedRatesAgreeing(m.Code, m.LineOfPart!, charged))
                // The receipt's own amounts outrank the chooser's guess, which only breaks ties between codes that fit them equally.
                .ThenByDescending(m => AmountsFitting(m.Code, m.LineOfPart!, charged, before))
                .ThenByDescending(m => m.Code.Id == fallback?.Id)
                .ThenByDescending(m => fallback?.Region != null
                                       && string.Equals(m.Code.Region, fallback.Region, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(m => m.Code.Treatment == TaxTreatment.Standard)
                .FirstOrDefault();

            if (best.Code != null)
            {
                List<RecordedTaxPart> parts = best.Code.Parts.Select((part, i) => new RecordedTaxPart
                {
                    AgencyId = part.AgencyId,
                    PartId = part.PartId,
                    Name = part.Name,
                    Percent = part.Percent,
                    Taxable = before,
                    Amount = best.LineOfPart![i] < 0 ? 0m : TaxPartMath.Round(charged[best.LineOfPart[i]].Amount),
                    ClaimableShare = part.ClaimableShare
                }).ToList();
                return (best.Code.Id, TaxPartMath.ScaleChargedTo(parts, TaxPartMath.Round(totalTax)));
            }
        }

        if (fallback == null)
        {
            return (null, []);
        }

        List<RecordedTaxPart> computed = TaxPartMath.Compute(fallback, before, amountIncludesTax: false);
        // A code with nothing charged cannot hold a printed tax, so the record keeps its tax with no code.
        if (!computed.Any(p => !p.ReverseCharge) && TaxPartMath.Round(totalTax) != 0)
        {
            return (null, []);
        }

        return (fallback.Id, TaxPartMath.ScaleChargedTo(computed, TaxPartMath.Round(totalTax)));
    }

    /// <summary>Gives a record made from a receipt the code its printed tax lines name, or else the code its purchase or sale starts with, leaving its tax and total as they are unless it is a new scan with no tax printed or typed; a new scan with a tax of 0 takes the home no-tax code as an import does (docs/Calculations.md §4), and a "No tax" code made for it is listed in <paramref name="newCodes"/>.</summary>
    public static void Apply(CompanyData data, Transaction record, IReadOnlyList<ScannedTaxLine> lines, SalesTaxRulesService? rules = null,
        bool newScan = false, List<TaxCode>? newCodes = null)
    {
        var tax = new ImportTaxContext(data, rules, newCodes);
        // A saved record's tax of 0 is a figure, as is a printed tax of 0.00, so only a new scan with no tax lines has none.
        if (newScan && lines.Count == 0 && TaxPartMath.Round(record.TaxAmount) == 0)
        {
            ImportedTax.Set(tax, record, null, null, taxGiven: false, zeroTaxIsNoTax: true);
            return;
        }

        TaxChoice choice = ImportedTax.Choose(data, record, tax.Chooser);
        IReadOnlyList<ResolvedTaxCode> candidates = record is Revenue ? tax.Catalog.ForSales(record.Date) : tax.Catalog.ForPurchases(record.Date);

        var (codeId, parts) = Match(lines, candidates, tax.Catalog.Resolve(choice.CodeId, record.Date),
            record.TaxAmount, record.Total - record.TaxAmount, tax.Rules);
        if (newScan && ImportedTax.NoTaxCodeFor(tax, tax.Catalog.Resolve(codeId, record.Date), record.TaxAmount, record.Date) is { } noTax)
        {
            codeId = noTax;
            parts = [];
        }

        record.TaxCodeId = codeId;
        record.TaxParts = parts;
        // A record left with no code keeps the chooser's place, so tax paid abroad is never claimed at home.
        record.SupplyPlace = codeId == null ? choice.Place : PlaceOf(choice, codeId, tax.Catalog.Resolve(codeId, record.Date));
    }

    // A code the lines named for another region is taxed in that region, not where the chooser looked.
    internal static SupplyPlace? PlaceOf(TaxChoice choice, string codeId, ResolvedTaxCode? code)
    {
        if (choice.CodeId == codeId)
        {
            return choice.Place;
        }

        return code is { Region: { Length: > 0 } region }
            ? new SupplyPlace { Country = code.Country, Region = RegionCodes.Normalize(code.Country, region) ?? region }
            : new SupplyPlace { Country = choice.Place.Country, Region = choice.Place.Region };
    }

    /// <summary>For each of the code's parts, the line paired with it (-1 for a part at 0%, which no line names), or null when the lines cannot each name a different charged part.</summary>
    private static int[]? Pair(ResolvedTaxCode code, IReadOnlyList<ScannedTaxLine> lines, SalesTaxRulesService rules)
    {
        var lineOfPart = Enumerable.Repeat(-1, code.Parts.Count).ToArray();
        var used = code.Parts.Select(p => p.Percent == 0).ToArray();

        bool Assign(int line)
        {
            if (line == lines.Count)
            {
                return true;
            }

            for (int part = 0; part < code.Parts.Count; part++)
            {
                if (used[part] || !NamedAs(code.Country, code.Parts[part], lines[line].Name, rules))
                {
                    continue;
                }

                used[part] = true;
                lineOfPart[part] = line;
                if (Assign(line + 1))
                {
                    return true;
                }

                used[part] = false;
                lineOfPart[part] = -1;
            }

            return false;
        }

        return Assign(0) ? lineOfPart : null;
    }

    private static int PrintedRatesAgreeing(ResolvedTaxCode code, int[] lineOfPart, IReadOnlyList<ScannedTaxLine> lines) =>
        code.Parts.Where((part, i) => lineOfPart[i] >= 0 && lines[lineOfPart[i]].Percent is { } printed && Math.Abs(printed - part.Percent) <= RateTolerance).Count();

    private static int AmountsFitting(ResolvedTaxCode code, int[] lineOfPart, IReadOnlyList<ScannedTaxLine> lines, decimal taxable) =>
        taxable == 0
            ? 0
            : code.Parts.Where((part, i) => lineOfPart[i] >= 0 && Math.Abs(TaxPartMath.Round(taxable * part.Percent / 100m) - lines[lineOfPart[i]].Amount) <= AmountTolerance).Count();

    /// <summary>Whether a printed label names the part, by its own name or one its rules file lists for it, such as TPS for GST; "G-GST" and "GST 5%" name GST too.</summary>
    private static bool NamedAs(string country, ResolvedPart part, string label, SalesTaxRulesService rules)
    {
        List<string> words = Words(label);
        if (words.Count == 0)
        {
            return false;
        }

        IEnumerable<string> names = new[] { part.Name }
            .Concat(rules.For(country)?.Part(part.PartId)?.Aliases ?? []);
        return names.Any(name => Contains(words, Words(name)));
    }

    private static List<string> Words(string text) =>
        text.Split(text.Where(c => !char.IsLetterOrDigit(c)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant())
            .ToList();

    private static bool Contains(List<string> words, List<string> name)
    {
        if (name.Count == 0 || name.Count > words.Count)
        {
            return false;
        }

        for (int start = 0; start + name.Count <= words.Count; start++)
        {
            if (name.Select((w, i) => w == words[start + i]).All(same => same))
            {
                return true;
            }
        }

        return false;
    }
}
