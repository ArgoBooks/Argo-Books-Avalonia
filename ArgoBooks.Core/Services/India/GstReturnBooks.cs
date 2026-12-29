using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.India;

/// <summary>How a return's amount reads on the GST Returns page.</summary>
public enum GstAmountKind
{
    None,

    /// <summary>The tax on the sales it reports, such as ₹2,16,050 on sales.</summary>
    OnSales,

    /// <summary>The tax to pay in cash with it, or paid once it is filed.</summary>
    ToPay,

    /// <summary>The credit GSTR-2B offers.</summary>
    Offered
}

/// <summary>One figure of a return: a total such as the IGST on sales, or one document on it.</summary>
/// <param name="Key">Names the figure the same way each time the return is worked out, such as sales.igst or doc:REV-012.</param>
/// <param name="Label">What the figure is, in English, or a document's number.</param>
public sealed record GstReturnLine(string Key, string Label, decimal Amount)
{
    /// <summary>For a document, its value before tax.</summary>
    public decimal? Taxable { get; init; }

    public bool IsDocument { get; init; }
}

/// <summary>A GST return worked out from the books: its figures, the amount the page shows, and whether it has anything to report.</summary>
public sealed record GstReturnFigures
{
    public IReadOnlyList<GstReturnLine> Lines { get; init; } = [];

    public decimal? Amount { get; init; }

    public GstAmountKind AmountKind { get; init; }

    /// <summary>True when the period has nothing the return reports, so it can be filed as a nil return.</summary>
    public bool IsNil { get; init; }

    /// <summary>What has to be fixed in the books before it can be filed, such as an amount still waiting for its exchange rate.</summary>
    public IReadOnlyList<DueText> Problems { get; init; } = [];

    /// <summary>The input tax credit the period has to claim, for GSTR-3B.</summary>
    public decimal? Credit { get; init; }

    /// <summary>For GSTR-2B: null until it is imported, false while documents are still to check, true once each one is matched.</summary>
    public bool? Matched { get; init; }

    /// <summary>For GSTR-2B: the documents still to check, or null until it is imported.</summary>
    public int? ToCheck { get; init; }
}

/// <summary>Which return of which registration and period to work out.</summary>
public sealed record GstReturnQuery(CompanyData Data, TaxRegistration Registration, ScheduledReturn Return, SalesTaxRulesService Rules)
{
    public SalesTaxPeriods.Period Period => new(Return.PeriodStart, Return.PeriodEnd, Return.Due);
}

/// <summary>Tax split by GST's heads: IGST, CGST and SGST or UTGST.</summary>
public readonly record struct GstHeads(decimal Igst, decimal Cgst, decimal Sgst)
{
    public decimal Total => Igst + Cgst + Sgst;

    public static GstHeads operator +(GstHeads a, GstHeads b) => new(a.Igst + b.Igst, a.Cgst + b.Cgst, a.Sgst + b.Sgst);

    public static GstHeads operator -(GstHeads a, GstHeads b) => new(a.Igst - b.Igst, a.Cgst - b.Cgst, a.Sgst - b.Sgst);
}

/// <summary>What a GSTR-3B pays: the tax each head owes after credit, the credit used, and the credit left for later months.</summary>
public sealed record GstSettlement(GstHeads Cash, GstHeads CreditUsed, GstHeads CreditLeft)
{
    /// <summary>Sets credit against tax in the order of section 49 and rule 88A: IGST credit pays IGST, CGST, then SGST; CGST and SGST credit pay their own head, then IGST.</summary>
    public static GstSettlement Settle(GstHeads owed, GstHeads credit)
    {
        decimal igst = Math.Max(0m, owed.Igst), cgst = Math.Max(0m, owed.Cgst), sgst = Math.Max(0m, owed.Sgst);
        decimal igstCredit = Math.Max(0m, credit.Igst), cgstCredit = Math.Max(0m, credit.Cgst), sgstCredit = Math.Max(0m, credit.Sgst);

        decimal Use(ref decimal tax, ref decimal from)
        {
            decimal used = Math.Min(tax, from);
            tax -= used;
            from -= used;
            return used;
        }

        decimal fromIgst = Use(ref igst, ref igstCredit) + Use(ref cgst, ref igstCredit) + Use(ref sgst, ref igstCredit);
        decimal fromCgst = Use(ref cgst, ref cgstCredit) + Use(ref igst, ref cgstCredit);
        decimal fromSgst = Use(ref sgst, ref sgstCredit) + Use(ref igst, ref sgstCredit);
        return new GstSettlement(new GstHeads(igst, cgst, sgst), new GstHeads(fromIgst, fromCgst, fromSgst),
            new GstHeads(igstCredit, cgstCredit, sgstCredit));
    }
}

/// <summary>Works out each GST return's figures from the books; a return's own builder, such as GSTR-1's with its tables, can register to take their place.</summary>
public sealed class GstReturnBooks
{
    public static GstReturnBooks Shared { get; } = new();

    private readonly Dictionary<string, Func<GstReturnQuery, GstReturnFigures?>> _builders;
    private readonly Dictionary<(string, string, DateTime, DateTime), GstReturnFigures>? _known;

    public GstReturnBooks() : this(new Dictionary<string, Func<GstReturnQuery, GstReturnFigures?>>(StringComparer.OrdinalIgnoreCase), false)
    {
    }

    private GstReturnBooks(Dictionary<string, Func<GstReturnQuery, GstReturnFigures?>> builders, bool remember)
    {
        _builders = builders;
        _known = remember ? [] : null;
    }

    /// <summary>Gives a return its own builder; one returning null leaves the figures worked out here.</summary>
    public void Register(string returnId, Func<GstReturnQuery, GstReturnFigures?> builder) => _builders[returnId] = builder;

    /// <summary>A copy with the same builders that works each return out once, for a screen that draws several lists from the same books.</summary>
    public GstReturnBooks Remembering() => new(_builders, true);

    public GstReturnFigures For(GstReturnQuery query)
    {
        var key = (query.Registration.Id, query.Return.Rule.Id, query.Return.PeriodStart, query.Return.PeriodEnd);
        if (_known != null && _known.TryGetValue(key, out var known))
        {
            return known;
        }

        var figures = (_builders.TryGetValue(query.Return.Rule.Id, out var builder) ? builder(query) : null) ?? Baseline(query);
        if (_known != null)
        {
            _known[key] = figures;
        }

        return figures;
    }

    /// <summary>The figures worked out here, without any registered builder.</summary>
    public static GstReturnFigures Baseline(GstReturnQuery query) => query.Return.Rule.Id switch
    {
        "gstr-1" => Sales(query, businessesOnly: false),
        "iff" => Sales(query, businessesOnly: true),
        "gstr-3b" => Summary(query),
        "pmt-06" => MonthlyPayment(query),
        "cmp-08" => Composition(query),
        "gstr-2b" => Gstr2bMatching.Figures(query),
        _ when query.Return.Rule.Kind == ReturnRule.KindStatement => new GstReturnFigures(),
        _ => Annual(query)
    };

    /// <summary>The registration's sales before tax between two dates, less credit notes and refunds, as its returns report them.</summary>
    public static decimal Turnover(CompanyData data, TaxRegistration reg, DateTime from, DateTime to, SalesTaxRulesService? rules = null)
    {
        var form = SalesTaxFormBooks.For(data, reg, new SalesTaxPeriods.Period(from.Date, to.Date, null), rules ?? SalesTaxRulesService.Shared);
        return Math.Round(form.Amounts.Where(a => a.Own && a.Kind != FormRecordKind.Purchase)
            .Sum(a => a.Kind == FormRecordKind.Sale ? a.BeforeTax : -a.BeforeTax), 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>The head a GST part belongs to, from its id in India's rules file, such as in-cgst-9.</summary>
    public static string? HeadOf(string partId, string name)
    {
        string id = partId.ToLowerInvariant();
        if (id.StartsWith("in-igst", StringComparison.Ordinal) || name == "IGST") return "igst";
        if (id.StartsWith("in-cgst", StringComparison.Ordinal) || name == "CGST") return "cgst";
        if (id.StartsWith("in-sgst", StringComparison.Ordinal) || id.StartsWith("in-utgst", StringComparison.Ordinal) || name.StartsWith("SGST", StringComparison.Ordinal)) return "sgst";
        return null;
    }

    private static GstHeads Heads(IEnumerable<PartAmounts> parts, Func<PartAmounts, decimal> amount)
    {
        decimal igst = 0m, cgst = 0m, sgst = 0m;
        foreach (PartAmounts part in parts)
        {
            switch (HeadOf(part.PartId, part.Name))
            {
                case "igst": igst += amount(part); break;
                case "cgst": cgst += amount(part); break;
                case "sgst": sgst += amount(part); break;
            }
        }

        return new GstHeads(igst, cgst, sgst);
    }

    private static IEnumerable<GstReturnLine> HeadLines(string prefix, string what, GstHeads heads)
    {
        yield return new GstReturnLine($"{prefix}.igst", $"IGST {what}", heads.Igst);
        yield return new GstReturnLine($"{prefix}.cgst", $"CGST {what}", heads.Cgst);
        yield return new GstReturnLine($"{prefix}.sgst", $"SGST {what}", heads.Sgst);
    }

    private static bool HasOutwardRecords(SalesTaxFormBooks form) =>
        form.Amounts.Any(a => a.Own && a.Kind != FormRecordKind.Purchase && (a.BeforeTax != 0 || a.Tax != 0))
        || form.Taxes.Any(t => t.Kind != FormRecordKind.Purchase && t.Tax != 0);

    private static IReadOnlyList<DueText> ProblemsOf(bool pending) =>
        pending ? [new DueText("Some amounts are waiting for an exchange rate.")] : [];

    private static GstReturnFigures Sales(GstReturnQuery query, bool businessesOnly)
    {
        var form = SalesTaxFormBooks.For(query.Data, query.Registration, query.Period, query.Rules);
        List<GstReturnLine> documents = Documents(query, form.Currency, out bool pending, businessesOnly);
        var problems = ProblemsOf(pending || form.Pending).ToList();
        decimal taxable = documents.Sum(d => d.Taxable ?? 0m);
        if (businessesOnly && query.Return.Rule.ValueLimit is { } limit && taxable > limit)
        {
            problems.Add(new DueText("Invoices to businesses come to more than {0}, so they go on the quarter's GSTR-1 instead.", MoneyFormat.Format(limit, "INR", "₹", 0)));
        }

        GstHeads tax = businessesOnly
            ? default
            : Heads(form.Returns.Parts, p => p.Collected - p.Refunded);
        List<GstReturnLine> lines = [new GstReturnLine("sales.taxable", "Sales before tax", taxable), .. businessesOnly ? [] : HeadLines("sales", "on sales", tax), .. documents];
        return new GstReturnFigures
        {
            Lines = lines,
            Amount = businessesOnly ? documents.Sum(d => d.Amount) : tax.Total,
            AmountKind = GstAmountKind.OnSales,
            IsNil = documents.Count == 0 && (businessesOnly || !HasOutwardRecords(form)),
            Problems = problems
        };
    }

    /// <summary>Each sale, refund and credit note in the period that carries the registration's tax, as a document line keyed by its record.</summary>
    private static List<GstReturnLine> Documents(GstReturnQuery query, string currency, out bool pending, bool businessesOnly)
    {
        var data = query.Data;
        var period = query.Period;
        var revenues = data.Revenues.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        var invoices = ProfitCalculator.BuildInvoiceLookup(data.Invoices);
        var customers = data.Customers.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First());
        var lines = new List<GstReturnLine>();
        pending = false;
        foreach (SalesTaxReturns.CountedSale sale in SalesTaxReturns.Sales(data, query.Registration, query.Rules))
        {
            if (sale.Date.Date < period.Start || sale.Date.Date > period.End)
            {
                continue;
            }

            List<RecordedTaxPart> parts = sale.Parts.Where(p => p.AgencyId == query.Registration.AgencyId).ToList();
            if (parts.Count == 0)
            {
                continue;
            }

            Revenue? revenue = sale.RevenueId is { } id ? revenues.GetValueOrDefault(id) : null;
            if (businessesOnly && (revenue?.CustomerId is not { } customerId || customers.GetValueOrDefault(customerId) is not { TaxNumber.Length: > 0 }))
            {
                continue;
            }

            if (sale.Unconverted)
            {
                pending = true;
                continue;
            }

            decimal? rate = sale.Home is { } home && string.Equals(home.To, currency, StringComparison.OrdinalIgnoreCase) ? home.Rate : null;
            decimal? Converted(decimal amount, decimal usdPerUnit) => rate is { } printed
                ? amount * printed
                : SalesTaxReturns.InCurrency(amount, sale.Currency, sale.WaitingForRate, usdPerUnit, sale.Date, currency);

            decimal? tax = Converted(parts.Sum(p => p.Amount), sale.TaxUsdPerUnit ?? sale.UsdPerUnit);
            // A sale with two rates has a CGST and an SGST part on the same value for each rate, so each rate's value counts once.
            decimal? taxable = Converted(parts.GroupBy(p => p.Percent).Sum(g => g.Max(p => p.Taxable)), sale.UsdPerUnit);
            if (tax == null || taxable == null)
            {
                pending = true;
                continue;
            }

            decimal sign = sale.IsRefund ? -1m : 1m;
            string key = sale.Refund is { } refund ? $"doc:{refund.Id}" : $"doc:{sale.RevenueId}";
            string label = sale.Refund is { } note
                ? (string.IsNullOrWhiteSpace(note.ReferenceNumber) ? note.Id : note.ReferenceNumber)
                : revenue?.InvoiceId is { } invoiceId && invoices.GetValueOrDefault(invoiceId) is { InvoiceNumber.Length: > 0 } invoice
                    ? invoice.InvoiceNumber
                    : string.IsNullOrWhiteSpace(revenue?.ReferenceNumber) ? sale.RevenueId ?? string.Empty : revenue.ReferenceNumber;
            lines.Add(new GstReturnLine(key, label, Round(sign * tax.Value)) { Taxable = Round(sign * taxable.Value), IsDocument = true });
        }

        // A sale counted in parts on cash basis shows as one document with its parts added.
        return lines.GroupBy(l => l.Key)
            .Select(g => g.Count() == 1 ? g.First() : g.First() with { Amount = g.Sum(l => l.Amount), Taxable = g.Sum(l => l.Taxable ?? 0m) })
            .ToList();
    }

    private static GstReturnFigures Summary(GstReturnQuery query)
    {
        var form = SalesTaxFormBooks.For(query.Data, query.Registration, query.Period, query.Rules);
        var parts = form.Returns.Parts;
        GstHeads owed = Heads(parts, p => p.Collected - p.Refunded);
        GstHeads credit = Heads(parts, p => p.ClaimedBack);
        GstHeads reverse = Heads(parts, p => p.ReverseCharge);
        GstSettlement settled = GstSettlement.Settle(owed, credit);
        decimal cash = settled.Cash.Total + reverse.Total;

        List<GstReturnLine> lines =
        [
            .. HeadLines("sales", "on sales", owed),
            .. HeadLines("reverse", "on reverse charge", reverse),
            .. HeadLines("credit", "credit", credit),
            new GstReturnLine("paid.credit", "Paid with credit", settled.CreditUsed.Total),
            new GstReturnLine("paid.cash", "Paid in cash", cash),
        ];

        // A quarter's GSTR-3B pays what its PMT-06 payments in the first two months didn't.
        decimal paidAhead = query.Return.Rule.Due.Frequency == Enums.SalesTaxFrequency.Quarterly
            ? GstFilings.Of(query.Data, query.Registration)
                .Where(f => f.ReturnId == "pmt-06" && f.PeriodStart >= query.Period.Start && f.PeriodEnd <= query.Period.End)
                .Sum(f => f.Amount ?? 0m)
            : 0m;
        if (paidAhead != 0)
        {
            lines.Add(new GstReturnLine("paid.pmt06", "Paid by PMT-06", paidAhead));
        }

        return new GstReturnFigures
        {
            Lines = lines,
            Amount = Math.Max(0m, Round(cash - paidAhead)),
            AmountKind = GstAmountKind.ToPay,
            Credit = credit.Total,
            IsNil = !HasOutwardRecords(form) && credit.Total == 0 && reverse.Total == 0 && !form.Amounts.Any(a => a.Kind == FormRecordKind.Purchase && (a.Claimed != 0 || a.ReverseCharge != 0)),
            Problems = ProblemsOf(form.Pending)
        };
    }

    private static GstReturnFigures MonthlyPayment(GstReturnQuery query)
    {
        var form = SalesTaxFormBooks.For(query.Data, query.Registration, query.Period, query.Rules);
        var parts = form.Returns.Parts;
        GstHeads owed = Heads(parts, p => p.Collected - p.Refunded);
        GstHeads reverse = Heads(parts, p => p.ReverseCharge);
        GstSettlement settled = GstSettlement.Settle(owed, Heads(parts, p => p.ClaimedBack));
        decimal cash = Round(settled.Cash.Total + reverse.Total);
        List<GstReturnLine> lines =
        [
            .. HeadLines("sales", "on sales", owed),
            .. HeadLines("reverse", "on reverse charge", reverse),
            new GstReturnLine("paid.credit", "Paid with credit", settled.CreditUsed.Total),
            new GstReturnLine("paid.cash", "Paid in cash", cash),
        ];

        // A month whose credit covers its tax needs no payment; otherwise a business on the portal's fixed sum pays a share of what its last GSTR-3B paid in cash.
        if (cash != 0 && query.Registration.India?.PaysSelfAssessed != true && FixedSum(query) is { } fixedSum)
        {
            cash = fixedSum;
            lines = [new GstReturnLine("paid.cash", "Paid in cash", cash)];
        }

        return new GstReturnFigures
        {
            Lines = lines,
            Amount = cash,
            AmountKind = GstAmountKind.ToPay,
            IsNil = cash == 0,
            Problems = ProblemsOf(form.Pending)
        };
    }

    /// <summary>The portal's fixed sum for a month of a quarter: 35% of the cash the quarter before's GSTR-3B paid, or all of it when that return was for one month; null until that return is marked filed, as the portal offers the sum only then.</summary>
    private static decimal? FixedSum(GstReturnQuery query)
    {
        DateTime quarterStart = SalesTaxPeriods.Containing(query.Period.Start, Enums.SalesTaxFrequency.Quarterly, 4).Start;
        GstFiledReturn? last = GstFilings.Of(query.Data, query.Registration)
            .Where(f => f.ReturnId == "gstr-3b" && f.PeriodEnd.Date == quarterStart.AddDays(-1))
            .MinBy(f => f.PeriodStart);
        if (last == null)
        {
            return null;
        }

        bool quarterly = last.PeriodStart.Date < new DateTime(last.PeriodEnd.Year, last.PeriodEnd.Month, 1);
        if ((quarterly ? query.Return.Rule.FixedSumPercent : query.Return.Rule.FixedSumPercentAfterMonthly) is not { } percent)
        {
            return null;
        }

        decimal paid = last.Lines.FirstOrDefault(l => l.Key == "paid.cash")?.Amount ?? last.Amount ?? 0m;
        return Math.Round(paid * percent / 100m, 0, MidpointRounding.AwayFromZero);
    }

    private static GstReturnFigures Composition(GstReturnQuery query)
    {
        var form = SalesTaxFormBooks.For(query.Data, query.Registration, query.Period, query.Rules);
        decimal levy = form.Returns.Scheme?.Remittance ?? 0m;
        decimal reverse = form.Returns.Parts.Sum(p => p.ReverseCharge);
        decimal turnover = form.Amounts.Where(a => a.Own && a.Kind != FormRecordKind.Purchase)
            .Sum(a => a.Kind == FormRecordKind.Sale ? a.BeforeTax : -a.BeforeTax);
        return new GstReturnFigures
        {
            Lines =
            [
                new GstReturnLine("sales.taxable", "Sales before tax", Round(turnover)),
                new GstReturnLine("sales.levy", "Composition tax on sales", levy),
                new GstReturnLine("reverse.total", "Tax on reverse charge", reverse),
                new GstReturnLine("paid.cash", "Paid in cash", Round(levy + reverse)),
            ],
            Amount = Round(levy + reverse),
            AmountKind = GstAmountKind.ToPay,
            IsNil = !HasOutwardRecords(form) && reverse == 0,
            Problems = ProblemsOf(form.Pending)
        };
    }

    private static GstReturnFigures Annual(GstReturnQuery query) => new()
    {
        Lines = [new GstReturnLine("year.turnover", "Sales before tax", Turnover(query.Data, query.Registration, query.Period.Start, query.Period.End, query.Rules))]
    };

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
