using ArgoBooks.Core.Models.SalesTax;

namespace ArgoBooks.Core.Services.SalesTax;

/// <summary>A record's tax parts from its code, each part rounded to the cent once per document (docs/Calculations.md §4).</summary>
public static class TaxPartMath
{
    /// <summary>The parts of a code charged on an amount, which already holds the tax when amountIncludesTax is set.</summary>
    public static List<RecordedTaxPart> Compute(ResolvedTaxCode code, decimal amount, bool amountIncludesTax) =>
        ComputeAll([(code, amount)], amountIncludesTax);

    /// <summary>The parts of one document's codes, each charged on its amount, with each part added up over its codes and rounded once.</summary>
    public static List<RecordedTaxPart> ComputeAll(IReadOnlyList<(ResolvedTaxCode Code, decimal Amount)> charges, bool amountsIncludeTax)
    {
        var rows = charges.SelectMany((c, index) =>
        {
            bool reverseCharge = c.Code.Treatment == TaxTreatment.ReverseCharge;
            // A reverse-charge price never holds the tax, because the buyer owes it on top.
            bool inside = amountsIncludeTax && !reverseCharge;
            decimal divisor = 100m + (inside ? c.Code.Percent : 0m);
            return c.Code.Parts.Select(part => (Charge: index, Inside: inside, Key: (Part: part, ReverseCharge: reverseCharge),
                Tax: c.Amount * part.Percent / divisor));
        }).ToList();

        var parts = rows.GroupBy(r => r.Key).Select(g => (g.Key, Total: g.Sum(r => r.Tax))).ToList();
        var totals = parts.ToDictionary(p => p.Key, p => p.Total);

        // A charge's tax inside its price is its share of each rounded part, so its taxable amount and its tax add up to the price.
        decimal TaxInside(int charge) => rows
            .Where(r => r.Charge == charge && r.Inside && totals[r.Key] != 0)
            .Sum(r => Round(totals[r.Key]) * r.Tax / totals[r.Key]);

        List<decimal> net = charges.Select((c, index) => c.Amount - TaxInside(index)).ToList();

        return parts.Select(p => Recorded(p.Key.Part,
                Round(rows.Where(r => r.Key == p.Key).Sum(r => net[r.Charge])),
                Round(p.Total), p.Key.ReverseCharge))
            .ToList();
    }

    /// <summary>The amount a code taxes once the first part of each item's price it leaves untaxed is taken off, as Massachusetts does on clothing up to $175.</summary>
    public static decimal Taxed(ResolvedTaxCode code, decimal amount, IEnumerable<(decimal Quantity, decimal UnitPrice)> items)
    {
        if (code.ExemptPerItem is not { } perItem || amount == 0)
        {
            return amount;
        }

        decimal untaxed = items.Sum(i => Math.Abs(i.Quantity) * Math.Min(Math.Max(i.UnitPrice, 0m), perItem));
        return Math.Sign(amount) * Math.Max(0m, Math.Abs(amount) - untaxed);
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

    /// <summary>The charged parts scaled to a tax typed by hand, with reverse-charge parts left as they are because the typed tax never holds them.</summary>
    public static List<RecordedTaxPart> ScaleChargedTo(IReadOnlyList<RecordedTaxPart> parts, decimal tax)
    {
        List<RecordedTaxPart> charged = ScaleTo(parts.Where(p => !p.ReverseCharge).ToList(), tax);
        int next = 0;
        return parts.Select(p => p.ReverseCharge ? p.Clone() : charged[next++]).ToList();
    }

    /// <summary>The parts with any fraction of a cent the tax holds beyond them added to the largest charged part, so they add up to it exactly.</summary>
    public static List<RecordedTaxPart> KeepFraction(List<RecordedTaxPart> parts, decimal tax)
    {
        decimal leftover = tax - Tax(parts);
        if (leftover != 0 && parts.Where(p => !p.ReverseCharge).MaxBy(p => Math.Abs(p.Amount)) is { } largest)
        {
            largest.Amount += leftover;
        }

        return parts;
    }

    /// <summary>A saved tax amount split over a code's parts in proportion to their rates.</summary>
    public static List<RecordedTaxPart> SplitSaved(ResolvedTaxCode code, decimal taxable, decimal savedTax) =>
        Split(code, Round(taxable), savedTax);

    /// <summary>The tax a record charges, leaving out reverse-charge parts the buyer owes itself.</summary>
    public static decimal Tax(IEnumerable<RecordedTaxPart> parts) =>
        parts.Where(p => !p.ReverseCharge).Sum(p => p.Amount);

    /// <summary>Names a part the same way wherever it is listed, so a part on the paper can be found again by its key.</summary>
    public static string KeyOf(RecordedTaxPart part) =>
        Key(part.AgencyId, part.PartId, part.Name, part.Percent, part.ClaimableShare, part.ReverseCharge);

    /// <summary>The key a part of a code is listed under once charged.</summary>
    public static string KeyOf(ResolvedPart part, bool reverseCharge) =>
        Key(part.AgencyId, part.PartId, part.Name, part.Percent, part.ClaimableShare, reverseCharge);

    private static string Key(string agencyId, string partId, string name, decimal percent, decimal share, bool reverseCharge) =>
        string.Join("|", agencyId, partId, name,
            percent.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture),
            share.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture),
            reverseCharge ? "rc" : "");

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>The part of an amount a claimable share claims back.</summary>
    // A share such as 1.185/1.18 has no exact decimal, so the product drops what lies beyond twenty places, far below any amount of money, and a claim of half a cent still rounds up.
    public static decimal Claimed(decimal amount, decimal share) => Math.Round(amount * share, 20, MidpointRounding.AwayFromZero);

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

    private static RecordedTaxPart Recorded(ResolvedPart part, decimal taxable, decimal amount, bool reverseCharge) => new()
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
