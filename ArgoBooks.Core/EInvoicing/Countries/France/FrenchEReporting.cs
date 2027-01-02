using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.EInvoicing.French;

/// <summary>One period of e-reporting: the days it covers, the first day it can go out and the last day it may.</summary>
public sealed record FrenchReportPeriod(FrenchReportKind Kind, DateOnly From, DateOnly To, DateOnly Opens, DateOnly Due)
{
    public bool Contains(DateOnly day) => day >= From && day <= To;
}

/// <summary>The e-reporting calendar of BOI-TVA-DECLA-20-30-50-30, which the business's VAT regime sets.</summary>
public static class FrenchReportCalendar
{
    public static FrenchReportPeriod For(FrenchVatRegime regime, FrenchReportKind kind, DateOnly day)
    {
        var monthStart = new DateOnly(day.Year, day.Month, 1);
        var monthEnd = monthStart.AddMonths(1).AddDays(-1);
        switch (regime)
        {
            case FrenchVatRegime.MonthlyReal when kind == FrenchReportKind.Transactions:
                var (from, to) = day.Day switch
                {
                    <= 10 => (monthStart, monthStart.AddDays(9)),
                    <= 20 => (monthStart.AddDays(10), monthStart.AddDays(19)),
                    _ => (monthStart.AddDays(20), monthEnd)
                };
                // The middle ten days are due on the 30th, which February doesn't have.
                var due = day.Day switch
                {
                    <= 10 => monthStart.AddDays(19),
                    <= 20 => monthEnd.Day >= 30 ? monthStart.AddDays(29) : monthEnd,
                    _ => monthStart.AddMonths(1).AddDays(9)
                };
                return new FrenchReportPeriod(kind, from, to, to.AddDays(1), due);
            case FrenchVatRegime.Franchise:
                var first = new DateOnly(day.Year, day.Month % 2 == 1 ? day.Month : day.Month - 1, 1);
                var last = first.AddMonths(2).AddDays(-1);
                var next = last.AddDays(1);
                return new FrenchReportPeriod(kind, first, last, new DateOnly(next.Year, next.Month, 25), next.AddMonths(1).AddDays(-1));
            default:
                return new FrenchReportPeriod(kind, monthStart, monthEnd, monthEnd.AddDays(1), monthEnd.AddDays(10));
        }
    }

    /// <summary>Every period of one kind that overlaps the days given, oldest first.</summary>
    public static IReadOnlyList<FrenchReportPeriod> Between(FrenchVatRegime regime, FrenchReportKind kind, DateOnly from, DateOnly to)
    {
        var periods = new List<FrenchReportPeriod>();
        for (var day = from; day <= to;)
        {
            var period = For(regime, kind, day);
            periods.Add(period);
            day = period.To.AddDays(1);
        }
        return periods;
    }
}

/// <summary>The e-reporting category a sale is summed under: TLB1 goods, TPS1 services, TNT1 not taxable in France, TMA1 margin scheme.</summary>
public static class FrenchReportCategories
{
    public const string Goods = "TLB1";
    public const string Services = "TPS1";
    public const string NotTaxable = "TNT1";
    public const string Margin = "TMA1";
}

/// <summary>One day's sales to households at one category and VAT rate, as flux 10.3 sums them.</summary>
public sealed record FrenchDayTotal(DateOnly Day, string Category, decimal Rate, decimal Net, decimal Vat, int Count);

/// <summary>One invoice to a business outside France, reported whole in flux 10.1.</summary>
public sealed record FrenchForeignInvoice(string InvoiceId, string Number, DateOnly Date, string Customer, string CountryCode, string? VatId,
    string Category, decimal Net, decimal Vat);

/// <summary>Money received for services whose VAT falls due on payment: per day for households (10.4), per invoice for foreign businesses (10.2).</summary>
public sealed record FrenchPaymentLine(DateOnly Day, string? InvoiceNumber, DateOnly? InvoiceDate, string? Customer, decimal Rate, decimal Amount, int Count);

public sealed class FrenchTransactionReport
{
    public required FrenchReportPeriod Period { get; init; }
    public List<FrenchDayTotal> Households { get; } = [];
    public List<FrenchForeignInvoice> Foreign { get; } = [];
}

public sealed class FrenchPaymentReport
{
    public required FrenchReportPeriod Period { get; init; }
    public List<FrenchPaymentLine> Households { get; } = [];
    public List<FrenchPaymentLine> Foreign { get; } = [];
}

/// <summary>Builds what a period of e-reporting holds from the company's invoices and payments; invoices between French businesses are left to their platforms.</summary>
public static class FrenchEReporting
{
    public static FrenchTransactionReport Transactions(CompanyData data, FrenchReportPeriod period)
    {
        var report = new FrenchTransactionReport { Period = period };
        var days = new Dictionary<(DateOnly, string, decimal), (decimal Net, decimal Vat, int Count)>();
        foreach (var (invoice, document) in Documents(data).Where(x => period.Contains(x.Document.IssueDate)))
        {
            if (document.Buyer.IsConsumer)
            {
                foreach (var group in document.Lines.GroupBy(l => (Category: CategoryOf(l), Rate: l.VatRate ?? 0m)))
                {
                    var net = group.Sum(l => l.NetAmount);
                    var key = (document.IssueDate, group.Key.Category, group.Key.Rate);
                    days.TryGetValue(key, out var sum);
                    days[key] = (sum.Net + net, sum.Vat + Vat(group.Key.Rate, net), sum.Count + 1);
                }
            }
            else if (FranceModule.BuyerCountry(document) != "FR")
            {
                var category = document.Country.France?.Category == FrenchOperationCategory.Goods ? FrenchReportCategories.Goods : FrenchReportCategories.Services;
                report.Foreign.Add(new FrenchForeignInvoice(invoice.Id, document.Number, document.IssueDate, document.Buyer.Name,
                    FranceModule.BuyerCountry(document), document.Buyer.VatId, category, document.Totals.TaxExclusive, document.Totals.TaxTotal));
            }
        }
        report.Households.AddRange(days.OrderBy(d => d.Key.Item1).ThenBy(d => d.Key.Item2).ThenBy(d => d.Key.Item3)
            .Select(d => new FrenchDayTotal(d.Key.Item1, d.Key.Item2, d.Key.Item3, d.Value.Net, d.Value.Vat, d.Value.Count)));
        return report;
    }

    public static FrenchPaymentReport Payments(CompanyData data, FrenchReportPeriod period)
    {
        var report = new FrenchPaymentReport { Period = period };
        var documents = Documents(data).ToDictionary(x => x.Invoice.Id, x => x.Document);
        var days = new Dictionary<(DateOnly, decimal), (decimal Amount, int Count)>();
        foreach (var payment in data.Payments.Where(p => !p.IsRefund && period.Contains(DateOnly.FromDateTime(p.Date))))
        {
            if (!documents.TryGetValue(payment.InvoiceId, out var document) || document.Country.France?.Category == FrenchOperationCategory.Goods)
                continue;
            var consumer = document.Buyer.IsConsumer;
            if (!consumer && FranceModule.BuyerCountry(document) == "FR")
                continue;
            var day = DateOnly.FromDateTime(payment.Date);
            foreach (var (rate, amount) in Shares(document, payment.Amount))
            {
                if (consumer)
                {
                    days.TryGetValue((day, rate), out var sum);
                    days[(day, rate)] = (sum.Amount + amount, sum.Count + 1);
                }
                else
                    report.Foreign.Add(new FrenchPaymentLine(day, document.Number, document.IssueDate, document.Buyer.Name, rate, amount, 1));
            }
        }
        report.Households.AddRange(days.OrderBy(d => d.Key.Item1).ThenBy(d => d.Key.Item2)
            .Select(d => new FrenchPaymentLine(d.Key.Item1, null, null, null, d.Key.Item2, d.Value.Amount, d.Value.Count)));
        return report;
    }

    /// <summary>A payment split over the invoice's VAT rates in proportion to what each rate makes up of the total, VAT included.</summary>
    public static IEnumerable<(decimal Rate, decimal Amount)> Shares(EInvoiceDocument document, decimal paid)
    {
        var rows = document.VatBreakdown.Select(v => (v.Rate, Gross: v.TaxableAmount + v.TaxAmount)).Where(r => r.Gross != 0).ToList();
        var total = rows.Sum(r => r.Gross);
        if (total == 0)
            yield break;
        var left = paid;
        for (var i = 0; i < rows.Count; i++)
        {
            var share = i == rows.Count - 1 ? left : Math.Round(paid * rows[i].Gross / total, 2, MidpointRounding.AwayFromZero);
            left -= share;
            yield return (rows[i].Rate, share);
        }
    }

    internal static IEnumerable<(Invoice Invoice, EInvoiceDocument Document)> Documents(CompanyData data)
    {
        var module = new FranceModule();
        foreach (var invoice in data.Invoices.Where(i => i.Status != Enums.InvoiceStatus.Draft && i.Status != Enums.InvoiceStatus.Cancelled))
        {
            var document = EInvoiceBuilder.FromInvoice(data, invoice);
            module.Prepare(data, document);
            yield return (invoice, document);
        }
    }

    private static string CategoryOf(EInvoiceLine line) =>
        line.VatCategory is "O" or "G" or "K" or "AE" ? FrenchReportCategories.NotTaxable
        : line.IsService == false ? FrenchReportCategories.Goods : FrenchReportCategories.Services;

    private static decimal Vat(decimal rate, decimal net) =>
        Math.Round(net * rate / 100m, 2, MidpointRounding.AwayFromZero);
}
