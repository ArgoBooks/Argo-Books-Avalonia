using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Works out GSTR-9, the annual return, from the year's filed GSTR-1 and GSTR-3B copies and the books, row by row as notification 13/2025-CT lays out the form.</summary>
public static class Gstr9
{
    public const string ReturnId = "gstr-9";

    /// <summary>The reconciliation statement filed with GSTR-9 above its own turnover limit.</summary>
    public const string ReconciliationId = "gstr-9c";

    public static IReadOnlyList<string> SalesRows { get; } = ["4A", "4B", "4C", "4D", "4E", "4F", "4G", "4G1", "4H", "4I", "4J", "4K", "4L", "4M", "4N"];

    public static IReadOnlyList<string> UntaxedRows { get; } = ["5A", "5B", "5C", "5C1", "5D", "5E", "5F", "5G", "5H", "5I", "5J", "5K", "5L", "5M", "5N"];

    public static IReadOnlyList<string> CreditRows { get; } =
    [
        "6A", "6A1", "6A2", "6B:inputs", "6B:capital", "6B:services", "6C:inputs", "6C:capital", "6C:services", "6D:inputs", "6D:capital", "6D:services",
        "6E:inputs", "6E:capital", "6F", "6G", "6H", "6I", "6J", "6K", "6L", "6M", "6N", "6O"
    ];

    public static IReadOnlyList<string> ReversedRows { get; } = ["7A", "7A1", "7A2", "7B", "7C", "7D", "7E", "7F", "7G", "7H", "7I", "7J"];

    public static IReadOnlyList<string> OtherCreditRows { get; } = ["8A", "8B", "8C", "8D", "8E", "8F", "8G", "8H", "8H1", "8I", "8J", "8K"];

    /// <summary>Part V: the year's sales and credit that returns of the next year declared, and table 14, the tax on 10 and 11.</summary>
    public static IReadOnlyList<string> NextYearRows { get; } = ["10", "11", "12", "13", "14"];

    /// <summary>Rows the form marks (−). They are held below zero so the totals add up, and the form, the offline tool and the portal take them above zero and subtract them.</summary>
    public static IReadOnlySet<string> SubtractedRows { get; } = new HashSet<string>(StringComparer.Ordinal) { "4I", "4L", "5H", "5K", "11" };

    /// <summary>Rows the portal fills from GSTR-2B, which the books can't give.</summary>
    public static IReadOnlyList<string> PortalRows { get; } = ["8A", "8D"];

    /// <summary>Rows added up from other rows, which a filed copy doesn't keep.</summary>
    public static IReadOnlySet<string> TotalRows { get; } = new HashSet<string>(StringComparer.Ordinal)
        { "4H", "4M", "4N", "5G", "5L", "5M", "5N", "6A2", "6I", "6J", "6N", "6O", "7I", "7J", "8B", "8G", "8H", "8I", "8J", "8K", "14" };

    private static readonly string[] Heads = ["igst", "cgst", "sgst"];

    private static readonly List<string> Order = [.. SalesRows, .. UntaxedRows, .. CreditRows, .. ReversedRows, .. OtherCreditRows, .. NextYearRows];

    /// <summary>The last day a return of the next year can still report something of this one (CGST Act sections 16(4) and 37(3)).</summary>
    public static DateTime NextYearCut(DateTime yearEnd) => new(yearEnd.Year, 11, 30);

    public static Gstr9Return Build(GstReturnQuery query)
    {
        var work = query.Work ?? new GstReturnWork();
        return work.Gstr9For(query, () => new Builder(query, work).Build());
    }

    public static GstReturnFigures Figures(GstReturnQuery query) => FiguresOf(Build(query));

    /// <summary>The figures a filed copy keeps: each row as filed other than the totals, and table 9.</summary>
    public static GstReturnFigures FiguresOf(Gstr9Return ret)
    {
        var lines = new List<GstReturnLine>();
        foreach (var row in ret.Rows.Values.Where(r => !TotalRows.Contains(r.Id)).OrderBy(r => Order.IndexOf(r.Id)))
        {
            Line(lines, row.Id + ".taxable", row.Id + " value", row.Filed.Taxable);
            Line(lines, row.Id + ".igst", row.Id + " IGST", row.Filed.Tax.Igst);
            Line(lines, row.Id + ".cgst", row.Id + " CGST", row.Filed.Tax.Cgst);
            Line(lines, row.Id + ".sgst", row.Id + " SGST", row.Filed.Tax.Sgst);
        }

        foreach (var (head, paid) in PaymentsOf(ret.Paid))
        {
            string name = head.ToUpperInvariant();
            Line(lines, $"9.{head}.payable", $"{name} payable", paid.Payable);
            Line(lines, $"9.{head}.cash", $"{name} paid in cash", paid.Cash);
            Line(lines, $"9.{head}.from-igst", $"{name} paid with IGST credit", paid.FromIgst);
            Line(lines, $"9.{head}.from-cgst", $"{name} paid with CGST credit", paid.FromCgst);
            Line(lines, $"9.{head}.from-sgst", $"{name} paid with SGST credit", paid.FromSgst);
        }

        return new GstReturnFigures
        {
            Lines = lines,
            AmountKind = GstAmountKind.None,
            IsNil = ret.IsNil,
            Problems = ret.Pending ? [new DueText("Some amounts are waiting for an exchange rate.")] : []
        };
    }

    /// <summary>The return with what the filed GSTR-9 says in place of what the year's returns give, for a copy that kept its figures.</summary>
    public static Gstr9Return AsFiled(Gstr9Return ret, GstFiledReturn filed)
    {
        if (filed.Lines.Count == 0)
            return ret with { FiledOn = filed.FiledOn.Date };

        var rows = new Dictionary<string, Gstr9Amounts>(StringComparer.Ordinal);
        var paid = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var line in filed.Lines.Where(l => !l.Document))
        {
            int dot = line.Key.LastIndexOf('.');
            if (dot <= 0)
                continue;
            string id = line.Key[..dot], part = line.Key[(dot + 1)..];
            if (id.StartsWith("9.", StringComparison.Ordinal))
            {
                paid[line.Key] = line.Amount;
                continue;
            }

            var amount = part switch
            {
                "taxable" => new Gstr9Amounts(line.Amount, default),
                "igst" => new Gstr9Amounts(0m, new GstHeads(line.Amount, 0m, 0m)),
                "cgst" => new Gstr9Amounts(0m, new GstHeads(0m, line.Amount, 0m)),
                "sgst" => new Gstr9Amounts(0m, new GstHeads(0m, 0m, line.Amount)),
                _ => default
            };
            Add(rows, id, amount);
        }

        Totals(rows);
        Gstr9Payment Head(string head)
        {
            decimal Part(string part) => paid.GetValueOrDefault($"9.{head}.{part}");
            return new Gstr9Payment(Part("payable"), Part("cash"), Part("from-igst"), Part("from-cgst"), Part("from-sgst"));
        }

        var ids = rows.Keys.Union(ret.Rows.Keys, StringComparer.Ordinal);
        return ret with
        {
            Rows = ids.ToDictionary(id => id, id => new Gstr9Row(id, rows.GetValueOrDefault(id).Rounded(), ret.Row(id).Books), StringComparer.Ordinal),
            Paid = new Gstr9TaxPaid(Head("igst"), Head("cgst"), Head("sgst")),
            FiledOn = filed.FiledOn.Date
        };
    }

    /// <summary>Table 9 for a GSTR-3B: what each head owes, with credit spent in section 49's order as <see cref="GstSettlement.Settle"/> spends it, and reverse charge paid in cash.</summary>
    internal static Gstr9TaxPaid Pay(GstHeads owed, GstHeads credit, GstHeads reverse)
    {
        decimal[] tax = [Math.Max(0m, owed.Igst), Math.Max(0m, owed.Cgst), Math.Max(0m, owed.Sgst)];
        decimal[] payable = [.. tax];
        decimal[] left = [Math.Max(0m, credit.Igst), Math.Max(0m, credit.Cgst), Math.Max(0m, credit.Sgst)];
        decimal[] cash = [reverse.Igst, reverse.Cgst, reverse.Sgst];
        var used = new decimal[3, 3];
        foreach (var (head, from) in new[] { (0, 0), (1, 0), (2, 0), (1, 1), (0, 1), (2, 2), (0, 2) })
        {
            decimal amount = Math.Min(tax[head], left[from]);
            tax[head] -= amount;
            left[from] -= amount;
            used[head, from] += amount;
        }

        Gstr9Payment Head(int head) => new(payable[head] + cash[head], tax[head] + cash[head], used[head, 0], used[head, 1], used[head, 2]);
        return new Gstr9TaxPaid(Head(0), Head(1), Head(2));
    }

    internal static IEnumerable<(string Head, Gstr9Payment Paid)> PaymentsOf(Gstr9TaxPaid paid) =>
        [(Heads[0], paid.Igst), (Heads[1], paid.Cgst), (Heads[2], paid.Sgst)];

    /// <summary>Adds up the total rows from the rows they cover, as the form defines each.</summary>
    internal static void Totals(Dictionary<string, Gstr9Amounts> rows)
    {
        Gstr9Amounts Sum(params string[] ids) => ids.Aggregate(default(Gstr9Amounts), (sum, id) => sum + rows.GetValueOrDefault(id));
        Gstr9Amounts Kinds(string row) => rows.Where(r => r.Key.StartsWith(row + ":", StringComparison.Ordinal)).Aggregate(default(Gstr9Amounts), (sum, r) => sum + r.Value);
        void Set(string id, Gstr9Amounts amount)
        {
            if (amount.Taxable == 0 && amount.Tax == default)
                rows.Remove(id);
            else
                rows[id] = amount;
        }

        Set("4H", Sum("4A", "4B", "4C", "4D", "4E", "4F", "4G", "4G1"));
        Set("4M", Sum("4I", "4J", "4K", "4L"));
        Set("4N", Sum("4H", "4M"));
        Set("5G", Sum("5A", "5B", "5C", "5C1", "5D", "5E", "5F"));
        Set("5L", Sum("5H", "5I", "5J", "5K"));
        Set("5M", Sum("5G", "5L"));
        Set("5N", new Gstr9Amounts((Sum("4N", "5M") - Sum("4G", "4G1")).Taxable, default));
        Set("6A2", Sum("6A") - Sum("6A1"));
        Set("6I", Kinds("6B") + Kinds("6C") + Kinds("6D") + Kinds("6E") + Sum("6F", "6G", "6H"));
        Set("6J", Sum("6I") - Sum("6A2"));
        Set("6N", Sum("6K", "6L", "6M"));
        Set("6O", Sum("6I", "6N"));
        Set("7I", Sum("7A", "7A1", "7A2", "7B", "7C", "7D", "7E", "7F", "7G", "7H"));
        Set("7J", Sum("6O") - Sum("7I"));
        Set("8B", Kinds("6B"));
        Set("8H", Kinds("6E"));
        Set("8G", Sum("8H", "8H1"));
        Set("8I", Sum("8G") - Sum("8H", "8H1"));
        Set("8J", Sum("8I"));
        Set("8K", Sum("8E", "8F", "8J"));
        Set("14", new Gstr9Amounts(0m, Sum("10", "11").Tax));
    }

    private static void Line(List<GstReturnLine> lines, string key, string label, decimal amount)
    {
        if (Round(amount) != 0)
            lines.Add(new GstReturnLine(key, label, Round(amount)));
    }

    private static void Add(Dictionary<string, Gstr9Amounts> rows, string id, Gstr9Amounts amount)
    {
        if (amount.Taxable != 0 || amount.Tax != default)
            rows[id] = rows.GetValueOrDefault(id) + amount;
    }

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>A sale as GSTR-1 reported it: its table, buyer and place of supply, each taxed line's value and tax, and its untaxed value.</summary>
    private sealed record Sale(string Table, string? Gstin, string Place, bool ReverseCharge, IReadOnlyList<Gstr9Amounts> Lines, Gstr1Untaxed Untaxed);

    private sealed class Builder
    {
        /// <summary>Rows whose amendments go in 4K and 4L; amendments to sales to consumers and to table 5 are shown net in their own rows.</summary>
        private static readonly HashSet<string> Amended = new(StringComparer.Ordinal) { "4B", "4C", "4D", "4E", "4I", "4J" };

        private readonly CompanyData _data;
        private readonly TaxRegistration _reg;
        private readonly SalesTaxRulesService _rules;
        private readonly GstReturnWork _work;
        private readonly DateTime _start, _end, _nextCut, _inYearCut, _lastActivity;
        private readonly Dictionary<string, Gstr9Amounts> _filed = new(StringComparer.Ordinal), _books = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Expense> _expenses;
        private readonly Dictionary<GstFiledReturn, Dictionary<string, GstFiledLine>> _documentLines = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<string> _capital;
        private Gstr9TaxPaid _paid, _paidInBooks;
        private bool _pending, _usesBooks;

        public Builder(GstReturnQuery query, GstReturnWork work)
        {
            _data = query.Data;
            _reg = query.Registration;
            _rules = query.Rules;
            _work = work;
            _start = query.Return.PeriodStart.Date;
            _end = query.Return.PeriodEnd.Date;
            _nextCut = NextYearCut(_end);
            // Amendments filed by the year's last GSTR-1 were made in a return of the year; later ones belong to Part V.
            _inYearCut = GstFilings.Of(_data, _reg).Where(f => f.ReturnId == Gstr1.ReturnId && f.PeriodEnd.Date == _end).MaxBy(f => f.CreatedAt)?.FiledOn.Date
                         ?? _end.AddDays(13);
            _lastActivity = LastActivity();
            _expenses = _data.Expenses.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            _capital = _data.Assets.Where(a => !string.IsNullOrEmpty(a.ExpenseId)).Select(a => a.ExpenseId!).ToHashSet(StringComparer.Ordinal);
        }

        private bool InYear(DateTime date) => date.Date >= _start && date.Date <= _end;

        public Gstr9Return Build()
        {
            var (sales, waiting) = Gstr1.YearOf(_data, _reg, _start, _end, _rules, _work);
            _pending |= waiting;
            AddSales(sales);
            foreach (var period in Summaries(_start, _end))
                AddSummary(period);
            foreach (var period in Summaries(_end.AddDays(1), new DateTime(_end.Year, 10, 31)))
                AddNextYear(period);

            Totals(_filed);
            Totals(_books);
            var ids = _filed.Keys.Union(_books.Keys, StringComparer.Ordinal);
            return new Gstr9Return
            {
                Gstin = IndianIds.Clean(_reg.Number),
                YearStart = _start,
                YearEnd = _end,
                Rows = ids.ToDictionary(id => id, id => new Gstr9Row(id, _filed.GetValueOrDefault(id).Rounded(), _books.GetValueOrDefault(id).Rounded()),
                    StringComparer.Ordinal),
                Paid = Rounded(_paid),
                PaidInBooks = Rounded(_paidInBooks),
                Hsn = HsnOf(sales),
                UsesBooks = _usesBooks,
                Pending = _pending
            };
        }

        #region Sales: tables 4, 5, 10 and 11

        /// <summary>Each sale as its period's filed copies reported it, or from the books when the period wasn't filed through Argo Books; the books side moves only by what the books now say beyond the report.</summary>
        private void AddSales(IReadOnlyList<Gstr1Document> sales)
        {
            var books = sales.GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var chains = GstFilings.Of(_data, _reg)
                .Where(f => f.ReturnId is Gstr1.ReturnId or Gstr1.IffId && f.PeriodStart.Date >= _start && f.PeriodEnd.Date <= _end)
                .GroupBy(f => (f.ReturnId, f.PeriodStart.Date, f.PeriodEnd.Date))
                .Select(g => g.Last())
                .Select(f => (IReadOnlyList<GstFiledReturn>)[f, .. Gstr1Amendments.CopiesOf(_data, f)])
                .ToList();
            var holders = new Dictionary<string, IReadOnlyList<GstFiledReturn>>(StringComparer.Ordinal);
            foreach (var chain in chains)
            {
                foreach (var line in chain.SelectMany(c => c.Lines).Where(l => l.Document))
                    holders.TryAdd(line.Key, chain);
            }

            var filedPeriods = chains.Select(c => c[0]).Where(f => f.ReturnId == Gstr1.ReturnId).Select(f => (Start: f.PeriodStart.Date, End: f.PeriodEnd.Date)).ToList();
            foreach (string key in books.Keys.Union(holders.Keys, StringComparer.Ordinal))
            {
                books.TryGetValue(key, out var doc);
                var now = RowsOf(doc != null ? SaleOf(doc) : null);
                if (holders.TryGetValue(key, out var chain))
                {
                    var (filed, reported) = Walk(chain, key, doc);
                    AddAll(_filed, filed, 1);
                    AddAll(_books, filed, 1);
                    AddAll(_books, now, 1);
                    AddAll(_books, reported, -1);
                }
                else if (doc != null && filedPeriods.Any(p => doc.Date >= p.Start && doc.Date <= p.End))
                {
                    AddAll(_books, now, 1);
                }
                else
                {
                    AddAll(_filed, now, 1);
                    AddAll(_books, now, 1);
                    _usesBooks |= now.Count > 0;
                }
            }
        }

        /// <summary>A document through its period's filed copies: the GSTR-1 and any GSTR-1A count as reported, amendments of the year go in 4K and 4L, and those of the next year up to 30 November in tables 10 and 11.</summary>
        private (Dictionary<string, Gstr9Amounts> Filed, Dictionary<string, Gstr9Amounts> Reported) Walk(IReadOnlyList<GstFiledReturn> chain, string key, Gstr1Document? doc)
        {
            var filed = new Dictionary<string, Gstr9Amounts>(StringComparer.Ordinal);
            var before = new Dictionary<string, Gstr9Amounts>(StringComparer.Ordinal);
            for (int i = 0; i < chain.Count; i++)
            {
                var copy = chain[i];
                bool amended = i > 0 && copy.ReturnId == Gstr1Amendments.AmendedId;
                if (amended && copy.FiledOn.Date > _nextCut)
                    continue;

                var line = DocumentLinesOf(copy).GetValueOrDefault(key);
                var after = RowsOf(line != null ? SaleOf(line, doc) : null);
                foreach (string row in after.Keys.Union(before.Keys, StringComparer.Ordinal).ToList())
                {
                    var change = after.GetValueOrDefault(row) - before.GetValueOrDefault(row);
                    string to = !amended ? row
                        : copy.FiledOn.Date > _inYearCut ? (change.IsIncrease ? "10" : "11")
                        : Amended.Contains(row) ? (change.IsIncrease ? "4K" : "4L")
                        : row;
                    Add(filed, to, change);
                }

                before = after;
            }

            return (filed, before);
        }

        // A filed copy holds a line for every document of its period, and each of the year's documents looks up its own.
        private Dictionary<string, GstFiledLine> DocumentLinesOf(GstFiledReturn copy)
        {
            if (!_documentLines.TryGetValue(copy, out var lines))
            {
                lines = new Dictionary<string, GstFiledLine>(StringComparer.Ordinal);
                foreach (var line in copy.Lines.Where(l => l.Document))
                    lines[line.Key] = line;
                _documentLines[copy] = lines;
            }

            return lines;
        }

        private static Sale SaleOf(Gstr1Document doc) =>
            new(Gstr1.NumberOf(doc.Table), doc.Gstin, doc.PlaceOfSupply.Code, doc.ReverseCharge,
                doc.Items.Select(i => new Gstr9Amounts(i.Taxable, i.Tax)).ToList(), doc.Untaxed);

        /// <summary>A sale as a filed copy reported it; its untaxed value splits into nil-rated, exempt and non-GST as the books split it.</summary>
        private static Sale? SaleOf(GstFiledLine line, Gstr1Document? doc)
        {
            if (line.Facts is not { } facts)
                return doc != null ? SaleOf(doc) : null;

            bool zeroRated = facts.Table is "6A" or "6B";
            bool Taxed(GstFiledFactLine l) => zeroRated || l.Rate != 0 || l.Igst != 0 || l.Cgst != 0 || l.Sgst != 0;
            var lines = facts.Lines.Where(Taxed).Select(l => new Gstr9Amounts(l.Taxable, new GstHeads(l.Igst, l.Cgst, l.Sgst))).ToList();
            decimal untaxed = facts.Lines.Where(l => !Taxed(l)).Sum(l => l.Taxable);
            return new Sale(facts.Table, facts.Gstin, facts.PlaceOfSupply, facts.ReverseCharge, lines, Split(untaxed, doc?.Untaxed ?? default));
        }

        private static Gstr1Untaxed Split(decimal total, Gstr1Untaxed books)
        {
            if (total == 0)
                return default;
            if (books.Total == 0)
                return new Gstr1Untaxed(0m, total, 0m);

            decimal nil = Math.Round(total * books.Nil / books.Total, 2, MidpointRounding.AwayFromZero);
            decimal nonGst = Math.Round(total * books.NonGst / books.Total, 2, MidpointRounding.AwayFromZero);
            return new Gstr1Untaxed(nil, total - nil - nonGst, nonGst);
        }

        /// <summary>The GSTR-9 rows a sale goes in, from the GSTR-1 table it was reported in (the form's instructions for tables 4 and 5).</summary>
        private static Dictionary<string, Gstr9Amounts> RowsOf(Sale? sale)
        {
            var rows = new Dictionary<string, Gstr9Amounts>(StringComparer.Ordinal);
            if (sale == null)
                return rows;

            bool abroad = sale.Place == GstStates.OtherCountryCode;
            foreach (var line in sale.Lines)
            {
                bool taxed = line.Tax != default;
                string row = sale.Table switch
                {
                    "4A" => "4B",
                    "4B" => "5C",
                    "5" or "7" => "4A",
                    "6A" => taxed ? "4C" : "5A",
                    "6B" => taxed ? "4D" : "5B",
                    "9B" when sale.ReverseCharge => "5C",
                    "9B" when sale.Gstin != null || abroad => !taxed ? (abroad ? "5A" : "5B") : line.IsIncrease ? "4J" : "4I",
                    "9B" => "4A",
                    _ => taxed ? "4A" : "5D"
                };
                // On a sale under reverse charge the buyer pays the tax, so table 5 takes only its value.
                Add(rows, row, row == "5C" ? line with { Tax = default } : line);
            }

            Add(rows, "5D", new Gstr9Amounts(sale.Untaxed.Exempt, default));
            Add(rows, "5E", new Gstr9Amounts(sale.Untaxed.Nil, default));
            Add(rows, "5F", new Gstr9Amounts(sale.Untaxed.NonGst, default));
            return rows;
        }

        private static IReadOnlyList<Gstr1HsnRow> HsnOf(IReadOnlyList<Gstr1Document> sales) =>
            sales.SelectMany(d => d.Hsn).Where(l => l.Hsn.Length > 0)
                .GroupBy(l => (l.Hsn, l.Unit, l.Rate))
                .Select(g => new Gstr1HsnRow(g.Key.Hsn, HsnCatalog.BuiltIn.Find(g.Key.Hsn)?.ReturnDescription ?? string.Empty, g.Key.Unit,
                    g.Sum(l => l.Quantity), g.Key.Rate, Round(g.Sum(l => l.Taxable)),
                    new GstHeads(Round(g.Sum(l => l.Tax.Igst)), Round(g.Sum(l => l.Tax.Cgst)), Round(g.Sum(l => l.Tax.Sgst)))))
                .Where(r => r.Taxable != 0 || r.Quantity != 0 || r.Tax.Total != 0)
                .OrderBy(r => r.Hsn, StringComparer.Ordinal).ThenByDescending(r => r.Rate)
                .ToList();

        #endregion

        #region GSTR-3B: 4G and tables 6, 7, 8, 9, 12 and 13

        /// <summary>One GSTR-3B of the year: 4G, credit by kind, credit taken back, and the tax paid, with each filed copy's own figures where it keeps them.</summary>
        private void AddSummary(ScheduledReturn period)
        {
            var filed = GstFilings.Find(_data, _reg, period);
            if (filed == null && period.PeriodStart > _lastActivity)
                return;

            var ret = Gstr3b.Build(new GstReturnQuery(_data, _reg, period, _rules) { Work = _work });
            _pending |= ret.Pending;
            _usesBooks |= filed == null && !ret.IsNil;

            var reverse = new Gstr9Amounts(ret.ReverseCharge.Taxable, ret.ReverseCharge.Tax);
            Add(_books, "4G", reverse);
            Add(_filed, "4G", filed != null ? reverse with { Tax = HeadsOf(filed, "reverse") } : reverse);

            // A filed copy keeps 4C, the credit left after what was taken back, so 6A adds that back.
            var available = new Gstr9Amounts(0m, ret.Available);
            Add(_books, "6A", available);
            Add(_filed, "6A", filed != null ? new Gstr9Amounts(0m, HeadsOf(filed, "credit") + ret.Reversed) : available);

            foreach (var (row, source) in CreditOf(ret))
                Both(row != "6H" && source.Date.Date < _start ? "6A1" : row, source.Tax);
            foreach (var source in ret.Blocked.Sources)
                Both("7E", source.Tax);
            foreach (var source in ret.OtherReversed.Sources)
                Both(source.Note == Gstr3bSourceNote.Unpaid180Days ? "7A" : "7H", source.Tax);

            var books = Pay(ret.Owed + ret.OwedOnCredit, Positive(ret.NetCredit) + ret.OpeningCredit, ret.ReverseCharge.Tax);
            _paidInBooks += books;
            _paid += filed != null
                ? Pay(HeadsOf(filed, "sales") + HeadsOf(filed, "owed"), Positive(HeadsOf(filed, "credit")) + ret.OpeningCredit, HeadsOf(filed, "reverse"))
                : books;
        }

        /// <summary>A GSTR-3B of April to October of the next year filed by 30 November: credit on the year's purchases claimed in it (13, with 8C and 8H1) and taken back in it (12).</summary>
        private void AddNextYear(ScheduledReturn period)
        {
            var filed = GstFilings.Find(_data, _reg, period);
            if (filed != null ? filed.FiledOn.Date > _nextCut : period.PeriodStart > _lastActivity)
                return;

            var ret = Gstr3b.Build(new GstReturnQuery(_data, _reg, period, _rules) { Work = _work });
            _pending |= ret.Pending;
            foreach (var (row, source) in CreditOf(ret))
            {
                // Credit claimed again after being taken back goes in the next year's 6H, not here.
                if (row == "6H" || !InYear(source.Date))
                    continue;
                Both("13", source.Tax);
                if (row.StartsWith("6B", StringComparison.Ordinal))
                    Both("8C", source.Tax);
                else if (row.StartsWith("6E", StringComparison.Ordinal))
                    Both("8H1", source.Tax);
            }

            foreach (var source in ret.Blocked.Sources.Concat(ret.OtherReversed.Sources).Where(s => InYear(s.Date)))
                Both("12", source.Tax);
        }

        /// <summary>The records behind table 4A of a GSTR-3B, each with its row of table 6: by kind of credit, and claimed again in 6H.</summary>
        private IEnumerable<(string Row, Gstr3bSource Source)> CreditOf(Gstr3bReturn ret)
        {
            foreach (var source in ret.OtherCredit.Sources)
                yield return (source.Note == Gstr3bSourceNote.PaidAfterReversal ? "6H" : "6B:" + KindOf(source, false), source);
            foreach (var source in ret.ReverseChargeCredit.Sources)
                yield return ((source.Gstin == null ? "6C:" : "6D:") + KindOf(source, true), source);
            foreach (var source in ret.ImportGoods.Sources)
                yield return (source.ExpenseId is { } id && _capital.Contains(id) ? "6E:capital" : "6E:inputs", source);
            foreach (var source in ret.ImportServices.Sources)
                yield return ("6F", source);
            foreach (var source in ret.FromIsd.Sources)
                yield return ("6G", source);
        }

        /// <summary>Capital goods are purchases recorded as an asset; input services are purchases whose lines are all services, or reverse charge on a service.</summary>
        private string KindOf(Gstr3bSource source, bool reverseCharge)
        {
            if (source.ExpenseId is not { } id || !_expenses.TryGetValue(id, out var expense))
                return reverseCharge ? "services" : "inputs";
            if (_capital.Contains(id))
                return "capital";
            if (expense.LineItems.Count > 0)
            {
                return expense.LineItems.All(l => !IndiaInvoices.IsGoods(l, l.ProductId is { Length: > 0 } product ? _data.GetProduct(product) : null))
                    ? "services"
                    : "inputs";
            }

            var supply = expense.SupplierId is { } supplier ? _data.GetSupplier(supplier)?.India?.ReverseCharge : null;
            return reverseCharge && supply != ReverseChargeSupply.Other ? "services" : "inputs";
        }

        private void Both(string id, GstHeads tax)
        {
            Add(_filed, id, new Gstr9Amounts(0m, tax));
            Add(_books, id, new Gstr9Amounts(0m, tax));
        }

        /// <summary>The GSTR-3Bs that end between the dates, with any filed for a period the schedule no longer gives, such as after a change between monthly and quarterly.</summary>
        private List<ScheduledReturn> Summaries(DateTime from, DateTime to)
        {
            var scheduled = GstSchemes.EndingBetween(_data, _reg, from, to, _rules)
                .Where(r => r.Rule.Id == Gstr3b.ReturnId && r.PeriodStart >= from)
                .ToList();
            var filed = GstFilings.Of(_data, _reg).Where(f => f.ReturnId == Gstr3b.ReturnId && f.PeriodStart.Date >= from && f.PeriodEnd.Date <= to).ToList();
            var rules = _rules.For(_reg.Country)?.Agency(_reg.AgencyId)?.Returns ?? [];
            foreach (var copy in filed.Where(f => !scheduled.Any(r => r.PeriodStart == f.PeriodStart.Date && r.PeriodEnd == f.PeriodEnd.Date)))
            {
                var frequency = copy.Frequency ?? (copy.PeriodEnd.Month - copy.PeriodStart.Month + 12 * (copy.PeriodEnd.Year - copy.PeriodStart.Year) >= 2
                    ? SalesTaxFrequency.Quarterly
                    : SalesTaxFrequency.Monthly);
                if (rules.Where(r => r.Id == Gstr3b.ReturnId).OrderBy(r => r.Due.Frequency == frequency ? 0 : 1).FirstOrDefault() is not { } rule)
                    continue;

                scheduled.RemoveAll(r => r.PeriodStart <= copy.PeriodEnd.Date && r.PeriodEnd >= copy.PeriodStart.Date);
                DateTime due = copy.DueDate ?? copy.PeriodEnd.Date;
                scheduled.Add(new ScheduledReturn(rule, copy.PeriodStart.Date, copy.PeriodEnd.Date, due, due));
            }

            return scheduled.OrderBy(r => r.PeriodStart).ToList();
        }

        /// <summary>The last day anything in the books can reach a GSTR-3B: a record's date, reverse charge up to 61 days on, or an unpaid bill's credit taken back after 180 days.</summary>
        private DateTime LastActivity()
        {
            DateTime last = DateTime.MinValue;
            void Seen(DateTime date)
            {
                if (date > last)
                    last = date;
            }

            foreach (var revenue in _data.Revenues)
                Seen(revenue.Date);
            foreach (var invoice in _data.Invoices)
                Seen(invoice.IssueDate);
            foreach (var note in _data.GstNotes ?? [])
                Seen(note.Date);
            foreach (var expense in _data.Expenses)
            {
                Seen(expense.Date.AddDays(61));
                Seen(expense.PaidDate ?? (expense.IsBill ? expense.Date.AddDays(Gstr3b.UnpaidDays) : expense.Date));
            }

            return last.Date;
        }

        private static GstHeads HeadsOf(GstFiledReturn filed, string prefix)
        {
            decimal Head(string head) => filed.Lines.LastOrDefault(l => l.Key == $"{prefix}.{head}")?.Amount ?? 0m;
            return new GstHeads(Head("igst"), Head("cgst"), Head("sgst"));
        }

        private static GstHeads Positive(GstHeads heads) => new(Math.Max(0m, heads.Igst), Math.Max(0m, heads.Cgst), Math.Max(0m, heads.Sgst));

        private static Gstr9TaxPaid Rounded(Gstr9TaxPaid paid)
        {
            static Gstr9Payment Of(Gstr9Payment p) => new(Round(p.Payable), Round(p.Cash), Round(p.FromIgst), Round(p.FromCgst), Round(p.FromSgst));
            return new Gstr9TaxPaid(Of(paid.Igst), Of(paid.Cgst), Of(paid.Sgst));
        }

        #endregion

        private static void AddAll(Dictionary<string, Gstr9Amounts> rows, Dictionary<string, Gstr9Amounts> from, int sign)
        {
            foreach (var (id, amount) in from)
                Add(rows, id, sign > 0 ? amount : default(Gstr9Amounts) - amount);
        }
    }
}
