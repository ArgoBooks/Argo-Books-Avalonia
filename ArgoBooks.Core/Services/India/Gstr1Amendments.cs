using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>What changed in a document since its GSTR-1 was filed.</summary>
public enum Gstr1ChangeKind
{
    NewDocument,

    /// <summary>The document was deleted, cancelled or moved out of the period.</summary>
    Removed,

    GstinAdded,

    GstinChanged,

    GstinRemoved,

    PlaceChanged,

    HsnOrRateChanged,

    /// <summary>The document's number or date changed, which only an amendment table (9A, or 9C for a note) can correct.</summary>
    NumberOrDateChanged,

    AmountChanged
}

/// <summary>Where a change is entered on the GST portal.</summary>
public enum Gstr1AmendIn
{
    Gstr1A,

    /// <summary>As an amendment in a later GSTR-1.</summary>
    NextGstr1
}

/// <summary>Where GSTR-1A stands for a period whose GSTR-1 is filed.</summary>
public enum Gstr1AState
{
    /// <summary>GSTR-1 was filed before its due date, and the portal opens GSTR-1A only on that date.</summary>
    NotOpenYet,

    Open,

    /// <summary>GSTR-1A is filed, and the portal takes it only once a period.</summary>
    Filed,

    /// <summary>GSTR-3B for the period is filed, which closes GSTR-1A.</summary>
    Closed,

    /// <summary>The return has no GSTR-1A of its own: the IFF's changes go in the next IFF or the quarter's GSTR-1.</summary>
    NotAvailable
}

/// <summary>A document whose GSTR-1 figures differ from the books: what the portal holds for it and what the books give now.</summary>
public sealed record Gstr1Change
{
    public required string Key { get; init; }

    public required string Number { get; init; }

    public DateTime? Date { get; init; }

    public string Customer { get; init; } = string.Empty;

    public required Gstr1ChangeKind Kind { get; init; }

    /// <summary>What the portal holds for it, or null for a document new since filing.</summary>
    public GstFiledFacts? Filed { get; init; }

    /// <summary>What the books give now, or null for a document that is gone.</summary>
    public GstFiledFacts? Now { get; init; }

    public GstFiledLine? FiledLine { get; init; }

    public GstReturnLine? NowLine { get; init; }

    public required Gstr1AmendIn AmendIn { get; init; }

    /// <summary>Why it waits for the next GSTR-1 while GSTR-1A is still open, or null.</summary>
    public DueText? Reason { get; init; }

    /// <summary>The table it was filed in, or "" for a new document.</summary>
    public string FromTable => Filed?.Table ?? string.Empty;

    /// <summary>The table it belongs in now, or "" for a document that is gone.</summary>
    public string ToTable => Now?.Table ?? string.Empty;
}

/// <summary>One rate of a place of supply in table 7, before and after the changes.</summary>
public sealed record Gstr1B2csLine(decimal Rate, decimal FromTaxable, GstHeads FromTax, decimal ToTaxable, GstHeads ToTax);

/// <summary>Table 7's lines for one place of supply that the changes move; <paramref name="WasReported"/> is false when no earlier return had sales to consumers there.</summary>
public sealed record Gstr1B2csAmendment(string PlaceOfSupply, bool WasReported, IReadOnlyList<Gstr1B2csLine> Lines);

/// <summary>How much an HSN code and rate of the HSN summary moves, on its B2B or B2C side.</summary>
public sealed record Gstr1HsnChange(bool ToBusinesses, string Hsn, decimal Rate, decimal Taxable, GstHeads Tax);

/// <summary>The changes since a GSTR-1 was filed, where GSTR-1A stands, and where each change goes on the portal.</summary>
public sealed record Gstr1AmendmentPlan
{
    public required GstReturnEntry Entry { get; init; }

    /// <summary>The GSTR-1 as it was filed.</summary>
    public required GstFiledReturn Filed { get; init; }

    /// <summary>The latest copy of what the portal holds: the GSTR-1, or a GSTR-1A or amendment recorded since.</summary>
    public required GstFiledReturn Copy { get; init; }

    public GstFiledReturn? Gstr1AFiled { get; init; }

    public required Gstr1AState State { get; init; }

    /// <summary>The day the portal opens GSTR-1A: the later of the GSTR-1 due date and the day GSTR-1 was filed.</summary>
    public required DateTime OpensOn { get; init; }

    public required IReadOnlyList<Gstr1Change> Changes { get; init; }

    /// <summary>The figures of the return as the books give it now.</summary>
    public required GstReturnFigures Now { get; init; }

    public required decimal TaxAsFiled { get; init; }

    public required decimal TaxNow { get; init; }

    /// <summary>True for the changes since an IFF was filed, rather than a GSTR-1.</summary>
    public bool IsIff => Entry.Return.Rule.Id == Gstr1.IffId;

    public IReadOnlyList<Gstr1Change> In(Gstr1AmendIn target) => Changes.Where(c => c.AmendIn == target).ToList();

    /// <summary>Table 7's lines that the target's changes move, by place of supply: from what the portal holds after any GSTR-1A changes, to what they become.</summary>
    public IReadOnlyList<Gstr1B2csAmendment> B2cs(Gstr1AmendIn target)
    {
        var start = Gstr1Amendments.TableSevenOf(Copy.Lines.Where(l => l.Document).Select(l => l.Facts));
        if (target == Gstr1AmendIn.NextGstr1)
        {
            Gstr1Amendments.Apply(start, In(Gstr1AmendIn.Gstr1A));
        }

        var end = new Dictionary<(string, decimal), (decimal, GstHeads)>(start);
        var changes = In(target);
        Gstr1Amendments.Apply(end, changes);
        var places = changes.SelectMany(c => new[] { c.Filed, c.Now })
            .Where(f => f?.Table == "7")
            .Select(f => f!.PlaceOfSupply)
            .Distinct()
            .OrderBy(p => p, StringComparer.Ordinal);

        var result = new List<Gstr1B2csAmendment>();
        foreach (string place in places)
        {
            var lines = start.Keys.Concat(end.Keys).Where(k => k.Item1 == place).Distinct().OrderByDescending(k => k.Item2)
                .Select(k =>
                {
                    var (fromTaxable, fromTax) = start.GetValueOrDefault(k);
                    var (toTaxable, toTax) = end.GetValueOrDefault(k);
                    return new Gstr1B2csLine(k.Item2, fromTaxable, fromTax, toTaxable, toTax);
                })
                .Where(l => Gstr1Amendments.Rupees(l.FromTaxable) != Gstr1Amendments.Rupees(l.ToTaxable)
                    || Gstr1Amendments.Rupees(l.FromTax.Total) != Gstr1Amendments.Rupees(l.ToTax.Total))
                .ToList();
            if (lines.Count > 0)
            {
                bool reported = start.Any(r => r.Key.Item1 == place && (r.Value.Item1 != 0 || r.Value.Item2.Total != 0));
                result.Add(new Gstr1B2csAmendment(place, reported, lines));
            }
        }

        return result;
    }

    /// <summary>How the target's changes move the HSN summary, by side, code and rate.</summary>
    public IReadOnlyList<Gstr1HsnChange> Hsn(Gstr1AmendIn target)
    {
        var moves = new Dictionary<(bool, string, decimal), (decimal Taxable, GstHeads Tax)>();
        void Add(GstFiledFacts? facts, int sign)
        {
            if (facts == null)
                return;
            bool business = !string.IsNullOrWhiteSpace(facts.Gstin);
            foreach (var line in facts.Lines)
            {
                var key = (business, line.Hsn, line.Rate);
                var (taxable, tax) = moves.GetValueOrDefault(key);
                moves[key] = (taxable + sign * line.Taxable, tax + new GstHeads(sign * line.Igst, sign * line.Cgst, sign * line.Sgst));
            }
        }

        foreach (var change in In(target))
        {
            Add(change.Filed, -1);
            Add(change.Now, 1);
        }

        return moves.Where(m => Gstr1Amendments.Rupees(m.Value.Taxable) != 0 || Gstr1Amendments.Rupees(m.Value.Tax.Total) != 0)
            .OrderByDescending(m => m.Key.Item1).ThenBy(m => m.Key.Item2, StringComparer.Ordinal).ThenByDescending(m => m.Key.Item3)
            .Select(m => new Gstr1HsnChange(m.Key.Item1, m.Key.Item2, m.Key.Item3, m.Value.Taxable, m.Value.Tax))
            .ToList();
    }
}

/// <summary>
/// Changes to a filed GSTR-1 (screen S17): which documents differ from what was filed, whether GSTR-1A can take each one,
/// and the copy kept once GSTR-1A or the amendments in a later GSTR-1 are filed.
/// </summary>
public static class Gstr1Amendments
{
    /// <summary>The id a filed GSTR-1A is kept under; the rules file has no row for it, so the GST Returns page lists it under its GSTR-1.</summary>
    public const string Gstr1AId = "gstr-1a";

    /// <summary>The id kept for changes entered as amendments in a later GSTR-1.</summary>
    public const string AmendedId = "gstr-1-amended";

    /// <summary>GSTN's GSTR-1A FAQ: the recipient's GSTIN can't be amended in GSTR-1A, only in a later GSTR-1.</summary>
    public static readonly DueText GstinReason = new DueText("GSTR-1A can't change a customer's GSTIN, so this goes in your next GSTR-1.");

    /// <summary>The GSTR-1A and amendment copies recorded for a filed GSTR-1 or IFF, oldest first; an IFF's month is never a GSTR-1's period, so their copies stay apart.</summary>
    public static IReadOnlyList<GstFiledReturn> CopiesOf(CompanyData data, GstFiledReturn filed)
    {
        var all = data.GstFiledReturns;
        if (all == null || filed.ReturnId is not (Gstr1.ReturnId or Gstr1.IffId))
            return [];

        int at = all.IndexOf(filed);
        return all.Select((f, i) => (Filed: f, Index: i))
            .Where(x => x.Filed.ReturnId is Gstr1AId or AmendedId && x.Filed.RegistrationId == filed.RegistrationId
                && x.Filed.PeriodStart.Date == filed.PeriodStart.Date && x.Filed.PeriodEnd.Date == filed.PeriodEnd.Date
                && (x.Filed.CreatedAt > filed.CreatedAt || (x.Filed.CreatedAt == filed.CreatedAt && x.Index > at)))
            .OrderBy(x => x.Filed.CreatedAt).ThenBy(x => x.Index)
            .Select(x => x.Filed)
            .ToList();
    }

    /// <summary>The latest copy of what the portal holds for a filed return: for a GSTR-1 or IFF, the last GSTR-1A or amendment recorded since; otherwise the return itself.</summary>
    public static GstFiledReturn LatestCopy(CompanyData data, GstFiledReturn filed) => CopiesOf(data, filed).LastOrDefault() ?? filed;

    /// <summary>The changes the GST Returns page counts for a filed return, against the latest copy of what the portal holds.</summary>
    public static IReadOnlyList<GstLineChange> ChangesSince(CompanyData data, GstFiledReturn filed, GstReturnFigures now)
    {
        var changes = GstFilings.Changes(LatestCopy(data, filed), now);
        // A sale added after the IFF goes in the quarter's GSTR-1 as a new record, so only the records the IFF filed can change.
        return filed.ReturnId == Gstr1.IffId ? changes.Where(c => c.IsDocument && c.Kind != GstChangeKind.Added).ToList() : changes;
    }

    /// <summary>The changes since a filed GSTR-1 or IFF and where each goes on the portal, or null for a return that isn't one of them filed.</summary>
    public static Gstr1AmendmentPlan? For(CompanyData data, GstReturnEntry entry, DateTime today, SalesTaxRulesService? rules = null)
    {
        if (entry.Filed is not { } filed || entry.Return.Rule.Id is not (Gstr1.ReturnId or Gstr1.IffId))
            return null;

        rules ??= SalesTaxRulesService.Shared;
        bool iff = entry.Return.Rule.Id == Gstr1.IffId;
        var ret = Gstr1.Build(new GstReturnQuery(data, entry.Registration, entry.Return, rules));
        var figures = Gstr1.FiguresOf(ret);
        var copies = CopiesOf(data, filed);
        var copy = copies.LastOrDefault() ?? filed;
        var gstr1a = copies.LastOrDefault(c => c.ReturnId == Gstr1AId);
        var opensOn = filed.FiledOn.Date > entry.Return.Due.Date ? filed.FiledOn.Date : entry.Return.Due.Date;
        var state = iff ? Gstr1AState.NotAvailable
            : Gstr3bFiled(data, entry.Registration, entry.Return.PeriodStart, entry.Return.PeriodEnd) ? Gstr1AState.Closed
            : gstr1a != null ? Gstr1AState.Filed
            : today.Date < opensOn ? Gstr1AState.NotOpenYet
            : Gstr1AState.Open;
        bool open = state is Gstr1AState.Open or Gstr1AState.NotOpenYet;

        var before = copy.Lines.Where(l => l.Document).GroupBy(l => l.Key).ToDictionary(g => g.Key, g => g.Last());
        var documents = ret.Documents.GroupBy(d => d.Key).ToDictionary(g => g.Key, g => g.First());
        var changes = new List<Gstr1Change>();
        foreach (var line in figures.Lines.Where(l => l.IsDocument))
        {
            documents.TryGetValue(line.Key, out var doc);
            var now = GstFilings.FiledFacts(line.Facts);
            before.TryGetValue(line.Key, out var was);
            if ((was != null && !Differs(was, line)) || (was == null && iff))
                continue;

            var kind = was == null ? Gstr1ChangeKind.NewDocument : KindOf(was.Facts, now);
            bool gstin = kind is Gstr1ChangeKind.GstinAdded or Gstr1ChangeKind.GstinChanged or Gstr1ChangeKind.GstinRemoved;
            changes.Add(new Gstr1Change
            {
                Key = line.Key, Number = doc?.Number ?? line.Label, Date = doc?.Date, Customer = doc?.CustomerName ?? string.Empty, Kind = kind,
                Filed = was?.Facts ?? Unknown(was, now), Now = now, FiledLine = was, NowLine = line,
                AmendIn = open && !gstin ? Gstr1AmendIn.Gstr1A : Gstr1AmendIn.NextGstr1,
                Reason = open && gstin ? GstinReason : null
            });
        }

        var keys = figures.Lines.Where(l => l.IsDocument).Select(l => l.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var was in before.Values.Where(l => !keys.Contains(l.Key)))
        {
            var (number, date, customer) = Describe(data, was);
            changes.Add(new Gstr1Change
            {
                Key = was.Key, Number = number, Date = date, Customer = customer, Kind = Gstr1ChangeKind.Removed,
                Filed = was.Facts ?? Unknown(was, null), FiledLine = was, AmendIn = open ? Gstr1AmendIn.Gstr1A : Gstr1AmendIn.NextGstr1
            });
        }

        return new Gstr1AmendmentPlan
        {
            Entry = entry,
            Filed = filed,
            Copy = copy,
            Gstr1AFiled = gstr1a,
            State = state,
            OpensOn = opensOn,
            Changes = changes.OrderBy(c => c.Date ?? DateTime.MaxValue).ThenBy(c => c.Number, StringComparer.Ordinal).ToList(),
            Now = figures,
            TaxAsFiled = copy.Amount ?? 0m,
            // The IFF's tax now leaves out sales added since, which the quarter's GSTR-1 reports.
            TaxNow = iff ? Overlay(copy, changes).Amount : figures.Amount ?? 0m
        };
    }

    /// <summary>The copy to keep once the target's changes are filed: what the portal held, with those documents as the books give them now.</summary>
    public static GstFiledReturn Record(CompanyData data, Gstr1AmendmentPlan plan, Gstr1AmendIn target, GstFilingDetails details)
    {
        var carried = plan.In(target);
        // An IFF's copy keeps only the records it filed, since sales added since are the quarter's GSTR-1's.
        bool everything = carried.Count == plan.Changes.Count && !plan.IsIff;
        List<GstFiledLine> lines;
        decimal amount;
        if (everything)
        {
            lines = plan.Now.Lines.Select(l => new GstFiledLine
            {
                Key = l.Key, Label = l.Label, Amount = l.Amount, Taxable = l.Taxable, Document = l.IsDocument, Facts = GstFilings.FiledFacts(l.Facts)
            }).ToList();
            amount = plan.TaxNow;
        }
        else
        {
            (lines, amount) = Overlay(plan.Copy, carried);
        }

        return new GstFiledReturn
        {
            Id = GstFilings.NextId(data),
            ReturnId = target == Gstr1AmendIn.Gstr1A ? Gstr1AId : AmendedId,
            Name = target == Gstr1AmendIn.Gstr1A ? "GSTR-1A" : plan.IsIff ? "IFF amendments" : "GSTR-1 amendments",
            RegistrationId = plan.Filed.RegistrationId,
            PeriodStart = plan.Filed.PeriodStart,
            PeriodEnd = plan.Filed.PeriodEnd,
            FiledOn = details.FiledOn.Date,
            Arn = string.IsNullOrWhiteSpace(details.Arn) ? null : details.Arn.Trim(),
            Amount = amount,
            Lines = lines
        };
    }

    /// <summary>True when two reports of a document say the same: the same table, number, date, buyer, place of supply and lines, to the rupee. A side without facts says nothing to compare.</summary>
    public static bool SameFacts(GstFiledFacts? a, GstFiledFacts? b)
    {
        if (a == null || b == null)
            return true;

        return a.Table == b.Table && SameNumberAndDate(a, b) && GstinOf(a) == GstinOf(b) && a.PlaceOfSupply == b.PlaceOfSupply
            && a.ReverseCharge == b.ReverseCharge && LinesOf(a).SequenceEqual(LinesOf(b));
    }

    /// <summary>True when a document keeps the number and date it was reported with; a return filed before they were kept has nothing to compare.</summary>
    private static bool SameNumberAndDate(GstFiledFacts a, GstFiledFacts b)
    {
        // Tables 7 and 8 report totals, not documents, so a number or date there is never sent to the portal.
        if (a.Table is "7" or "8" || b.Table is "7" or "8")
            return true;

        bool sameNumber = a.Number == null || b.Number == null || string.Equals(a.Number.Trim(), b.Number.Trim(), StringComparison.Ordinal);
        bool sameDate = a.Date == null || b.Date == null || a.Date.Value.Date == b.Date.Value.Date;
        return sameNumber && sameDate;
    }

    internal static decimal Rupees(decimal amount) => Math.Round(amount, 0, MidpointRounding.AwayFromZero);

    /// <summary>Table 7's value and tax by place of supply and rate, from the facts of documents reported there.</summary>
    internal static Dictionary<(string, decimal), (decimal, GstHeads)> TableSevenOf(IEnumerable<GstFiledFacts?> facts)
    {
        var rows = new Dictionary<(string, decimal), (decimal, GstHeads)>();
        foreach (var f in facts)
            Move(rows, f, 1);
        return rows;
    }

    /// <summary>Moves table 7's rows by each change: takes off what was filed and adds what the books give now.</summary>
    internal static void Apply(Dictionary<(string, decimal), (decimal, GstHeads)> rows, IEnumerable<Gstr1Change> changes)
    {
        foreach (var change in changes)
        {
            Move(rows, change.Filed, -1);
            Move(rows, change.Now, 1);
        }
    }

    private static void Move(Dictionary<(string, decimal), (decimal, GstHeads)> rows, GstFiledFacts? facts, int sign)
    {
        if (facts?.Table != "7")
            return;

        // Nil-rated and exempt lines of a consumer sale are reported in table 8, not table 7.
        foreach (var line in facts.Lines.Where(l => l.Rate != 0))
        {
            var key = (facts.PlaceOfSupply, line.Rate);
            var (taxable, tax) = rows.GetValueOrDefault(key);
            rows[key] = (taxable + sign * line.Taxable, tax + new GstHeads(sign * line.Igst, sign * line.Cgst, sign * line.Sgst));
        }
    }

    private static bool Differs(GstFiledLine was, GstReturnLine now) =>
        Rupees(was.Amount) != Rupees(now.Amount) || Rupees(was.Taxable ?? 0m) != Rupees(now.Taxable ?? 0m)
        || !SameFacts(was.Facts, GstFilings.FiledFacts(now.Facts));

    private static Gstr1ChangeKind KindOf(GstFiledFacts? was, GstFiledFacts? now)
    {
        if (was == null || now == null)
            return Gstr1ChangeKind.AmountChanged;

        string? before = GstinOf(was), after = GstinOf(now);
        if (before == null && after != null)
            return Gstr1ChangeKind.GstinAdded;
        if (before != null && after == null)
            return Gstr1ChangeKind.GstinRemoved;
        if (before != after)
            return Gstr1ChangeKind.GstinChanged;
        if (was.Table == now.Table && !SameNumberAndDate(was, now))
            return Gstr1ChangeKind.NumberOrDateChanged;
        if (was.PlaceOfSupply != now.PlaceOfSupply)
            return Gstr1ChangeKind.PlaceChanged;

        var ratesBefore = was.Lines.Select(l => (l.Hsn, l.Rate)).Distinct().Order();
        var ratesAfter = now.Lines.Select(l => (l.Hsn, l.Rate)).Distinct().Order();
        return ratesBefore.SequenceEqual(ratesAfter) ? Gstr1ChangeKind.AmountChanged : Gstr1ChangeKind.HsnOrRateChanged;
    }

    private static string? GstinOf(GstFiledFacts facts) =>
        string.IsNullOrWhiteSpace(facts.Gstin) ? null : IndianIds.Clean(facts.Gstin);

    private static IEnumerable<(string, decimal, decimal, decimal, decimal, decimal)> LinesOf(GstFiledFacts facts) =>
        facts.Lines.Select(l => (l.Hsn, l.Rate, Rupees(l.Taxable), Rupees(l.Igst), Rupees(l.Cgst), Rupees(l.Sgst))).Order();

    /// <summary>Stands in for the facts of a document filed before GSTR-1 kept them: its table as it is now, with its value on one line.</summary>
    private static GstFiledFacts? Unknown(GstFiledLine? was, GstFiledFacts? now) => was == null ? null : new GstFiledFacts
    {
        Table = now?.Table ?? string.Empty, Gstin = now?.Gstin, PlaceOfSupply = now?.PlaceOfSupply ?? string.Empty,
        Lines = [new GstFiledFactLine { Taxable = was.Taxable ?? 0m }]
    };

    private static bool Gstr3bFiled(CompanyData data, TaxRegistration reg, DateTime start, DateTime end) =>
        GstFilings.Of(data, reg).Any(f => f.ReturnId == "gstr-3b" && f.PeriodStart.Date <= start.Date && f.PeriodEnd.Date >= end.Date)
        || SalesTaxPeriods.FilingsOf(data, reg).Any(f => f.PeriodStart.Date <= start.Date && f.PeriodEnd.Date >= end.Date);

    /// <summary>The number, date and customer of a document no longer in the return, from the record if it is still in the books.</summary>
    private static (string Number, DateTime? Date, string Customer) Describe(CompanyData data, GstFiledLine line)
    {
        string id = line.Key.StartsWith("doc:", StringComparison.Ordinal) ? line.Key[4..] : line.Key;
        if (data.Invoices.FirstOrDefault(i => i.Id == id) is { } invoice)
            return (line.Label, invoice.IssueDate, data.GetCustomer(invoice.CustomerId)?.Name ?? string.Empty);
        if (data.CorrectionNotes?.FirstOrDefault(n => n.Id == id) is { } note)
            return (line.Label, note.Date, data.GetCustomer(note.CustomerId)?.Name ?? string.Empty);
        if (data.Revenues.FirstOrDefault(r => r.Id == id) is { } sale)
            return (line.Label, sale.Date, (sale.CustomerId is { } customerId ? data.GetCustomer(customerId)?.Name : null) ?? string.Empty);
        return (line.Label, null, string.Empty);
    }

    /// <summary>The copy's lines with the carried documents as they are now, and its totals moved by the same amounts.</summary>
    private static (List<GstFiledLine> Lines, decimal Amount) Overlay(GstFiledReturn copy, IReadOnlyList<Gstr1Change> carried)
    {
        var lines = copy.Lines.Select(l => new GstFiledLine
        {
            Key = l.Key, Label = l.Label, Amount = l.Amount, Taxable = l.Taxable, Document = l.Document, Facts = l.Facts
        }).ToList();
        decimal taxable = 0m, untaxed = 0m, amount = copy.Amount ?? 0m;
        GstHeads heads = default;
        foreach (var change in carried)
        {
            lines.RemoveAll(l => l.Key == change.Key);
            if (change.NowLine is { } now)
            {
                lines.Add(new GstFiledLine
                {
                    Key = now.Key, Label = now.Label, Amount = now.Amount, Taxable = now.Taxable, Document = true, Facts = change.Now
                });
            }

            var (t1, u1, h1) = Contribution(change.Now);
            var (t0, u0, h0) = Contribution(change.Filed);
            taxable += t1 - t0;
            untaxed += u1 - u0;
            heads += h1 - h0;
            amount += h1.Total - h0.Total;
        }

        void Move(string key, string label, decimal by)
        {
            if (by == 0)
                return;
            var line = lines.FirstOrDefault(l => l.Key == key);
            if (line == null)
            {
                line = new GstFiledLine { Key = key, Label = label };
                lines.Insert(lines.FindIndex(l => l.Document) is >= 0 and var at ? at : lines.Count, line);
            }

            line.Amount = Math.Round(line.Amount + by, 2, MidpointRounding.AwayFromZero);
        }

        Move("sales.taxable", "Sales before tax", taxable);
        Move("sales.untaxed", "Nil-rated, exempt and non-GST sales", untaxed);
        if (lines.Any(l => l.Key == "sales.igst"))
        {
            Move("sales.igst", "IGST on sales", heads.Igst);
            Move("sales.cgst", "CGST on sales", heads.Cgst);
            Move("sales.sgst", "SGST on sales", heads.Sgst);
        }

        return (lines, Math.Round(amount, 2, MidpointRounding.AwayFromZero));
    }

    /// <summary>What a document adds to the return's totals: its taxed value, its nil-rated and exempt value, and its tax unless the buyer pays it under reverse charge.</summary>
    private static (decimal Taxable, decimal Untaxed, GstHeads Heads) Contribution(GstFiledFacts? facts)
    {
        if (facts == null)
            return (0m, 0m, default);

        decimal taxable = facts.Lines.Where(l => l.Rate != 0).Sum(l => l.Taxable);
        decimal untaxed = facts.Lines.Where(l => l.Rate == 0).Sum(l => l.Taxable);
        var heads = facts.ReverseCharge ? default : new GstHeads(facts.Lines.Sum(l => l.Igst), facts.Lines.Sum(l => l.Cgst), facts.Lines.Sum(l => l.Sgst));
        return (taxable, untaxed, heads);
    }
}
