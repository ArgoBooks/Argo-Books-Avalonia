using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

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
    /// <summary>
    /// Household sales per day, category and rate, with credit notes and refunds taken off on the day they were made, and each
    /// invoice to a business abroad. Amounts come from each document's VAT breakdown, so invoice discounts, fees and shipping count.
    /// </summary>
    public static FrenchTransactionReport Transactions(CompanyData data, FrenchReportPeriod period)
    {
        var report = new FrenchTransactionReport { Period = period };
        var days = new Dictionary<(DateOnly, string, decimal), (decimal Net, decimal Vat, int Count)>();
        void Add(DateOnly day, IEnumerable<FrenchBase> bases, decimal sign)
        {
            foreach (var part in bases.GroupBy(b => (b.Category, b.Rate)))
            {
                var key = (day, part.Key.Category, part.Key.Rate);
                days.TryGetValue(key, out var sum);
                days[key] = (sum.Net + sign * part.Sum(b => b.Net), sum.Vat + sign * part.Sum(b => b.Vat), sum.Count + 1);
            }
        }

        var documents = Documents(data).ToList();
        foreach (var (invoice, document) in documents.Where(x => period.Contains(x.Document.IssueDate)))
        {
            if (document.Buyer.IsConsumer)
                Add(document.IssueDate, Bases(document), 1m);
            else if (FranceModule.BuyerCountry(document) != "FR")
            {
                var category = document.Country.France?.Category == FrenchOperationCategory.Goods ? FrenchReportCategories.Goods : FrenchReportCategories.Services;
                report.Foreign.Add(new FrenchForeignInvoice(invoice.Id, document.Number, document.IssueDate, document.Buyer.Name,
                    FranceModule.BuyerCountry(document), document.Buyer.VatId, category, document.Totals.TaxExclusive, document.Totals.TaxTotal));
            }
        }

        var households = documents.Where(x => x.Document.Buyer.IsConsumer).ToDictionary(x => x.Invoice.Id);
        foreach (var note in CorrectionNotes.All(data).Where(n => n is { Kind: DocumentKind.CreditNote, Status: CorrectionNoteStatus.Issued }
                     && period.Contains(DateOnly.FromDateTime(n.Date)) && households.ContainsKey(n.InvoiceId)))
            Add(DateOnly.FromDateTime(note.Date), Bases(EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.France, households[note.InvoiceId].Invoice, note)), -1m);

        // A refund or a return comes off the day's sales, less any deposit it gave back; a credit note's own payments count with the note.
        var fromNotes = CorrectionNotes.All(data).SelectMany(n => new[] { n.CreditPaymentId, n.RefundPaymentId }).OfType<string>().ToHashSet();
        foreach (var refund in data.Payments.Where(p => p is { IsRefund: true, Amount: < 0 } && !fromNotes.Contains(p.Id)
                     && period.Contains(DateOnly.FromDateTime(p.Date)) && households.ContainsKey(p.InvoiceId)))
            Add(DateOnly.FromDateTime(refund.Date), Portion(Bases(households[refund.InvoiceId].Document), -refund.Amount * refund.RevenueShare), -1m);

        report.Households.AddRange(days.OrderBy(d => d.Key.Item1).ThenBy(d => d.Key.Item2).ThenBy(d => d.Key.Item3)
            .Select(d => new FrenchDayTotal(d.Key.Item1, d.Key.Item2, d.Key.Item3, d.Value.Net, d.Value.Vat, d.Value.Count)));
        return report;
    }

    /// <summary>
    /// Money received, less money paid back, for services whose VAT falls due on payment, at the invoice's rates that carry French VAT.
    /// Under the débits option VAT is due on invoicing, so there is nothing to report.
    /// </summary>
    public static FrenchPaymentReport Payments(CompanyData data, FrenchReportPeriod period)
    {
        var report = new FrenchPaymentReport { Period = period };
        if (!FrenchReports.ReportsPayments(data.Settings.EInvoicing?.France))
            return report;
        var documents = Documents(data).ToDictionary(x => x.Invoice.Id, x => x.Document);
        var days = new Dictionary<(DateOnly, decimal), (decimal Amount, int Count)>();
        foreach (var payment in data.Payments.Where(p => FrenchCashing.MovesMoney(p) && period.Contains(DateOnly.FromDateTime(p.Date))))
        {
            if (!documents.TryGetValue(payment.InvoiceId, out var document) || document.Country.France?.Category == FrenchOperationCategory.Goods)
                continue;
            var consumer = document.Buyer.IsConsumer;
            if (!consumer && FranceModule.BuyerCountry(document) == "FR")
                continue;
            var day = DateOnly.FromDateTime(payment.Date);
            foreach (var (row, amount) in RowShares(document, payment.Amount).Where(s => s.Row.TaxAmount != 0))
            {
                if (consumer)
                {
                    days.TryGetValue((day, row.Rate), out var sum);
                    days[(day, row.Rate)] = (sum.Amount + amount, sum.Count + 1);
                }
                else
                    report.Foreign.Add(new FrenchPaymentLine(day, document.Number, document.IssueDate, document.Buyer.Name, row.Rate, amount, 1));
            }
        }
        report.Households.AddRange(days.OrderBy(d => d.Key.Item1).ThenBy(d => d.Key.Item2)
            .Select(d => new FrenchPaymentLine(d.Key.Item1, null, null, null, d.Key.Item2, d.Value.Amount, d.Value.Count)));
        return report;
    }

    /// <summary>A payment split over the invoice's VAT rates in proportion to what each rate makes up of the total, VAT included.</summary>
    public static IEnumerable<(decimal Rate, decimal Amount)> Shares(EInvoiceDocument document, decimal paid) =>
        RowShares(document, paid).Select(s => (s.Row.Rate, s.Amount));

    private static IEnumerable<(EInvoiceVatBreakdown Row, decimal Amount)> RowShares(EInvoiceDocument document, decimal paid)
    {
        var rows = document.VatBreakdown.Where(v => v.TaxableAmount + v.TaxAmount != 0).ToList();
        var total = rows.Sum(r => r.TaxableAmount + r.TaxAmount);
        if (total == 0)
            yield break;
        var left = paid;
        for (var i = 0; i < rows.Count; i++)
        {
            var share = i == rows.Count - 1 ? left : Math.Round(paid * (rows[i].TaxableAmount + rows[i].TaxAmount) / total, 2, MidpointRounding.AwayFromZero);
            left -= share;
            yield return (rows[i], share);
        }
    }

    /// <summary>
    /// A document's amount before VAT and its VAT at each e-reporting category and rate. Each VAT breakdown row is shared over the
    /// categories of the lines at its rate, so an invoice discount, a fee or shipping lands where the lines it applies to are.
    /// </summary>
    internal static IReadOnlyList<FrenchBase> Bases(EInvoiceDocument document)
    {
        var bases = new List<FrenchBase>();
        foreach (var row in document.VatBreakdown)
        {
            var parts = document.Lines.Where(l => l.VatCategory == row.Category && (l.VatRate ?? 0m) == row.Rate)
                .GroupBy(CategoryOf).Select(g => (Category: g.Key, Weight: g.Sum(l => l.NetAmount)))
                .Where(p => p.Weight != 0).OrderBy(p => p.Category, StringComparer.Ordinal).ToList();
            // A fee or shipping alone at a rate no line has goes with the invoice's kind of operation.
            if (parts.Sum(p => p.Weight) == 0)
                parts = [(CategoryOf(row.Category, document.Country.France?.Category == FrenchOperationCategory.Goods ? false : null), 1m)];
            var weight = parts.Sum(p => p.Weight);
            decimal net = row.TaxableAmount, vat = row.TaxAmount;
            for (var i = 0; i < parts.Count; i++)
            {
                var last = i == parts.Count - 1;
                var partNet = last ? net : Math.Round(row.TaxableAmount * parts[i].Weight / weight, 2, MidpointRounding.AwayFromZero);
                var partVat = last ? vat : Math.Round(row.TaxAmount * parts[i].Weight / weight, 2, MidpointRounding.AwayFromZero);
                net -= partNet;
                vat -= partVat;
                bases.Add(new FrenchBase(parts[i].Category, row.Rate, partNet, partVat));
            }
        }
        return bases;
    }

    // Part of a document, VAT included, shared over its bases in proportion to each one's amount with VAT, the last taking the rounding.
    private static IReadOnlyList<FrenchBase> Portion(IReadOnlyList<FrenchBase> bases, decimal gross)
    {
        var total = bases.Sum(b => b.Net + b.Vat);
        if (total == 0)
            return [];
        var portion = new List<FrenchBase>();
        var left = gross;
        for (var i = 0; i < bases.Count; i++)
        {
            var share = i == bases.Count - 1 ? left : Math.Round(gross * (bases[i].Net + bases[i].Vat) / total, 2, MidpointRounding.AwayFromZero);
            left -= share;
            var vat = bases[i].Net + bases[i].Vat == 0 ? 0m : Math.Round(share * bases[i].Vat / (bases[i].Net + bases[i].Vat), 2, MidpointRounding.AwayFromZero);
            portion.Add(bases[i] with { Net = share - vat, Vat = vat });
        }
        return portion;
    }

    /// <summary>Whether the invoice goes in e-reporting's sales: one to a household or to a business abroad.</summary>
    public static bool IsInSales(CompanyData data, Invoice invoice)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice);
        new FranceModule().Prepare(data, document);
        return document.Buyer.IsConsumer || FranceModule.BuyerCountry(document) != "FR";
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

    private static string CategoryOf(EInvoiceLine line) => CategoryOf(line.VatCategory, line.IsService);

    private static string CategoryOf(string vatCategory, bool? isService) =>
        vatCategory is "O" or "G" or "K" or "AE" ? FrenchReportCategories.NotTaxable
        : isService == false ? FrenchReportCategories.Goods : FrenchReportCategories.Services;
}

/// <summary>An amount before VAT and its VAT at one e-reporting category and rate.</summary>
internal sealed record FrenchBase(string Category, decimal Rate, decimal Net, decimal Vat);
