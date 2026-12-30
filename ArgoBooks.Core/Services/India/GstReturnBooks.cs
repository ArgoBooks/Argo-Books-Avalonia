using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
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

    /// <summary>For a GSTR-1 document, what it was reported as, so a later amendment can say what changed.</summary>
    public GstDocumentFacts? Facts { get; init; }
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

    /// <summary>What it shares with the other returns worked out from the same books at the same time, or null to work out everything itself.</summary>
    internal GstReturnWork? Work { get; init; }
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
    /// <summary>Sets credit against tax in the order of section 49 and rule 88A: IGST credit pays IGST, then CGST and SGST in whatever split leaves the least to pay in cash, and is used up before CGST and SGST credit pay their own head, then IGST.</summary>
    public static GstSettlement Settle(GstHeads owed, GstHeads credit)
    {
        decimal igst = Math.Max(0m, owed.Igst), cgst = Math.Max(0m, owed.Cgst), sgst = Math.Max(0m, owed.Sgst);
        decimal igstCredit = Math.Max(0m, credit.Igst), cgstCredit = Math.Max(0m, credit.Cgst), sgstCredit = Math.Max(0m, credit.Sgst);

        decimal Use(ref decimal tax, ref decimal from, decimal most = decimal.MaxValue)
        {
            decimal used = Math.Min(Math.Min(tax, from), most);
            tax -= used;
            from -= used;
            return used;
        }

        decimal fromIgst = Use(ref igst, ref igstCredit);
        // Rule 88A lets IGST credit pay CGST and SGST in any proportion, so it goes first to what their own credit can't cover.
        fromIgst += Use(ref cgst, ref igstCredit, Math.Max(0m, cgst - cgstCredit)) + Use(ref sgst, ref igstCredit, Math.Max(0m, sgst - sgstCredit));
        fromIgst += Use(ref cgst, ref igstCredit) + Use(ref sgst, ref igstCredit);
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
    private readonly GstReturnWork? _work;

    public GstReturnBooks() : this(new Dictionary<string, Func<GstReturnQuery, GstReturnFigures?>>(StringComparer.OrdinalIgnoreCase), false)
    {
    }

    private GstReturnBooks(Dictionary<string, Func<GstReturnQuery, GstReturnFigures?>> builders, bool remember)
    {
        _builders = builders;
        _known = remember ? [] : null;
        _work = remember ? new GstReturnWork() : null;
    }

    /// <summary>Gives a return its own builder; one returning null leaves the figures worked out here.</summary>
    public void Register(string returnId, Func<GstReturnQuery, GstReturnFigures?> builder) => _builders[returnId] = builder;

    /// <summary>A copy with the same builders that works each return out once, for a screen that draws several lists from the same books.</summary>
    public GstReturnBooks Remembering() => new(_builders, true);

    /// <summary>What the returns of one list share: these books' own while they remember, otherwise new for each list.</summary>
    internal GstReturnWork Work() => _work ?? new GstReturnWork();

    /// <summary>The query sharing what these books have already worked out, for a window that builds a return of a list it just showed.</summary>
    public GstReturnQuery Sharing(GstReturnQuery query) => query.Work == null ? query with { Work = Work() } : query;

    public GstReturnFigures For(GstReturnQuery query)
    {
        var key = (query.Registration.Id, query.Return.Rule.Id, query.Return.PeriodStart, query.Return.PeriodEnd);
        if (_known != null && _known.TryGetValue(key, out var known))
        {
            return known;
        }

        query = Sharing(query);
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
        Gstr1.ReturnId or Gstr1.IffId => Gstr1.Figures(query),
        Gstr3b.ReturnId => Gstr3b.Figures(query),
        "pmt-06" => MonthlyPayment(query),
        "cmp-08" => CompositionReturns.Cmp08Figures(query),
        "gstr-4" => CompositionReturns.Gstr4Figures(query),
        "gstr-2b" => Gstr2bMatching.Figures(query),
        Gstr9.ReturnId => Gstr9.Figures(query),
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

    internal static IReadOnlyList<DueText> ProblemsOf(bool pending) =>
        pending ? [new DueText("Some amounts are waiting for an exchange rate.")] : [];

    private static GstReturnFigures MonthlyPayment(GstReturnQuery query)
    {
        var form = SalesTaxFormBooks.For(query.Data, query.Registration, query.Period, query.Rules);
        var parts = form.Returns.Parts;
        GstHeads owed = Heads(parts, p => p.Collected - p.Refunded);
        GstHeads reverse = Heads(parts, p => p.ReverseCharge);
        var (ledgerCredit, ledgerCash) = LedgersBefore(query);
        GstSettlement settled = GstSettlement.Settle(owed, Heads(parts, p => p.ClaimedBack) + ledgerCredit);
        decimal needed = settled.Cash.Total + reverse.Total;
        decimal fromCashLedger = Round(Math.Min(ledgerCash, needed));
        decimal cash = Round(needed - fromCashLedger);
        List<GstReturnLine> lines =
        [
            .. HeadLines("sales", "on sales", owed),
            .. HeadLines("reverse", "on reverse charge", reverse),
            new GstReturnLine("paid.credit", "Paid with credit", Round(settled.CreditUsed.Total)),
        ];
        if (fromCashLedger != 0)
        {
            lines.Add(new GstReturnLine("paid.pmt06", "Paid by PMT-06", fromCashLedger));
        }

        lines.Add(new GstReturnLine("paid.cash", "Paid in cash", cash));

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

    /// <summary>The credit and cash in the ledgers as the month starts: what the last GSTR-3B filed before its quarter left, less what the quarter's earlier months need of it, as the QRMP advisory's FAQs 12 and 16 count them.</summary>
    private static (GstHeads Credit, decimal Cash) LedgersBefore(GstReturnQuery query)
    {
        DateTime quarterStart = SalesTaxPeriods.Containing(query.Period.Start, Enums.SalesTaxFrequency.Quarterly, 4).Start;
        GstFiledReturn? last = GstFilings.Of(query.Data, query.Registration)
            .Where(f => f.ReturnId == Gstr3b.ReturnId && f.PeriodEnd.Date < quarterStart)
            .MaxBy(f => f.PeriodEnd);
        decimal Left(string key) => last?.Lines.FirstOrDefault(l => l.Key == key)?.Amount ?? 0m;
        var credit = new GstHeads(Left("left.igst"), Left("left.cgst"), Left("left.sgst"));
        decimal cash = Left(Gstr3b.CashLeftKey);
        if (credit.Total == 0 && cash == 0)
        {
            return (credit, cash);
        }

        for (DateTime month = quarterStart; month < query.Period.Start.Date; month = month.AddMonths(1))
        {
            var parts = SalesTaxFormBooks.For(query.Data, query.Registration, new SalesTaxPeriods.Period(month, month.AddMonths(1).AddDays(-1), null), query.Rules)
                .Returns.Parts;
            GstSettlement earlier = GstSettlement.Settle(Heads(parts, p => p.Collected - p.Refunded), Heads(parts, p => p.ClaimedBack) + credit);
            credit = earlier.CreditLeft;
            cash -= Math.Min(cash, earlier.Cash.Total + Heads(parts, p => p.ReverseCharge).Total);
        }

        return (credit, cash);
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

    private static GstReturnFigures Annual(GstReturnQuery query) => new()
    {
        Lines = [new GstReturnLine("year.turnover", "Sales before tax", Turnover(query.Data, query.Registration, query.Period.Start, query.Period.End, query.Rules))]
    };

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
