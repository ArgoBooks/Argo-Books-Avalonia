using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A record's tax parts from its code, each rounded to the cent and always adding up to a known total (docs/Calculations.md §4).</summary>
public static class TaxPartMath
{
    /// <summary>The parts of a code charged on an amount, which already holds the tax when amountIncludesTax is set.</summary>
    public static List<RecordedTaxPart> Compute(ResolvedTaxCode code, decimal amount, bool amountIncludesTax)
    {
        bool reverseCharge = code.Treatment == TaxTreatment.ReverseCharge;

        // A reverse-charge price never holds the tax, because the buyer owes it on top.
        if (!amountIncludesTax || reverseCharge)
        {
            decimal taxable = Round(amount);
            return code.Parts.Select(p => Recorded(p, taxable, Round(amount * p.Percent / 100m), reverseCharge)).ToList();
        }

        decimal percent = code.Percent;
        decimal tax = Round(amount * percent / (100m + percent));
        return Split(code, Round(amount) - tax, tax);
    }

    /// <summary>The parts with their amounts scaled so they add up to a tax typed by hand.</summary>
    public static List<RecordedTaxPart> ScaleTo(IReadOnlyList<RecordedTaxPart> parts, decimal tax)
    {
        List<decimal> amounts = Shares(parts.Select(p => p.Amount).ToList(), tax);
        return parts.Select((p, i) =>
        {
            RecordedTaxPart scaled = p.Clone();
            scaled.Amount = amounts[i];
            return scaled;
        }).ToList();
    }

    /// <summary>A saved tax amount split over a code's parts in proportion to their rates.</summary>
    public static List<RecordedTaxPart> SplitSaved(ResolvedTaxCode code, decimal taxable, decimal savedTax) =>
        Split(code, Round(taxable), savedTax);

    /// <summary>The tax a record charges, leaving out reverse-charge parts the buyer owes itself.</summary>
    public static decimal Tax(IEnumerable<RecordedTaxPart> parts) =>
        parts.Where(p => !p.ReverseCharge).Sum(p => p.Amount);

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static List<RecordedTaxPart> Split(ResolvedTaxCode code, decimal taxable, decimal tax)
    {
        bool reverseCharge = code.Treatment == TaxTreatment.ReverseCharge;
        List<decimal> amounts = Shares(code.Parts.Select(p => p.Percent).ToList(), tax);
        return code.Parts.Select((p, i) => Recorded(p, taxable, amounts[i], reverseCharge)).ToList();
    }

    /// <summary>A total split by weight, each share rounded, with the leftover cent on the largest weight (the first on a tie).</summary>
    private static List<decimal> Shares(IReadOnlyList<decimal> weights, decimal total)
    {
        if (weights.Count == 0)
        {
            return [];
        }

        decimal sum = weights.Sum();
        List<decimal> shares = weights.Select(w => sum == 0 ? 0m : Round(total * w / sum)).ToList();

        int largest = 0;
        for (int i = 1; i < weights.Count; i++)
        {
            if (Math.Abs(weights[i]) > Math.Abs(weights[largest]))
            {
                largest = i;
            }
        }

        shares[largest] += Round(total) - shares.Sum();
        return shares;
    }

    internal static RecordedTaxPart Recorded(ResolvedPart part, decimal taxable, decimal amount, bool reverseCharge) => new()
    {
        AgencyId = part.AgencyId,
        PartId = part.PartId,
        Name = part.Name,
        Percent = part.Percent,
        Taxable = taxable,
        Amount = amount,
        ClaimableShare = part.ClaimableShare,
        ReverseCharge = reverseCharge
    };
}
