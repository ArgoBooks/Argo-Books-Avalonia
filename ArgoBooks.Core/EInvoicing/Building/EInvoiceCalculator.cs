using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Building;

/// <summary>
/// Works out an EN 16931 document's line amounts, VAT breakdown and totals the way the standard checks them:
/// each line rounded to the cent, VAT once per category and rate on the sum of those rounded amounts.
/// </summary>
public static class EInvoiceCalculator
{
    /// <summary>Commercial rounding to the cent, halves away from zero.</summary>
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Fills every computed amount on the document. The exemption reasons, codes and names already on its VAT breakdown are kept for the rows that still exist.
    /// </summary>
    /// <param name="payableTarget">The amount the customer was told, when prices include tax; the cents between it and the computed total go in BT-114.</param>
    /// <param name="taxCurrencyRate">The rate from the invoice currency to BT-6, which gives BT-111.</param>
    public static void Complete(EInvoiceDocument document, decimal? payableTarget = null, decimal? taxCurrencyRate = null)
    {
        foreach (var line in document.Lines)
        {
            foreach (var ac in line.AllowancesCharges)
                ac.Amount = Round(ac.Amount);
            line.NetAmount = LineNet(line);
        }

        foreach (var ac in document.AllowancesCharges)
            ac.Amount = Round(ac.Amount);

        document.VatBreakdown = Breakdown(document);

        var totals = document.Totals;
        totals.LineNetTotal = Round(document.Lines.Sum(l => l.NetAmount));
        totals.AllowanceTotal = Round(document.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount));
        totals.ChargeTotal = Round(document.AllowancesCharges.Where(a => a.IsCharge).Sum(a => a.Amount));
        totals.TaxExclusive = Round(totals.LineNetTotal - totals.AllowanceTotal + totals.ChargeTotal);
        totals.TaxTotal = Round(document.VatBreakdown.Sum(v => v.TaxAmount));
        totals.TaxInclusive = Round(totals.TaxExclusive + totals.TaxTotal);
        totals.Prepaid = Round(totals.Prepaid);

        if (payableTarget is { } target)
        {
            totals.Payable = Round(target - totals.Prepaid);
            totals.Rounding = Round(totals.Payable - (totals.TaxInclusive - totals.Prepaid));
        }
        else
        {
            totals.Rounding = Round(totals.Rounding);
            totals.Payable = Round(totals.TaxInclusive - totals.Prepaid + totals.Rounding);
        }

        if (document.TaxCurrency != null && taxCurrencyRate is > 0)
            document.TaxCurrencyRate = taxCurrencyRate;
        totals.TaxTotalInTaxCurrency = document.TaxCurrency != null && taxCurrencyRate is { } rate
            ? Round(totals.TaxTotal * rate)
            : document.TaxCurrency != null ? totals.TaxTotalInTaxCurrency : null;
    }

    /// <summary>BT-131: quantity times net price over base quantity, plus line charges, less line allowances, rounded to the cent.</summary>
    public static decimal LineNet(EInvoiceLine line)
    {
        var baseQuantity = line.BaseQuantity is { } b and not 0 ? b : 1m;
        var charges = line.AllowancesCharges.Where(a => a.IsCharge).Sum(a => a.Amount);
        var allowances = line.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount);
        return Round(line.Quantity * line.NetPrice / baseQuantity + charges - allowances);
    }

    /// <summary>The VAT on a category's taxable amount: its rate applied once to the whole amount, rounded to the cent.</summary>
    public static decimal VatOn(decimal taxableAmount, decimal? rate) => Round(taxableAmount * (rate ?? 0m) / 100m);

    /// <summary>Splits an amount over the shares in proportion to their weights, so the parts add up to the amount exactly; the last share takes the cent left over.</summary>
    public static List<decimal> Split(decimal amount, IReadOnlyList<decimal> weights)
    {
        var parts = new List<decimal>(weights.Count);
        if (weights.Count == 0)
            return parts;

        var total = weights.Sum();
        var given = 0m;
        for (var i = 0; i < weights.Count; i++)
        {
            if (i == weights.Count - 1)
            {
                parts.Add(Round(amount - given));
                break;
            }

            var share = total != 0 ? Round(amount * weights[i] / total) : Round(amount / weights.Count);
            parts.Add(share);
            given += share;
        }

        return parts;
    }

    private static List<EInvoiceVatBreakdown> Breakdown(EInvoiceDocument document)
    {
        var rows = new List<EInvoiceVatBreakdown>();
        EInvoiceVatBreakdown RowFor(string category, decimal? rate)
        {
            var key = KeyRate(category, rate);
            var row = rows.FirstOrDefault(r => r.Category == category && r.Rate == key);
            if (row != null)
                return row;

            var known = document.VatBreakdown.FirstOrDefault(r => r.Category == category && r.Rate == key);
            row = new EInvoiceVatBreakdown
            {
                Category = category,
                Rate = key,
                ExemptionReason = known?.ExemptionReason,
                ExemptionReasonCode = known?.ExemptionReasonCode,
                TaxCodeId = known?.TaxCodeId,
                CategoryName = known?.CategoryName
            };
            rows.Add(row);
            return row;
        }

        foreach (var line in document.Lines)
            RowFor(line.VatCategory, line.VatRate).TaxableAmount += line.NetAmount;

        foreach (var ac in document.AllowancesCharges)
            RowFor(ac.VatCategory ?? EInvoiceVatCategories.Standard, ac.VatRate).TaxableAmount += ac.IsCharge ? ac.Amount : -ac.Amount;

        foreach (var row in rows)
        {
            row.TaxableAmount = Round(row.TaxableAmount);
            row.TaxAmount = VatOn(row.TaxableAmount, row.Rate);
        }

        return rows;
    }

    private static decimal KeyRate(string category, decimal? rate) => category == EInvoiceVatCategories.OutOfScope ? 0m : rate ?? 0m;
}
