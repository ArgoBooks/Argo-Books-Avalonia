using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Works out GSTR-3B from the books: 3.1 and 3.2 from GSTR-1, reverse charge by its tax point, credit from the matched GSTR-2B or else the books, each purchase claimed once.</summary>
public static class Gstr3b
{
    public const string ReturnId = "gstr-3b";

    /// <summary>Starts the key of each line a filed GSTR-3B keeps for a purchase it claimed, such as itc:EXP-012.</summary>
    public const string ClaimPrefix = "itc:";

    /// <summary>Starts the key of each line a filed GSTR-3B keeps for a figure of its tables, such as form:outward.igst, so its window can show what was filed.</summary>
    public const string FormPrefix = "form:";

    /// <summary>The key of the line a filed GSTR-3B keeps for PMT-06 payments it didn't need, which the next one takes off its cash.</summary>
    public const string CashLeftKey = "left.cash";

    /// <summary>How long a supplier can wait to be paid before the credit on its invoice is taken back (section 16(2), rule 37).</summary>
    public const int UnpaidDays = 180;

    public static Gstr3bReturn Build(GstReturnQuery query)
    {
        var work = query.Work ?? new GstReturnWork();
        bool quarterly = query.Return.Rule.Due.Frequency == SalesTaxFrequency.Quarterly;
        return work.Gstr3bFor(query, quarterly, () => new Builder(query, work).Build());
    }

    public static GstReturnFigures Figures(GstReturnQuery query) => FiguresOf(Build(query));

    /// <summary>The figures the GST Returns page, the filing window and a filed copy keep: the tax by head, the credit, what is paid and how, and each purchase claimed.</summary>
    public static GstReturnFigures FiguresOf(Gstr3bReturn ret)
    {
        var settled = ret.Settlement;
        var lines = new List<GstReturnLine>
        {
            new GstReturnLine("sales.igst", "IGST on sales", ret.Owed.Igst),
            new GstReturnLine("sales.cgst", "CGST on sales", ret.Owed.Cgst),
            new GstReturnLine("sales.sgst", "SGST on sales", ret.Owed.Sgst),
            new GstReturnLine("reverse.igst", "IGST on reverse charge", ret.ReverseCharge.Tax.Igst),
            new GstReturnLine("reverse.cgst", "CGST on reverse charge", ret.ReverseCharge.Tax.Cgst),
            new GstReturnLine("reverse.sgst", "SGST on reverse charge", ret.ReverseCharge.Tax.Sgst),
            new GstReturnLine("credit.igst", "IGST credit", ret.NetCredit.Igst),
            new GstReturnLine("credit.cgst", "CGST credit", ret.NetCredit.Cgst),
            new GstReturnLine("credit.sgst", "SGST credit", ret.NetCredit.Sgst),
        };
        if (ret.OwedOnCredit.Total != 0)
        {
            lines.Add(new GstReturnLine("owed.igst", "IGST on credit taken back", ret.OwedOnCredit.Igst));
            lines.Add(new GstReturnLine("owed.cgst", "CGST on credit taken back", ret.OwedOnCredit.Cgst));
            lines.Add(new GstReturnLine("owed.sgst", "SGST on credit taken back", ret.OwedOnCredit.Sgst));
        }

        lines.Add(new GstReturnLine("paid.credit", "Paid with credit", Round(settled.CreditUsed.Total)));
        lines.Add(new GstReturnLine("paid.cash", "Paid in cash", Round(ret.CashTotal)));
        if (ret.PaidAhead != 0)
        {
            lines.Add(new GstReturnLine("paid.pmt06", "Paid by PMT-06", Round(ret.PaidAhead)));
        }

        if (Round(ret.PaidAhead - ret.CashTotal) > 0)
        {
            lines.Add(new GstReturnLine(CashLeftKey, "PMT-06 payments left for later returns", Round(ret.PaidAhead - ret.CashTotal)));
        }

        if (settled.CreditLeft.Total != 0)
        {
            lines.Add(new GstReturnLine("left.igst", "IGST credit left", Round(settled.CreditLeft.Igst)));
            lines.Add(new GstReturnLine("left.cgst", "CGST credit left", Round(settled.CreditLeft.Cgst)));
            lines.Add(new GstReturnLine("left.sgst", "SGST credit left", Round(settled.CreditLeft.Sgst)));
        }

        lines.AddRange(ret.Claims.Select(c => new GstReturnLine(ClaimPrefix + c.ExpenseId, c.Label, c.Amount)));
        lines.AddRange(FormLines(ret));
        return new GstReturnFigures
        {
            Lines = lines,
            Amount = ret.ToPay,
            AmountKind = GstAmountKind.ToPay,
            Credit = Round(ret.NetCredit.Total),
            IsNil = ret.IsNil,
            Problems = ret.Pending ? [new DueDates.DueText("Some amounts are waiting for an exchange rate.")] : []
        };
    }

    /// <summary>Each figure of the return's tables and payment, so a filed copy can give the return back as it was filed.</summary>
    private static IEnumerable<GstReturnLine> FormLines(Gstr3bReturn ret)
    {
        var cells = new List<GstReturnLine>();
        void Cell(string name, decimal amount) => cells.Add(new GstReturnLine(FormPrefix + name, name, amount));
        void Heads(string name, GstHeads heads)
        {
            Cell(name + ".igst", heads.Igst);
            Cell(name + ".cgst", heads.Cgst);
            Cell(name + ".sgst", heads.Sgst);
        }

        void Row(string name, Gstr3bRow row)
        {
            Cell(name + ".taxable", row.Taxable);
            Heads(name, row.Tax);
            Cell(name + ".cess", row.Cess);
        }

        void Places(string name, IReadOnlyList<Gstr3bPlaceRow> rows)
        {
            foreach (var row in rows)
            {
                Cell($"{name}.{row.Place.Code}.taxable", row.Taxable);
                Cell($"{name}.{row.Place.Code}.igst", row.Igst);
            }
        }

        Row("outward", ret.Outward);
        Row("zeroRated", ret.ZeroRated);
        Row("nilExempt", ret.NilExempt);
        Row("reverseCharge", ret.ReverseCharge);
        Row("nonGst", ret.NonGst);
        Places("toUnregistered", ret.ToUnregistered);
        Places("toComposition", ret.ToComposition);
        Places("toUin", ret.ToUin);
        Row("importGoods", ret.ImportGoods);
        Row("importServices", ret.ImportServices);
        Row("reverseChargeCredit", ret.ReverseChargeCredit);
        Row("fromIsd", ret.FromIsd);
        Row("otherCredit", ret.OtherCredit);
        Row("blocked", ret.Blocked);
        Row("otherReversed", ret.OtherReversed);
        Row("reclaimed", ret.Reclaimed);
        Row("ineligible", ret.Ineligible);
        Cell("exemptInterState", ret.ExemptInterState);
        Cell("exemptIntraState", ret.ExemptIntraState);
        Cell("nonGstInterState", ret.NonGstInterState);
        Cell("nonGstIntraState", ret.NonGstIntraState);
        Heads("owed", ret.Owed);
        Heads("owedOnCredit", ret.OwedOnCredit);
        Heads("openingCredit", ret.OpeningCredit);
        Heads("cash", ret.Settlement.Cash);
        Heads("creditUsed", ret.Settlement.CreditUsed);
        Heads("creditLeft", ret.Settlement.CreditLeft);
        Cell("paidAhead", ret.PaidAhead);
        Cell("fromGstr2b", ret.CreditFrom == Gstr3bCreditSource.Gstr2b ? 1m : 0m);
        Cell("notInBooks", ret.NotInBooks);
        Cell("claimedEarlier", ret.ClaimedEarlier);
        Cell("rejected", ret.Rejected);
        Cell("toCheck", ret.ToCheck);
        Cell("claimedLate", ret.ClaimedLate);
        Cell("pending", ret.Pending ? 1m : 0m);

        // A place of supply with nothing in it still names its row, and the GSTIN, the credit GSTR-2B offers and each difference are kept even at zero.
        var kept = cells.Where(c => c.Amount != 0 || c.Key.Split('.').Length == 3).ToList();
        kept.Insert(0, new GstReturnLine(FormPrefix + "gstin", ret.Gstin, 0m));
        if (ret.Offered is { } offered)
            kept.Add(new GstReturnLine(FormPrefix + "offered", "offered", offered));
        kept.AddRange(ret.Differences.Select((d, i) => new GstReturnLine($"{FormPrefix}difference.{i}", d.Number, d.Amount)));
        return kept;
    }

    /// <summary>The return as a filed copy gives it, without the records behind its lines, or null for a copy kept before its tables were recorded.</summary>
    public static Gstr3bReturn? AsFiled(GstFiledReturn filed)
    {
        var cells = filed.Lines.Where(l => l.Key.StartsWith(FormPrefix, StringComparison.Ordinal)).ToList();
        if (cells.Count == 0)
            return null;

        var amounts = cells.GroupBy(l => l.Key[FormPrefix.Length..]).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        decimal A(string name) => amounts.TryGetValue(name, out var line) ? line.Amount : 0m;
        GstHeads Heads(string name) => new(A(name + ".igst"), A(name + ".cgst"), A(name + ".sgst"));
        Gstr3bRow Row(string name) => new(A(name + ".taxable"), Heads(name), A(name + ".cess"), []);
        List<Gstr3bPlaceRow> Places(string name) => amounts.Keys.Select(k => k.Split('.'))
            .Where(p => p.Length == 3 && p[0] == name).Select(p => p[1]).Distinct(StringComparer.Ordinal)
            .Select(code => new Gstr3bPlaceRow(GstStates.ByCode(code) ?? new GstState(code, code, null), A($"{name}.{code}.taxable"), A($"{name}.{code}.igst")))
            .ToList();

        return new Gstr3bReturn
        {
            Gstin = amounts.TryGetValue("gstin", out var gstin) ? gstin.Label : string.Empty,
            PeriodStart = filed.PeriodStart,
            PeriodEnd = filed.PeriodEnd,
            Outward = Row("outward"),
            ZeroRated = Row("zeroRated"),
            NilExempt = Row("nilExempt"),
            ReverseCharge = Row("reverseCharge"),
            NonGst = Row("nonGst"),
            ToUnregistered = Places("toUnregistered"),
            ToComposition = Places("toComposition"),
            ToUin = Places("toUin"),
            ImportGoods = Row("importGoods"),
            ImportServices = Row("importServices"),
            ReverseChargeCredit = Row("reverseChargeCredit"),
            FromIsd = Row("fromIsd"),
            OtherCredit = Row("otherCredit"),
            Blocked = Row("blocked"),
            OtherReversed = Row("otherReversed"),
            Reclaimed = Row("reclaimed"),
            Ineligible = Row("ineligible"),
            ExemptInterState = A("exemptInterState"),
            ExemptIntraState = A("exemptIntraState"),
            NonGstInterState = A("nonGstInterState"),
            NonGstIntraState = A("nonGstIntraState"),
            CreditFrom = A("fromGstr2b") != 0 ? Gstr3bCreditSource.Gstr2b : Gstr3bCreditSource.Books,
            Offered = amounts.TryGetValue("offered", out var offered) ? offered.Amount : null,
            NotInBooks = (int)A("notInBooks"),
            Differences = cells.Where(l => l.Key.StartsWith(FormPrefix + "difference.", StringComparison.Ordinal))
                .Select(l => new Gstr3bDifference(l.Label, l.Amount)).ToList(),
            ClaimedEarlier = (int)A("claimedEarlier"),
            Rejected = (int)A("rejected"),
            ClaimedLate = A("claimedLate"),
            ToCheck = (int)A("toCheck"),
            Owed = Heads("owed"),
            OwedOnCredit = Heads("owedOnCredit"),
            OpeningCredit = Heads("openingCredit"),
            Settlement = new GstSettlement(Heads("cash"), Heads("creditUsed"), Heads("creditLeft")),
            PaidAhead = A("paidAhead"),
            Claims = filed.Lines.Where(l => l.Key.StartsWith(ClaimPrefix, StringComparison.Ordinal))
                .Select(l => new Gstr3bClaim(l.Key[ClaimPrefix.Length..], l.Label, l.Amount)).ToList(),
            Pending = A("pending") != 0
        };
    }

    /// <summary>The purchases whose credit a GSTR-3B before <paramref name="start"/> claimed: the filed copies' own record, or for a period not filed, what its GSTR-2B matched or else what its books claim.</summary>
    public static HashSet<string> ClaimedBefore(CompanyData data, TaxRegistration reg, DateTime start, bool quarterly) =>
        new(new GstReturnWork().ClaimsOf(data, reg, quarterly).Before(start), StringComparer.Ordinal);

    /// <summary>The purchases each GSTR-3B of one registration and frequency claimed, worked out period by period from the first, so a later GSTR-3B carries on from where an earlier one stopped.</summary>
    internal sealed class Claims
    {
        private sealed record Checkpoint(DateTime First, HashSet<string> Claimed, SalesTaxPeriods.Period Next);

        private readonly CompanyData _data;
        private readonly TaxRegistration _reg;
        private readonly Func<Gstr2bStatement, Gstr2bMatchResult> _matchOf;
        private readonly SalesTaxFrequency _frequency;
        private readonly int _yearStart;
        private readonly (DateTime From, DateTime Until)? _composition;
        private readonly List<GstFiledReturn> _filed;
        private readonly IReadOnlyList<Gstr2bStatement> _statements;
        private readonly DateTime? _firstCharged;
        private readonly List<Expense> _fromBooks;
        private readonly SortedList<DateTime, Checkpoint> _done = [];

        public Claims(CompanyData data, TaxRegistration reg, bool quarterly, Func<Gstr2bStatement, Gstr2bMatchResult> matchOf)
        {
            _data = data;
            _reg = reg;
            _matchOf = matchOf;
            _frequency = quarterly ? SalesTaxFrequency.Quarterly : SalesTaxFrequency.Monthly;
            _yearStart = reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 4;
            _composition = GstSchemes.CompositionSpan(reg);
            _filed = GstFilings.Of(data, reg).Where(f => f.ReturnId == ReturnId).ToList();
            _statements = Gstr2bMatching.Of(data, reg);
            var charged = data.Expenses.Where(e => ChargedParts(e, reg).Count > 0).ToList();
            _firstCharged = charged.Count > 0 ? charged.Min(e => e.Date.Date) : null;
            _fromBooks = charged.Where(e => !GstSchemes.CompositionOn(reg, e.Date)).ToList();
        }

        public IReadOnlySet<string> Before(DateTime start)
        {
            start = start.Date;
            var filed = _filed.Where(f => f.PeriodEnd.Date < start).ToList();
            var dates = _statements.Where(s => s.PeriodEnd.Date < start).Select(s => s.PeriodStart.Date)
                .Concat(filed.Select(f => f.PeriodStart.Date))
                .ToList();
            if (_firstCharged is { } charged && charged < start)
            {
                dates.Add(charged);
            }

            if (dates.Count == 0)
            {
                return new HashSet<string>(StringComparer.Ordinal);
            }

            var first = SalesTaxPeriods.Containing(dates.Min(), _frequency, _yearStart);
            if (_done.TryGetValue(start, out var known) && known.First == first.Start)
            {
                return known.Claimed;
            }

            // An earlier start's work still holds when no return filed since it reaches back into the periods it worked through.
            var from = _done.Where(d => d.Key < start && d.Value.First == first.Start
                    && filed.All(f => f.PeriodEnd.Date < d.Key || f.PeriodStart.Date >= d.Value.Next.Start))
                .Select(d => d.Value)
                .LastOrDefault();
            var claimed = from != null ? new HashSet<string>(from.Claimed, StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
            var period = from?.Next ?? first;
            for (; period.Start < start; period = SalesTaxPeriods.Containing(period.End.AddDays(1), _frequency, _yearStart))
            {
                // Copies filed at another frequency, such as months filed before a switch to quarterly returns, still say what their period claimed.
                var copies = filed.Where(f => f.PeriodStart.Date <= period.End && f.PeriodEnd.Date >= period.Start).OrderBy(f => f.PeriodStart).ToList();
                var (regularFrom, regularUntil) = RegularDays(_composition, period.Start, period.End);
                if (regularFrom <= regularUntil && Covers(copies, regularFrom, regularUntil))
                {
                    claimed.UnionWith(copies.SelectMany(c => c.Lines).Where(l => l.Key.StartsWith(ClaimPrefix, StringComparison.Ordinal))
                        .Select(l => l.Key[ClaimPrefix.Length..]).ToList());
                }
                else if (Gstr2bMatching.Find(_data, _reg, period.Start, period.End) is { } statement)
                {
                    var match = _matchOf(statement);
                    claimed.UnionWith(ClaimedFrom(match, claimed));
                    claimed.UnionWith(LateMatches(_data, _reg, period.Start, period.End, claimed, filed, match, _matchOf).Select(i => i.Purchase!.Expense.Id).ToList());
                }
                else
                {
                    var end = period.End;
                    claimed.UnionWith(_fromBooks.Where(e => !claimed.Contains(e.Id) && ClaimableFromBooks(e, end)).Select(e => e.Id).ToList());
                }
            }

            _done[start] = new Checkpoint(first.Start, claimed, period);
            return claimed;
        }
    }

    /// <summary>The days of a period on the regular scheme, as one stretch; empty, with the first after the last, when it was all on composition.</summary>
    private static (DateTime From, DateTime Until) RegularDays((DateTime From, DateTime Until)? composition, DateTime start, DateTime end)
    {
        if (composition is not { } span || span.Until < start || span.From > end)
        {
            return (start, end);
        }

        if (span.From > start)
        {
            return (start, span.From.AddDays(-1));
        }

        return span.Until >= end ? (end, start) : (span.Until.AddDays(1), end);
    }

    private static bool Covers(IReadOnlyList<GstFiledReturn> copies, DateTime start, DateTime end)
    {
        var day = start.Date;
        foreach (var copy in copies)
        {
            if (copy.PeriodStart.Date > day)
            {
                return false;
            }

            if (copy.PeriodEnd.Date >= day)
            {
                day = copy.PeriodEnd.Date.AddDays(1);
            }
        }

        return day > end.Date;
    }

    /// <summary>Whether a GSTR-3B for a period ending on <paramref name="periodEnd"/> can claim an expense's GST from the books: dated by then, not on a day under composition, which claims no credit, and before section 16(4)'s limit of 30 November after its financial year.</summary>
    private static bool ClaimableFromBooks(Expense expense, TaxRegistration reg, DateTime periodEnd) =>
        ClaimableFromBooks(expense, periodEnd) && !GstSchemes.CompositionOn(reg, expense.Date) && ChargedParts(expense, reg).Count > 0;

    private static bool ClaimableFromBooks(Expense expense, DateTime periodEnd) =>
        expense.Date.Date <= periodEnd.Date && periodEnd.Date < new DateTime(IndiaFinancialYear.StartOf(expense.Date).Year + 1, 11, 30);

    /// <summary>The documents earlier GSTR-2Bs listed whose month's GSTR-3B is filed without them, now matched to a purchase added since, which the GSTR-3B for <paramref name="start"/> to <paramref name="end"/> claims while section 16(4)'s limit allows.</summary>
    private static List<Gstr2bItem> LateMatches(CompanyData data, TaxRegistration reg, DateTime start, DateTime end, IReadOnlySet<string> claimed,
        IReadOnlyList<GstFiledReturn> filed, Gstr2bMatchResult current, Func<Gstr2bStatement, Gstr2bMatchResult> matchOf)
    {
        var inCurrent = current.Items.Where(i => i.Purchase != null).Select(i => i.Purchase!.Expense.Id).ToHashSet(StringComparer.Ordinal);
        DateTime oldest = IndiaFinancialYear.StartOf(end).AddYears(-1);
        var late = new List<Gstr2bItem>();
        var lateIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in Gstr2bMatching.Of(data, reg).Where(s => s.PeriodEnd.Date < start.Date && s.PeriodStart.Date >= oldest))
        {
            var copies = filed.Where(f => f.ReturnId == ReturnId && f.PeriodEnd.Date < start.Date
                && f.PeriodStart.Date <= statement.PeriodEnd && f.PeriodEnd.Date >= statement.PeriodStart).OrderBy(f => f.PeriodStart).ToList();
            if (!Covers(copies, statement.PeriodStart, statement.PeriodEnd))
            {
                continue;
            }

            foreach (var item in matchOf(statement).Items)
            {
                if (item is { Document: { ReverseCharge: false, IsCreditNote: false, CreditAvailable: true } document, Purchase: { } purchase }
                    && item.Choice != Gstr2bChoiceKind.RejectInIms && item.ClaimTotal > 0
                    && !claimed.Contains(purchase.Expense.Id) && !inCurrent.Contains(purchase.Expense.Id) && !lateIds.Contains(purchase.Expense.Id)
                    && end.Date < new DateTime(IndiaFinancialYear.StartOf(document.Date).Year + 1, 11, 30))
                {
                    late.Add(item);
                    lateIds.Add(purchase.Expense.Id);
                }
            }
        }

        return late;
    }

    /// <summary>The purchases a matched GSTR-2B claims credit on for the first time.</summary>
    private static IEnumerable<string> ClaimedFrom(Gstr2bMatchResult match, IReadOnlySet<string> before) =>
        match.Items.Where(i => i is { Document: { ReverseCharge: false, IsCreditNote: false }, Purchase: not null } && i.ClaimTotal > 0
                && !before.Contains(i.Purchase!.Expense.Id))
            .Select(i => i.Purchase!.Expense.Id);

    /// <summary>The GST a supplier charged on an expense, which its credit comes from.</summary>
    private static List<RecordedTaxPart> ChargedParts(Expense expense, TaxRegistration reg) =>
        expense.TaxParts.Where(p => !p.ReverseCharge && p.AgencyId == reg.AgencyId && p.Amount != 0).ToList();

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>A line being added up: its value, its tax by head and cess, and the records behind it.</summary>
    private sealed class Tally
    {
        private decimal _taxable, _igst, _cgst, _sgst, _cess;
        private readonly List<Gstr3bSource> _sources = [];

        public void Add(decimal taxable, GstHeads tax, decimal cess = 0m, Gstr3bSource? source = null)
        {
            _taxable += taxable;
            _igst += tax.Igst;
            _cgst += tax.Cgst;
            _sgst += tax.Sgst;
            _cess += cess;
            if (source != null)
            {
                _sources.Add(source with { Tax = tax, Cess = cess });
            }
        }

        public Gstr3bRow Row() => new(Round(_taxable), new GstHeads(Round(_igst), Round(_cgst), Round(_sgst)), Round(_cess), _sources);
    }

    private sealed class Builder
    {
        private readonly CompanyData _data;
        private readonly TaxRegistration _reg;
        private readonly SalesTaxRulesService _rules;
        private readonly DateTime _start, _end;
        private readonly bool _quarterly;
        private readonly string _currency;
        private readonly PurchaseTaxRule _rule;
        private readonly GstState? _home;
        private readonly GstReturnWork _work;
        private bool _pending;

        private readonly Tally _outward = new(), _zeroRated = new(), _nilExempt = new(), _reverse = new(), _nonGst = new();
        private readonly Tally _importGoods = new(), _importServices = new(), _reverseCredit = new(), _isd = new(), _other = new();
        private readonly Tally _blocked = new(), _otherReversed = new(), _reclaimed = new(), _ineligible = new();
        private readonly List<Gstr3bClaim> _claims = [];

        public Builder(GstReturnQuery query, GstReturnWork work)
        {
            _work = work;
            _data = query.Data;
            _reg = query.Registration;
            _rules = query.Rules;
            _start = query.Return.PeriodStart.Date;
            _end = query.Return.PeriodEnd.Date;
            _quarterly = query.Return.Rule.Due.Frequency == SalesTaxFrequency.Quarterly;
            _currency = SalesTaxRegistrations.CurrencyOf(_data, _reg, _rules);
            _rule = PurchaseTax.RuleFor(_data, _rules);
            _home = GstStates.ForGstin(_reg.Number) ?? ReverseChargePurchases.HomeState(_data);
        }

        private bool InPeriod(DateTime date) => date.Date >= _start && date.Date <= _end;

        public Gstr3bReturn Build()
        {
            var sales = Gstr1.Sales(_data, _reg, _start, _end, _rules, _work);
            var documents = sales.Documents.Concat(sales.InIff).ToList();
            AddSales(documents);
            AddReverseCharge();

            var claimedBefore = _work.ClaimsOf(_data, _reg, _quarterly).Before(_start);
            var statement = Gstr2bMatching.Find(_data, _reg, _start, _end);
            Gstr2bMatchResult? match = statement != null ? _work.MatchesOf(_data, _reg).Result(statement) : null;
            var (notInBooks, differences, claimedEarlier, rejected) = match != null
                ? AddGstr2b(match, claimedBefore)
                : (0, new List<Gstr3bDifference>(), 0, 0);
            decimal claimedLate = match != null ? AddLateGstr2b(match, claimedBefore) : 0m;
            if (match == null)
            {
                AddBooksCredit(claimedBefore);
            }

            AddUnpaidBills(claimedBefore);
            var (exemptInter, exemptIntra, nonGstInter, nonGstIntra) = Table5();

            var ret = new Gstr3bReturn
            {
                Gstin = IndianIds.Clean(_reg.Number),
                PeriodStart = _start,
                PeriodEnd = _end,
                Outward = _outward.Row(),
                ZeroRated = _zeroRated.Row(),
                NilExempt = _nilExempt.Row(),
                ReverseCharge = _reverse.Row(),
                NonGst = _nonGst.Row(),
                ToUnregistered = Places(documents.Where(d => InterStateSale(d) && !d.ToBusiness)),
                ToComposition = Places(documents.Where(d => InterStateSale(d) && d.ToBusiness
                    && d.CustomerId is { } id && _data.GetCustomer(id)?.India?.GstStatus == GstStatus.Composition)),
                ImportGoods = _importGoods.Row(),
                ImportServices = _importServices.Row(),
                ReverseChargeCredit = _reverseCredit.Row(),
                FromIsd = _isd.Row(),
                OtherCredit = _other.Row(),
                Blocked = _blocked.Row(),
                OtherReversed = _otherReversed.Row(),
                Reclaimed = _reclaimed.Row(),
                Ineligible = _ineligible.Row(),
                ExemptInterState = Round(exemptInter),
                ExemptIntraState = Round(exemptIntra),
                NonGstInterState = Round(nonGstInter),
                NonGstIntraState = Round(nonGstIntra),
                CreditFrom = match != null ? Gstr3bCreditSource.Gstr2b : Gstr3bCreditSource.Books,
                Offered = match != null ? Round(match.Offered) : null,
                NotInBooks = notInBooks,
                Differences = differences,
                ClaimedEarlier = claimedEarlier,
                Rejected = rejected,
                ClaimedLate = claimedLate,
                ToCheck = match?.ToCheck ?? 0,
                Claims = _claims,
                PaidAhead = (_quarterly ? PaidAhead() : 0m) + CashLeft(),
                OpeningCredit = OpeningCredit(),
            };

            var owed = _outward.Row().Tax + _zeroRated.Row().Tax;
            var net = ret.NetCredit;
            // Table 4C below zero is tax to pay, so a head that takes back more credit than it claims owes the difference.
            var owedOnCredit = new GstHeads(Math.Max(0m, -net.Igst), Math.Max(0m, -net.Cgst), Math.Max(0m, -net.Sgst));
            var credit = new GstHeads(Math.Max(0m, net.Igst), Math.Max(0m, net.Cgst), Math.Max(0m, net.Sgst)) + ret.OpeningCredit;
            return ret with
            {
                Owed = owed,
                OwedOnCredit = owedOnCredit,
                Settlement = GstSettlement.Settle(owed + owedOnCredit, credit),
                Pending = _pending || sales.Problems.Any(p => p.Kind == Gstr1ProblemKind.WaitingForRate)
            };
        }

        private static bool ZeroRatedSale(Gstr1Document d) =>
            d.Table is Gstr1Table.Exports or Gstr1Table.Sez || (d.IsNote && (d.ExportType != null || d.InvoiceType is "SEWP" or "SEWOP"));

        private static bool InterStateSale(Gstr1Document d) => d.InterState && d.Items.Count > 0 && !ZeroRatedSale(d) && !d.ReverseCharge;

        private void AddSales(IEnumerable<Gstr1Document> documents)
        {
            foreach (var d in documents)
            {
                if (d.Items.Count > 0)
                {
                    decimal cess = d.Items.Sum(i => i.Cess);
                    if (ZeroRatedSale(d))
                    {
                        _zeroRated.Add(d.Taxable, d.Tax, cess);
                    }
                    else
                    {
                        // A sale on reverse charge reports its value here, while the buyer pays its tax.
                        _outward.Add(d.Taxable, d.ReverseCharge ? default : d.Tax, d.ReverseCharge ? 0m : cess);
                    }
                }

                _nilExempt.Add(d.Untaxed.Nil + d.Untaxed.Exempt, default);
                _nonGst.Add(d.Untaxed.NonGst, default);
            }
        }

        private static List<Gstr3bPlaceRow> Places(IEnumerable<Gstr1Document> documents) =>
            documents.GroupBy(d => d.PlaceOfSupply.Code)
                .Select(g => new Gstr3bPlaceRow(g.First().PlaceOfSupply, Round(g.Sum(d => d.Taxable)), Round(g.Sum(d => d.Tax.Igst))))
                .Where(r => r.Taxable != 0 || r.Igst != 0)
                .OrderByDescending(r => r.Taxable)
                .ThenBy(r => r.Place.Code, StringComparer.Ordinal)
                .ToList();

        private Supplier? SupplierOf(Expense expense) => expense.SupplierId is { } id ? _data.GetSupplier(id) : null;

        private decimal Rupees(decimal amount, Expense expense, decimal usdPerUnit)
        {
            if (amount == 0)
            {
                return 0m;
            }

            if (SalesTaxReturns.InCurrency(amount, expense.OriginalCurrency, expense.IsPendingConversion, usdPerUnit, expense.Date, _currency) is { } shown)
            {
                return shown;
            }

            _pending = true;
            return 0m;
        }

        /// <summary>The parts' amounts in rupees by head, with any other part counted as cess.</summary>
        private (GstHeads Tax, decimal Cess) Heads(IEnumerable<RecordedTaxPart> parts, Func<RecordedTaxPart, decimal> amount)
        {
            decimal igst = 0m, cgst = 0m, sgst = 0m, cess = 0m;
            foreach (var part in parts)
            {
                switch (GstReturnBooks.HeadOf(part.PartId, part.Name))
                {
                    case "igst": igst += amount(part); break;
                    case "cgst": cgst += amount(part); break;
                    case "sgst": sgst += amount(part); break;
                    default: cess += amount(part); break;
                }
            }

            return (new GstHeads(igst, cgst, sgst), cess);
        }

        private Gstr3bSource SourceOf(Expense expense, Supplier? supplier, decimal taxable, string? number, Gstr3bSourceNote note = Gstr3bSourceNote.None) =>
            new(number ?? string.Empty, supplier?.Name ?? expense.Description, expense.Date.Date, taxable, default)
            {
                Gstin = supplier?.India?.Gstin,
                Description = supplier != null ? expense.Description : string.Empty,
                Note = note,
                ExpenseId = expense.Id
            };

        private static string? SupplierNumber(Expense expense) =>
            string.IsNullOrWhiteSpace(expense.Gst?.SupplierInvoiceNumber) ? null : expense.Gst.SupplierInvoiceNumber.Trim();

        /// <summary>3.1(d) and the credit on it, 4A(2) and (3): each reverse-charge purchase whose tax point falls in the period.</summary>
        private void AddReverseCharge()
        {
            foreach (var expense in _data.Expenses)
            {
                var parts = expense.TaxParts.Where(p => p.ReverseCharge && p.AgencyId == _reg.AgencyId).ToList();
                if (parts.Count == 0 || !InPeriod(ReverseChargePurchases.TaxPoint(_data, expense)))
                {
                    continue;
                }

                var supplier = SupplierOf(expense);
                decimal usdPerUnit = SalesTaxReturns.UsdPerUnit(expense);
                var (tax, cess) = Heads(parts, p => Rupees(p.Amount, expense, usdPerUnit));
                decimal taxable = Rupees(parts.Max(p => p.Taxable), expense, usdPerUnit);
                var source = SourceOf(expense, supplier, taxable, expense.Gst?.SelfInvoice?.Number ?? SupplierNumber(expense));
                _reverse.Add(taxable, tax, cess, source);
                if (!_rule.Claims(_reg.AgencyId, expense, reverseCharge: true))
                {
                    continue;
                }

                (ReverseChargePurchases.IsInIndia(supplier) ? _reverseCredit : _importServices).Add(0m, tax, cess, source);
                var (claimable, claimableCess) = Heads(parts, p => TaxPartMath.Claimed(Rupees(p.Amount, expense, usdPerUnit), p.ClaimableShare));
                if (claimable != tax || claimableCess != cess)
                {
                    _blocked.Add(0m, tax - claimable, cess - claimableCess, source with { Note = Gstr3bSourceNote.Blocked });
                }
            }
        }

        /// <summary>The share of each head's GST on a purchase that can be claimed, which is below 1 where section 17(5) blocks it.</summary>
        private GstHeads ClaimableShares(Expense expense)
        {
            var parts = ChargedParts(expense, _reg);
            if (!_rule.Claims(_reg.AgencyId, expense))
            {
                return default;
            }

            decimal Share(string head)
            {
                var inHead = parts.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) == head).ToList();
                decimal amount = inHead.Sum(p => p.Amount);
                return amount == 0 ? 1m : inHead.Sum(p => TaxPartMath.Claimed(p.Amount, p.ClaimableShare)) / amount;
            }

            return new GstHeads(Share("igst"), Share("cgst"), Share("sgst"));
        }

        private static GstHeads Times(GstHeads heads, GstHeads shares) => new(heads.Igst * shares.Igst, heads.Cgst * shares.Cgst, heads.Sgst * shares.Sgst);

        /// <summary>Puts each head's credit above zero in <paramref name="available"/> and any below zero, as credit taken away, in 4B(2).</summary>
        private void AddCredit(Tally available, GstHeads tax, decimal cess, Gstr3bSource source)
        {
            var plus = new GstHeads(Math.Max(0m, tax.Igst), Math.Max(0m, tax.Cgst), Math.Max(0m, tax.Sgst));
            var minus = plus - tax;
            if (plus.Total != 0 || cess > 0)
            {
                available.Add(0m, plus, Math.Max(0m, cess), source);
            }

            if (minus.Total != 0 || cess < 0)
            {
                _otherReversed.Add(0m, minus, Math.Max(0m, -cess), source.Note == Gstr3bSourceNote.None ? source with { Note = Gstr3bSourceNote.CreditNote } : source);
            }
        }

        /// <summary>Table 4 from the matched GSTR-2B: each document's credit at the lower of its figure and the books', less any purchase an earlier GSTR-3B claimed.</summary>
        private (int NotInBooks, List<Gstr3bDifference> Differences, int ClaimedEarlier, int Rejected) AddGstr2b(Gstr2bMatchResult match, IReadOnlySet<string> claimedBefore)
        {
            int notInBooks = 0, claimedEarlier = 0, rejected = 0;
            var differences = new List<Gstr3bDifference>();
            foreach (var item in match.Items)
            {
                // Reverse charge comes from the books by its tax point, as GSTR-2B lists only what registered suppliers report.
                if (item.Document is not { ReverseCharge: false } document)
                {
                    continue;
                }

                var source = new Gstr3bSource(document.Number, document.SupplierName, document.Date, document.Taxable, default)
                {
                    Gstin = document.SupplierGstin, ExpenseId = item.Purchase?.Expense.Id
                };
                if (!document.CreditAvailable)
                {
                    if (!document.IsCreditNote)
                    {
                        _ineligible.Add(0m, new GstHeads(document.Igst, document.Cgst, document.Sgst), document.Cess, source with { Note = Gstr3bSourceNote.NotAvailable });
                    }

                    continue;
                }

                if (item.Choice == Gstr2bChoiceKind.RejectInIms)
                {
                    rejected++;
                    continue;
                }

                if (item.Purchase is { } paired && item.ClaimTotal > 0 && !document.IsCreditNote && claimedBefore.Contains(paired.Expense.Id))
                {
                    claimedEarlier++;
                    continue;
                }

                if (item.Kind == Gstr2bMatchKind.MissingInBooks && !document.IsCreditNote)
                {
                    notInBooks++;
                    continue;
                }

                decimal left = Round(document.Tax - item.ClaimTotal);
                bool lower = item.Kind == Gstr2bMatchKind.PartlyMatched && !document.IsCreditNote && left > 0;
                if (lower)
                {
                    differences.Add(new Gstr3bDifference(document.Number, left));
                }

                if (item.Claim == default && item.ClaimCess == 0)
                {
                    continue;
                }

                var target = document.Kind switch
                {
                    Gstr2bDocumentKind.BillOfEntry => _importGoods,
                    Gstr2bDocumentKind.IsdInvoice or Gstr2bDocumentKind.IsdCreditNote => _isd,
                    _ => _other
                };
                AddCredit(target, item.Claim, item.ClaimCess, source with
                {
                    Note = lower ? Gstr3bSourceNote.BooksLower : document.IsCreditNote ? Gstr3bSourceNote.CreditNote : Gstr3bSourceNote.None
                });

                if (item.Purchase is { } purchase && item.ClaimTotal > 0 && !document.IsCreditNote)
                {
                    _claims.Add(new Gstr3bClaim(purchase.Expense.Id, $"{document.SupplierName} {document.Number}".Trim(), Round(item.ClaimTotal)));
                    var blocked = item.Claim - Times(item.Claim, ClaimableShares(purchase.Expense));
                    if (Round(blocked.Total) != 0)
                    {
                        _blocked.Add(0m, blocked, 0m, source with { Note = Gstr3bSourceNote.Blocked });
                    }
                }
            }

            return (notInBooks, differences, claimedEarlier, rejected);
        }

        /// <summary>Table 4 from documents earlier GSTR-2Bs listed while their purchases weren't in the books, claimed now the purchases are, at the lower of the two figures.</summary>
        private decimal AddLateGstr2b(Gstr2bMatchResult match, IReadOnlySet<string> claimedBefore)
        {
            decimal total = 0m;
            var filed = GstFilings.Of(_data, _reg).Where(f => f.ReturnId == ReturnId).ToList();
            foreach (var item in LateMatches(_data, _reg, _start, _end, claimedBefore, filed, match, _work.MatchesOf(_data, _reg).Result))
            {
                var document = item.Document!;
                var purchase = item.Purchase!;
                var source = new Gstr3bSource(document.Number, document.SupplierName, document.Date, document.Taxable, default)
                {
                    Gstin = document.SupplierGstin, ExpenseId = purchase.Expense.Id, Note = Gstr3bSourceNote.EarlierGstr2b
                };
                var target = document.Kind switch
                {
                    Gstr2bDocumentKind.BillOfEntry => _importGoods,
                    Gstr2bDocumentKind.IsdInvoice or Gstr2bDocumentKind.IsdCreditNote => _isd,
                    _ => _other
                };
                AddCredit(target, item.Claim, item.ClaimCess, source);
                _claims.Add(new Gstr3bClaim(purchase.Expense.Id, $"{document.SupplierName} {document.Number}".Trim(), Round(item.ClaimTotal)));
                total += item.ClaimTotal;
                var blocked = item.Claim - Times(item.Claim, ClaimableShares(purchase.Expense));
                if (Round(blocked.Total) != 0)
                {
                    _blocked.Add(0m, blocked, 0m, source with { Note = Gstr3bSourceNote.Blocked });
                }
            }

            return Round(total);
        }

        /// <summary>Table 4 from the books while the period's GSTR-2B isn't imported: the GST charged on each purchase dated by the period's end that no earlier GSTR-3B claimed, such as one entered after its own month was filed.</summary>
        private void AddBooksCredit(IReadOnlySet<string> claimedBefore)
        {
            foreach (var expense in _data.Expenses.Where(e => !claimedBefore.Contains(e.Id) && ClaimableFromBooks(e, _reg, _end)))
            {
                var parts = ChargedParts(expense, _reg);
                if (parts.Count == 0 || !_rule.Claims(_reg.AgencyId, expense))
                {
                    continue;
                }

                var supplier = SupplierOf(expense);
                decimal usdPerUnit = SalesTaxReturns.TaxUsdPerUnit(expense);
                var (tax, cess) = Heads(parts, p => Rupees(p.Amount, expense, usdPerUnit));
                decimal taxable = Rupees(parts.Where(p => GstReturnBooks.HeadOf(p.PartId, p.Name) != null).GroupBy(p => p.Percent).Sum(g => g.Max(p => p.Taxable)),
                    expense, SalesTaxReturns.UsdPerUnit(expense));
                var source = SourceOf(expense, supplier, taxable, SupplierNumber(expense));
                AddCredit(ReverseChargePurchases.IsInIndia(supplier) ? _other : _importGoods, tax, cess, source);
                var (claimable, claimableCess) = Heads(parts, p => TaxPartMath.Claimed(Rupees(p.Amount, expense, usdPerUnit), p.ClaimableShare));
                if (claimable != tax || claimableCess != cess)
                {
                    _blocked.Add(0m, tax - claimable, cess - claimableCess, source with { Note = Gstr3bSourceNote.Blocked });
                }

                if (tax.Total + cess > 0)
                {
                    _claims.Add(new Gstr3bClaim(expense.Id, $"{supplier?.Name ?? expense.Description} {SupplierNumber(expense)}".Trim(), Round(tax.Total + cess)));
                }
            }
        }

        /// <summary>4B(2) and 4D(1): credit on a bill still unpaid 180 days after its date is taken back, and claimed again in the period it is paid.</summary>
        private void AddUnpaidBills(IReadOnlySet<string> claimedBefore)
        {
            foreach (var expense in _data.Expenses.Where(e => e.IsBill && claimedBefore.Contains(e.Id)))
            {
                var parts = ChargedParts(expense, _reg);
                if (parts.Count == 0)
                {
                    continue;
                }

                DateTime limit = expense.Date.Date.AddDays(UnpaidDays);
                bool reversedNow = InPeriod(limit) && (expense.PaidDate is not { } paid || paid.Date > _end);
                bool paidNow = expense.PaidDate is { } paidOn && InPeriod(paidOn) && paidOn.Date > limit && limit < _start;
                if (!reversedNow && !paidNow)
                {
                    continue;
                }

                var supplier = SupplierOf(expense);
                decimal usdPerUnit = SalesTaxReturns.TaxUsdPerUnit(expense);
                var (claimable, cess) = Heads(parts, p => TaxPartMath.Claimed(Rupees(p.Amount, expense, usdPerUnit), p.ClaimableShare));
                var source = SourceOf(expense, supplier, 0m, SupplierNumber(expense));
                if (reversedNow)
                {
                    _otherReversed.Add(0m, claimable, cess, source with { Note = Gstr3bSourceNote.Unpaid180Days });
                }
                else
                {
                    _other.Add(0m, claimable, cess, source with { Note = Gstr3bSourceNote.PaidAfterReversal });
                    _reclaimed.Add(0m, claimable, cess, source with { Note = Gstr3bSourceNote.PaidAfterReversal });
                }
            }
        }

        /// <summary>Table 5: exempt and nil-rated purchases and purchases from composition dealers, and purchases outside GST, split by whether the supplier is in another state.</summary>
        private (decimal ExemptInter, decimal ExemptIntra, decimal NonGstInter, decimal NonGstIntra) Table5()
        {
            decimal exemptInter = 0m, exemptIntra = 0m, nonGstInter = 0m, nonGstIntra = 0m;
            var catalog = new TaxCodeCatalog(_data, _rules);
            foreach (var expense in _data.Expenses.Where(e => InPeriod(e.Date)))
            {
                if (expense.TaxParts.Any(p => p.AgencyId == _reg.AgencyId && p.Amount != 0))
                {
                    continue;
                }

                var supplier = SupplierOf(expense);
                var treatment = catalog.Resolve(expense.TaxCodeId, expense.Date)?.Treatment;
                bool fromComposition = supplier?.India?.GstStatus == GstStatus.Composition;
                bool exempt = fromComposition || treatment is TaxTreatment.Exempt;
                bool nonGst = !exempt && expense.TaxCodeId is "IN:fuel" or "IN:alcohol";
                if (!exempt && !nonGst)
                {
                    continue;
                }

                decimal value = Rupees(expense.Total - expense.TaxAmount, expense, SalesTaxReturns.UsdPerUnit(expense));
                var state = GstStates.ForGstin(supplier?.India?.Gstin) ?? GstStates.ForRegion(supplier?.Address.State) ?? GstStates.ForRegion(expense.SupplyPlace?.Region);
                bool inter = state != null && _home != null && state.Code != _home.Code;
                if (exempt)
                {
                    if (inter) exemptInter += value; else exemptIntra += value;
                }
                else
                {
                    if (inter) nonGstInter += value; else nonGstIntra += value;
                }
            }

            return (exemptInter, exemptIntra, nonGstInter, nonGstIntra);
        }

        /// <summary>What the quarter's PMT-06 payments deposited: each filed PMT-06's payment, or its filed amount when it has none.</summary>
        private decimal PaidAhead() =>
            GstFilings.Of(_data, _reg)
                .Where(f => f.ReturnId == "pmt-06" && f.PeriodStart.Date >= _start && f.PeriodEnd.Date <= _end)
                .Sum(f => (f.SalesTaxFilingId is { } id ? _data.SalesTaxFilings.FirstOrDefault(s => s.Id == id)?.Amount : null) ?? f.Amount ?? 0m);

        /// <summary>The PMT-06 payments the latest GSTR-3B filed before the period didn't need, which stay in the cash ledger for this one (GSTN QRMP advisory, FAQ 24).</summary>
        private decimal CashLeft() =>
            GstFilings.Of(_data, _reg).Where(f => f.ReturnId == ReturnId && f.PeriodEnd.Date < _start).MaxBy(f => f.PeriodEnd)?
                .Lines.FirstOrDefault(l => l.Key == CashLeftKey)?.Amount ?? 0m;

        /// <summary>The credit the latest GSTR-3B filed before the period left unused.</summary>
        private GstHeads OpeningCredit()
        {
            var last = GstFilings.Of(_data, _reg).Where(f => f.ReturnId == ReturnId && f.PeriodEnd.Date < _start).MaxBy(f => f.PeriodEnd);
            decimal Left(string head) => last?.Lines.FirstOrDefault(l => l.Key == "left." + head)?.Amount ?? 0m;
            return new GstHeads(Left("igst"), Left("cgst"), Left("sgst"));
        }
    }
}
