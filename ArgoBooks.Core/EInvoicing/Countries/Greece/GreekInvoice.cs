using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Model;

namespace ArgoBooks.Core.EInvoicing.Greek;

/// <summary>One line as myDATA and GOBL take it: a positive net amount with its VAT category and income classification.</summary>
public sealed class GreekLine
{
    public int Number { get; init; }
    public string Name { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public string UnitCode { get; init; } = "C62";

    /// <summary>The net unit price before discounts.</summary>
    public decimal Price { get; init; }

    /// <summary>The line's own discount with its share of the invoice's, which GOBL keeps on the line because myDATA has no invoice discount.</summary>
    public decimal Discount { get; init; }

    public decimal Net { get; init; }
    public decimal Vat { get; set; }
    public decimal? Percent { get; init; }
    public int VatCategory { get; init; }
    public int? Exemption { get; init; }
    public string IncomeCategory { get; set; } = string.Empty;
    public string IncomeType { get; set; } = string.Empty;

    /// <summary>True for a fee or shipping charge on the invoice, which myDATA takes as a line of its own.</summary>
    public bool IsCharge { get; init; }

    internal bool? IsService { get; init; }
    internal string EnCategory { get; init; } = EInvoiceVatCategories.Standard;
}

/// <summary>A document as myDATA sees it, worked out once so GOBL, InvoicesDoc and the income classification number their lines the same way.</summary>
public sealed class GreekInvoice
{
    public string InvoiceType { get; init; } = "1.1";

    /// <summary>The type whose classification pairs apply, which for 5.1, 1.6, 2.4 and 11.4 is the type of the invoice cited.</summary>
    public string ClassificationType { get; init; } = "1.1";

    public string Series { get; init; } = "0";
    public string Aa { get; init; } = string.Empty;
    public int Branch { get; init; }
    public string? CorrelatedMark { get; init; }
    public List<GreekLine> Lines { get; init; } = [];
    public int PaymentType { get; init; }
    public string PaymentKey { get; init; } = "promissory-note";
    public decimal TotalNet => Lines.Sum(l => l.Net);
    public decimal TotalVat => Lines.Sum(l => l.Vat);
    public decimal TotalGross => TotalNet + TotalVat;

    /// <summary>Lines Argo can't send as they stand, by their place on the invoice: myDATA and GOBL take only positive amounts.</summary>
    public List<int> NegativeLines { get; init; } = [];

    /// <summary>Lines whose no-VAT reason, the myDATA exemption category, is missing.</summary>
    public List<int> MissingExemptions { get; init; } = [];

    public static GreekInvoice From(CompanyData data, EInvoiceDocument document)
    {
        var settings = data.Settings.EInvoicing?.Greece;
        var greece = document.Country.Greece;
        var fallback = settings?.IncomeCategory is { Length: > 0 } wanted ? wanted : "category1_1";
        var date = document.IssueDate.ToDateTime(TimeOnly.MinValue);
        var negative = new List<int>();
        var missing = new List<int>();
        var lines = new List<GreekLine>();

        var discounts = Discounts(document);
        foreach (var (line, index) in document.Lines.Select((l, i) => (l, i)))
        {
            var share = discounts.GetValueOrDefault(index);
            var net = line.NetAmount - share;
            if (net < 0)
                negative.Add(index);
            if (net <= 0)
                continue;
            var (category, exemption) = Vat(data, line.TaxCodeId, line.VatCategory, line.VatRate, date);
            if (category == 7 && exemption == null)
                missing.Add(index);
            var own = line.AllowancesCharges.Where(a => !a.IsCharge).Sum(a => a.Amount) - line.AllowancesCharges.Where(a => a.IsCharge).Sum(a => a.Amount);
            lines.Add(new GreekLine
            {
                Number = lines.Count + 1, Name = string.IsNullOrWhiteSpace(line.Name) ? "-" : line.Name, Quantity = line.Quantity == 0 ? 1 : Math.Abs(line.Quantity),
                UnitCode = line.UnitCode, Price = line.Quantity == 0 ? net : line.NetPrice, Discount = Math.Max(0m, own + share), Net = net,
                Percent = category == 7 ? null : line.VatRate, VatCategory = category, Exemption = category == 7 ? exemption : null,
                IncomeCategory = line.IsService switch { true => "category1_3", false when fallback == "category1_3" => "category1_1", _ => fallback },
                IsService = line.IsService, EnCategory = line.VatCategory
            });
        }

        foreach (var charge in document.AllowancesCharges.Where(a => a.IsCharge && a.Amount > 0))
        {
            var (category, exemption) = Vat(data, charge.TaxCodeId, charge.VatCategory ?? EInvoiceVatCategories.Standard, charge.VatRate, date);
            if (category == 7 && exemption == null)
                missing.Add(document.Lines.Count);
            lines.Add(new GreekLine
            {
                Number = lines.Count + 1, Name = string.IsNullOrWhiteSpace(charge.Reason) ? "Charge" : charge.Reason, Quantity = 1, Price = charge.Amount,
                Net = charge.Amount, Percent = category == 7 ? null : charge.VatRate, VatCategory = category, Exemption = category == 7 ? exemption : null,
                IncomeCategory = lines.FirstOrDefault()?.IncomeCategory ?? fallback, IsCharge = true,
                EnCategory = charge.VatCategory ?? EInvoiceVatCategories.Standard
            });
        }
        SpreadVat(document, lines);

        var goods = lines.Where(l => !l.IsCharge).ToList();
        var services = goods.Count > 0 && goods.All(l => l.IncomeCategory is "category1_3" or "category1_5") && goods.Any(l => l.IncomeCategory == "category1_3");
        var baseType = GreekCodes.BaseType(document.Buyer, services);
        var chosen = greece?.InvoiceType is { Length: > 0 } picked && GreekCodes.InvoiceTypes.Contains(picked) && !GreekCodes.Correlates(picked) ? picked : null;
        var type = document.TypeCode switch
        {
            EInvoiceTypeCodes.CreditNote => document.Buyer.IsConsumer ? "11.4" : "5.1",
            EInvoiceTypeCodes.DebitNote => document.Buyer.IsConsumer ? baseType : services ? "2.4" : "1.6",
            _ => chosen ?? baseType
        };
        var classificationType = GreekCodes.Correlates(type) ? baseType : type;
        foreach (var line in lines)
        {
            if (!GreekCodes.IncomeCategories(classificationType).Contains(line.IncomeCategory))
                line.IncomeCategory = classificationType.StartsWith("2.", StringComparison.Ordinal) || classificationType == "11.2" ? "category1_3" : "category1_1";
            line.IncomeType = GreekCodes.IncomeType(classificationType, line.IncomeCategory, settings?.IncomeType);
        }

        var account = document.PaymentInstructions.SelectMany(p => p.CreditTransfers).Select(t => t.AccountId).FirstOrDefault(a => a.Length > 0);
        var (paymentType, paymentKey) = GreekCodes.PaymentMeans(document.PaymentInstructions.FirstOrDefault()?.MeansCode, account, document.Buyer.IsConsumer);
        var (series, aa) = SplitNumber(document.Number, greece?.Series);
        return new GreekInvoice
        {
            InvoiceType = type,
            ClassificationType = classificationType,
            Series = series,
            Aa = aa,
            Branch = greece is { Branch: > 0 } ? greece.Branch : settings?.Branch ?? 0,
            CorrelatedMark = GreekCodes.Correlates(type) ? greece?.CorrelatedMark ?? document.PrecedingInvoices.FirstOrDefault()?.SystemId : null,
            Lines = lines,
            PaymentType = paymentType,
            PaymentKey = paymentKey,
            NegativeLines = negative,
            MissingExemptions = missing
        };
    }

    /// <summary>The series and number myDATA keys an invoice on: the letters before the last digits, such as INV and 0042 in INV-0042, or series 0.</summary>
    public static (string Series, string Aa) SplitNumber(string number, string? series)
    {
        number = number.Trim();
        if (!string.IsNullOrWhiteSpace(series) && number.StartsWith(series, StringComparison.Ordinal) && number.Length > series.Length)
            return (series.Trim(), number[series.Length..].TrimStart('-', '/', ' ', '.', '_'));
        var end = number.Length;
        var start = end;
        while (start > 0 && char.IsAsciiDigit(number[start - 1]))
            start--;
        if (start == end)
            return ("0", number.Length == 0 ? "0" : number);
        var prefix = number[..start].TrimEnd('-', '/', ' ', '.', '_');
        return (prefix.Length == 0 ? "0" : prefix, number[start..]);
    }

    // The invoice's discounts come as one allowance per VAT group, so each is shared over the lines of its group.
    private static Dictionary<int, decimal> Discounts(EInvoiceDocument document)
    {
        var shares = new Dictionary<int, decimal>();
        foreach (var allowance in document.AllowancesCharges.Where(a => !a.IsCharge && a.Amount > 0))
        {
            var group = document.Lines.Select((l, i) => (Line: l, Index: i))
                .Where(x => x.Line.VatCategory == (allowance.VatCategory ?? x.Line.VatCategory) && x.Line.VatRate == (allowance.VatRate ?? x.Line.VatRate) && x.Line.NetAmount > 0)
                .ToList();
            if (group.Count == 0)
                continue;
            var parts = EInvoiceCalculator.Split(allowance.Amount, group.Select(x => x.Line.NetAmount).ToList());
            for (var i = 0; i < group.Count; i++)
                shares[group[i].Index] = shares.GetValueOrDefault(group[i].Index) + parts[i];
        }
        return shares;
    }

    // Each VAT group's tax is shared over its lines, so the lines add up to the VAT the invoice shows.
    private static void SpreadVat(EInvoiceDocument document, List<GreekLine> lines)
    {
        foreach (var group in lines.GroupBy(l => (l.EnCategory, l.Percent)))
        {
            var members = group.ToList();
            var breakdown = document.VatBreakdown.FirstOrDefault(b => b.Category == group.Key.EnCategory && b.Rate == (group.Key.Percent ?? 0m));
            if (breakdown != null && breakdown.TaxableAmount == members.Sum(l => l.Net))
            {
                var parts = EInvoiceCalculator.Split(breakdown.TaxAmount, members.Select(l => l.Net).ToList());
                for (var i = 0; i < members.Count; i++)
                    members[i].Vat = Math.Max(0m, parts[i]);
            }
            else
            {
                foreach (var line in members)
                    line.Vat = EInvoiceCalculator.VatOn(line.Net, line.Percent);
            }
        }
    }

    private static (int Category, int? Exemption) Vat(CompanyData data, string? taxCodeId, string enCategory, decimal? rate, DateTime date)
    {
        var block = TaxCodeEInvoices.For(data, taxCodeId, date);
        var category = block?.MyDataVatCategory is { } stored and >= 1 and <= 10 and not 8 ? stored
            : enCategory == EInvoiceVatCategories.Standard && rate > 0 ? GreekCodes.VatCategoryFor(rate) : 7;
        var exemption = category == 7 ? block?.MyDataExemption ?? GreekCodes.ExemptionFor(enCategory) : null;
        return (category, exemption);
    }
}
