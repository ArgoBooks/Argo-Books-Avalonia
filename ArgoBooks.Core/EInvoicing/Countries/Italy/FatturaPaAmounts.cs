using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>One DettaglioLinee row: an invoice line, or a document discount or charge written as a line so it counts in the taxable amount.</summary>
internal sealed record FatturaPaRow(
    int Number,
    string? Kind,
    string Description,
    decimal? Quantity,
    string? Unit,
    DateOnly? Start,
    DateOnly? End,
    decimal UnitPrice,
    decimal Total,
    decimal Rate,
    string? Natura,
    bool Withheld,
    string? SellerItemId,
    int? LineIndex);

/// <summary>One DatiRiepilogo row: the taxable amount and VAT for a rate, or for a Natura when no VAT is charged.</summary>
internal sealed record FatturaPaSummaryRow(decimal Rate, string? Natura, decimal Taxable, decimal Tax, string? Reference);

/// <summary>Works out FatturaPA's rows and summary the way SdI checks them (rules 00421, 00422 and 00423).</summary>
internal static class FatturaPaAmounts
{
    public static List<FatturaPaRow> Rows(EInvoiceDocument document)
    {
        var italy = document.Country.Italy;
        var withholding = italy?.Withholding != null;
        var rows = new List<FatturaPaRow>();
        for (var i = 0; i < document.Lines.Count; i++)
        {
            var line = document.Lines[i];
            var stamp = ItalyStampDuty.IsStampLine(line.Name);
            var quantity = Math.Abs(line.Quantity);
            var unitPrice = quantity == 0 ? line.NetAmount : UnitPrice(line, quantity);
            var description = string.IsNullOrWhiteSpace(line.Description) || line.Description == line.Name
                ? line.Name
                : $"{line.Name} - {line.Description}";
            rows.Add(new FatturaPaRow(
                rows.Count + 1,
                null,
                FatturaPaText.Latin(description, 1000) ?? "-",
                quantity == 0 ? null : quantity,
                line.UnitCode is "C62" or "H87" or "" ? null : FatturaPaText.Latin(line.UnitCode, 10),
                line.Period?.Start,
                line.Period?.End,
                unitPrice,
                line.NetAmount,
                line.VatRate ?? 0m,
                NaturaOf(line.VatRate, line.VatCategoryName, stamp),
                withholding && !stamp,
                FatturaPaText.Latin(line.SellerItemId, 35),
                i));
        }

        foreach (var charge in document.AllowancesCharges)
        {
            var amount = charge.IsCharge ? charge.Amount : -charge.Amount;
            var reason = charge.Reason ?? (charge.IsCharge ? "Maggiorazione" : "Sconto");
            rows.Add(new FatturaPaRow(
                rows.Count + 1,
                charge.IsCharge ? "AC" : "SC",
                FatturaPaText.Latin(reason, 1000) ?? "-",
                null, null, null, null,
                amount,
                amount,
                charge.VatRate ?? 0m,
                NaturaOf(charge.VatRate, charge.VatCategoryName, false),
                withholding && charge.IsCharge,
                null,
                null));
        }

        return rows;
    }

    public static List<FatturaPaSummaryRow> Summary(EInvoiceDocument document, IReadOnlyList<FatturaPaRow> rows)
    {
        var groups = rows.GroupBy(r => (r.Rate, r.Natura)).ToDictionary(g => g.Key, g => g.Sum(r => r.Total));
        if (document.Country.Italy?.PensionFund is { Amount: not 0 } fund)
        {
            var key = (fund.VatRate, fund.VatRate == 0 ? fund.Natura : null);
            groups[key] = groups.GetValueOrDefault(key) + fund.Amount;
        }

        return groups
            .OrderByDescending(g => g.Key.Rate)
            .ThenBy(g => g.Key.Natura, StringComparer.Ordinal)
            .Select(g => new FatturaPaSummaryRow(
                g.Key.Rate,
                g.Key.Natura,
                EInvoiceCalculator.Round(g.Value),
                EInvoiceCalculator.VatOn(EInvoiceCalculator.Round(g.Value), g.Key.Rate),
                g.Key.Natura == null ? null : ReferenceFor(document, g.Key.Natura)))
            .ToList();
    }

    public static decimal Total(IEnumerable<FatturaPaSummaryRow> summary) => EInvoiceCalculator.Round(summary.Sum(s => s.Taxable + s.Tax));

    /// <summary>What the customer pays: the total less the ritenuta they pay to the tax office for the seller.</summary>
    public static decimal Payable(EInvoiceDocument document, decimal total) =>
        EInvoiceCalculator.Round(total - (document.Country.Italy?.Withholding?.Amount ?? 0m));

    /// <summary>The Natura a row carries: only rows without VAT have one, and the stamp-duty line is always N1.</summary>
    public static string? NaturaOf(decimal? rate, string? natura, bool stamp)
    {
        if (stamp)
            return "N1";
        if (rate is > 0)
            return null;
        return string.IsNullOrWhiteSpace(natura) ? null : natura.Trim();
    }

    // The schema has no negative quantities, so a returned item is a positive quantity at a negative price.
    private static decimal UnitPrice(EInvoiceLine line, decimal quantity)
    {
        var price = line.Quantity < 0 ? -line.NetPrice : line.NetPrice;
        var plain = line.AllowancesCharges.Count == 0 && line.BaseQuantity is null or 1m;
        return plain && EInvoiceCalculator.Round(quantity * price) == line.NetAmount
            ? price
            : Math.Round(line.NetAmount / quantity, 8, MidpointRounding.AwayFromZero);
    }

    private static string? ReferenceFor(EInvoiceDocument document, string natura)
    {
        if (natura == "N1")
            return null;

        var taxCodes = document.Lines.Where(l => l.VatCategoryName == natura).Select(l => l.TaxCodeId)
            .Concat(document.AllowancesCharges.Where(a => a.VatCategoryName == natura).Select(a => a.TaxCodeId))
            .ToHashSet();
        var reason = document.VatBreakdown.FirstOrDefault(v => v.TaxCodeId != null && taxCodes.Contains(v.TaxCodeId) && v.ExemptionReason != null)?.ExemptionReason;
        return FatturaPaText.Latin(reason, 100);
    }
}
