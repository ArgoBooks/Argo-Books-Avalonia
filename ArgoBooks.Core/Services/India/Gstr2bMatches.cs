using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>A registration's purchases with each of its imported GSTR-2Bs paired to them, worked out together because a month pairs only the purchases the months before it left.</summary>
internal sealed class Gstr2bMatches
{
    internal sealed record Pairing(Gstr2bPurchase Purchase, bool NumberDiffers, bool Linked);

    /// <summary>The choices made on one GSTR-2B, and where each of its documents sits by supplier and number.</summary>
    private sealed class Month
    {
        public Month(Gstr2bMatches matches, Gstr2bStatement statement)
        {
            Statement = statement;
            foreach (var choice in statement.Choices)
            {
                Chosen.Add((choice.Key, choice.Kind));
                if (choice.Kind == Gstr2bChoiceKind.Link)
                {
                    LastLink[choice.Key] = choice;
                    if (choice.ExpenseId != null)
                        LinkedIds.Add(choice.ExpenseId);
                }
                else if (choice.Kind == Gstr2bChoiceKind.Unmatch)
                {
                    Unmatched.Add((choice.Key, choice.ExpenseId));
                }
            }

            for (int i = 0; i < statement.Documents.Count; i++)
            {
                var document = statement.Documents[i];
                var facts = matches.FactsOf(document);
                LastByNumber[(document.Kind, facts.Gstin, facts.Number)] = i;
            }
        }

        public Gstr2bStatement Statement { get; }

        public HashSet<(string Key, Gstr2bChoiceKind Kind)> Chosen { get; } = [];

        public Dictionary<string, Gstr2bChoice> LastLink { get; } = [];

        public HashSet<string> LinkedIds { get; } = [];

        public HashSet<(string Key, string? ExpenseId)> Unmatched { get; } = [];

        public Dictionary<(Gstr2bDocumentKind Kind, string Gstin, string Number), int> LastByNumber { get; } = [];

        public bool Chose(string key, Gstr2bChoiceKind kind) => Chosen.Contains((key, kind));
    }

    private readonly IReadOnlyList<Gstr2bPurchase> _purchases;
    private readonly string[] _purchaseIds;
    private readonly IReadOnlyList<Gstr2bStatement> _statements;
    private readonly (DateTime Start, DateTime End, Gstr2bDocument[] Documents, Gstr2bChoice[] Choices)[] _held;
    private readonly Dictionary<Gstr2bDocument, (string Gstin, string Number, string Key)> _facts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Gstr2bStatement, Month> _months = new(ReferenceEqualityComparer.Instance);
    private readonly List<Month> _newestFirst;
    private readonly Dictionary<string, Gstr2bPurchase> _byId;
    private readonly ILookup<(string Gstin, string Number), Gstr2bPurchase> _byNumber;
    private readonly ILookup<(string Gstin, DateTime Date), (Gstr2bPurchase Purchase, string Loose)> _byDay;
    private readonly List<Gstr2bPurchase> _inDateOrder;
    private readonly Dictionary<Gstr2bStatement, Dictionary<Gstr2bDocument, Pairing>> _pairings = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _pairedAnywhere;
    private readonly Dictionary<Gstr2bStatement, Gstr2bMatchResult> _results = new(ReferenceEqualityComparer.Instance);

    public Gstr2bMatches(IReadOnlyList<Gstr2bPurchase> purchases, IReadOnlyList<Gstr2bStatement> statements)
    {
        _purchases = purchases;
        _purchaseIds = purchases.Select(p => p.Expense.Id).ToArray();
        _statements = statements;
        _held = statements.Select(s => (s.PeriodStart, s.PeriodEnd, s.Documents.ToArray(), s.Choices.ToArray())).ToArray();
        foreach (var statement in statements)
            _months.TryAdd(statement, new Month(this, statement));
        _newestFirst = statements.OrderByDescending(s => s.PeriodStart).Select(s => _months[s]).ToList();

        _byId = purchases.GroupBy(p => p.Expense.Id).ToDictionary(g => g.Key, g => g.First());
        _byNumber = purchases.Where(p => p.Number != null).ToLookup(p => (p.SupplierGstin, Gstr2bMatching.StrictNumber(p.Number)));
        _byDay = purchases.Where(p => p.Number != null).ToLookup(p => (p.SupplierGstin, p.Date), p => (p, Gstr2bMatching.LooseNumber(p.Number)));
        _inDateOrder = purchases.OrderBy(p => p.Date).ThenBy(p => p.SupplierName, StringComparer.OrdinalIgnoreCase).ToList();

        // Months pair in date order, so a purchase an earlier GSTR-2B paired is left for the amendments of its document.
        var pairedBefore = new HashSet<string>();
        foreach (var each in statements.OrderBy(s => s.PeriodStart))
        {
            _pairings[each] = Pair(_months[each], pairedBefore);
            pairedBefore.UnionWith(_pairings[each].Values.Select(p => p.Purchase.Expense.Id));
        }

        _pairedAnywhere = _pairings.Values.SelectMany(p => p.Values).Select(p => p.Purchase.Expense.Id).ToHashSet();
    }

    /// <summary>True while the books still give these purchases and the registration still has these GSTR-2Bs, each with the same documents and choices.</summary>
    public bool Holds(IReadOnlyList<Gstr2bPurchase> purchases, IReadOnlyList<Gstr2bStatement> statements)
    {
        if (purchases.Count != _purchases.Count || statements.Count != _statements.Count)
            return false;

        for (int i = 0; i < purchases.Count; i++)
        {
            if (!ReferenceEquals(purchases[i].Expense, _purchases[i].Expense) || purchases[i] != _purchases[i] || purchases[i].Expense.Id != _purchaseIds[i])
                return false;
        }

        for (int i = 0; i < statements.Count; i++)
        {
            var statement = statements[i];
            var held = _held[i];
            if (!ReferenceEquals(statement, _statements[i]) || statement.PeriodStart != held.Start || statement.PeriodEnd != held.End
                || !Same(statement.Documents, held.Documents) || !Same(statement.Choices, held.Choices))
                return false;
        }

        return true;
    }

    private static bool Same<T>(List<T> list, T[] held) where T : class
    {
        if (list.Count != held.Length)
            return false;
        for (int i = 0; i < held.Length; i++)
        {
            if (!ReferenceEquals(list[i], held[i]))
                return false;
        }

        return true;
    }

    public bool Has(Gstr2bStatement statement) => _months.ContainsKey(statement);

    private (string Gstin, string Number, string Key) FactsOf(Gstr2bDocument document)
    {
        if (!_facts.TryGetValue(document, out var facts))
        {
            facts = (IndianIds.Clean(document.SupplierGstin), Gstr2bMatching.StrictNumber(document.Number), Gstr2bMatching.KeyOf(document));
            _facts[document] = facts;
        }

        return facts;
    }

    /// <summary>The GSTR-2B matched against the books with the choices made on it.</summary>
    public Gstr2bMatchResult Result(Gstr2bStatement statement)
    {
        lock (_results)
        {
            if (!_results.TryGetValue(statement, out var result))
            {
                result = Build(statement);
                _results[statement] = result;
            }

            return result;
        }
    }

    private Gstr2bMatchResult Build(Gstr2bStatement statement)
    {
        var month = _months[statement];
        var pairs = _pairings[statement];
        var items = new List<Gstr2bItem>();

        var amendedIn = new Dictionary<Gstr2bDocument, Gstr2bStatement>(ReferenceEqualityComparer.Instance);
        foreach (var later in _newestFirst.Where(m => m.Statement.PeriodStart > statement.PeriodEnd).Select(m => m.Statement))
        {
            foreach (var amendment in later.Documents)
            {
                if (EarlierVersion(later, amendment) is { } found && found.Statement == statement)
                    amendedIn[found.Document] = later;
            }
        }

        foreach (var document in statement.Documents.OrderBy(d => d.Date).ThenBy(d => d.SupplierName, StringComparer.OrdinalIgnoreCase))
        {
            var key = FactsOf(document).Key;
            var rejected = month.Chose(key, Gstr2bChoiceKind.RejectInIms);
            var amended = amendedIn.GetValueOrDefault(document);

            if (pairs.TryGetValue(document, out var pairing))
            {
                var exact = Gstr2bMatching.Agrees(document, pairing.Purchase) && !pairing.NumberDiffers;
                var kind = exact || !document.CreditAvailable ? Gstr2bMatchKind.Matched : Gstr2bMatchKind.PartlyMatched;
                var keepMine = kind == Gstr2bMatchKind.PartlyMatched && month.Chose(key, Gstr2bChoiceKind.KeepMine);
                var (claim, cess) = !document.CreditAvailable || rejected ? (default(GstHeads), 0m)
                    : LessEarlierVersion(document.IsCreditNote ? Taken(document) : Lower(document, pairing.Purchase), statement, document);
                items.Add(new Gstr2bItem(kind, document, pairing.Purchase)
                {
                    Settled = kind == Gstr2bMatchKind.Matched || keepMine || amended != null,
                    Choice = keepMine ? Gstr2bChoiceKind.KeepMine : null,
                    NumberDiffers = pairing.NumberDiffers,
                    Linked = pairing.Linked,
                    AmendedIn = amended,
                    Claim = claim,
                    ClaimCess = cess,
                });
            }
            else
            {
                var kind = document.CreditAvailable ? Gstr2bMatchKind.MissingInBooks : Gstr2bMatchKind.Matched;
                // A credit note in GSTR-2B takes its credit away whether or not the books have it yet.
                var (claim, cess) = document.IsCreditNote && document.CreditAvailable && !rejected
                    ? LessEarlierVersion(Taken(document), statement, document)
                    : (default(GstHeads), 0m);
                items.Add(new Gstr2bItem(kind, document, null)
                {
                    Settled = kind == Gstr2bMatchKind.Matched || rejected || amended != null,
                    Choice = rejected ? Gstr2bChoiceKind.RejectInIms : null,
                    AmendedIn = amended,
                    Claim = claim,
                    ClaimCess = cess,
                });
            }
        }

        var previous = _statements.Where(s => s.PeriodEnd < statement.PeriodStart).MaxBy(s => s.PeriodStart);
        var carried = previous?.Choices.Where(c => c.Kind == Gstr2bChoiceKind.Wait).Select(c => c.Key).ToHashSet() ?? [];
        foreach (var purchase in _inDateOrder)
        {
            var key = Gstr2bMatching.KeyOf(purchase.Expense);
            var inPeriod = purchase.Date >= statement.PeriodStart.Date && purchase.Date <= statement.PeriodEnd.Date;
            var isCarried = !inPeriod && carried.Contains(key);
            if ((!inPeriod && !isCarried) || _pairedAnywhere.Contains(purchase.Expense.Id))
                continue;

            var waiting = month.Chose(key, Gstr2bChoiceKind.Wait);
            items.Add(new Gstr2bItem(Gstr2bMatchKind.MissingInGstr2b, null, purchase)
            {
                Settled = waiting,
                Choice = waiting ? Gstr2bChoiceKind.Wait : null,
                Carried = isCarried,
            });
        }

        var earlierVersions = new Dictionary<Gstr2bDocument, Gstr2bDocument>(ReferenceEqualityComparer.Instance);
        foreach (var document in statement.Documents)
        {
            if (EarlierVersion(statement, document) is { } found)
                earlierVersions[document] = found.Document;
        }

        return new Gstr2bMatchResult(statement, items, earlierVersions);
    }

    /// <summary>Pairs each document of a GSTR-2B with a purchase: the one the business linked, then one with the same supplier and number, then one with the same supplier, date and amounts whose number differs only in how it is written.</summary>
    private Dictionary<Gstr2bDocument, Pairing> Pair(Month month, IReadOnlySet<string> pairedBefore)
    {
        var statement = month.Statement;
        var linkedElsewhere = new HashSet<string>();
        foreach (var other in _months.Values.Where(m => m.Statement != statement))
            linkedElsewhere.UnionWith(other.LinkedIds);
        var used = new HashSet<string>();
        var pairs = new Dictionary<Gstr2bDocument, Pairing>(ReferenceEqualityComparer.Instance);

        foreach (var document in statement.Documents)
        {
            if (month.LastLink.TryGetValue(FactsOf(document).Key, out var link) && link is { ExpenseId: { } id }
                && _byId.TryGetValue(id, out var linked) && used.Add(id))
                pairs[document] = new Pairing(linked, false, true);
        }

        bool Free(Gstr2bDocument document, Gstr2bPurchase purchase) =>
            !used.Contains(purchase.Expense.Id) && !linkedElsewhere.Contains(purchase.Expense.Id) && !month.Unmatched.Contains((FactsOf(document).Key, purchase.Expense.Id))
            && (IsAmendment(document) || !pairedBefore.Contains(purchase.Expense.Id));

        foreach (var document in statement.Documents.Where(d => !pairs.ContainsKey(d) && d.SupplierGstin.Length > 0))
        {
            var gstin = FactsOf(document).Gstin;
            // An amendment that renumbers a document still belongs to the purchase recorded under the number it had.
            string[] numbers = IsAmendment(document) && document.OriginalNumber is { } original ? [document.Number, original] : [document.Number];
            var best = numbers.SelectMany(n => _byNumber[(gstin, Gstr2bMatching.StrictNumber(n))]).Distinct()
                .Where(p => Free(document, p))
                .OrderBy(p => Math.Abs(p.Taxable - document.Taxable) + Math.Abs(p.Tax - document.Tax))
                .ThenBy(p => Math.Abs((p.Date - document.Date).Days))
                .FirstOrDefault();
            if (best != null && used.Add(best.Expense.Id))
                pairs[document] = new Pairing(best, false, false);
        }

        foreach (var document in statement.Documents.Where(d => !pairs.ContainsKey(d) && d.SupplierGstin.Length > 0))
        {
            var loose = Gstr2bMatching.LooseNumber(document.Number);
            var best = _byDay[(FactsOf(document).Gstin, document.Date.Date)]
                .FirstOrDefault(p => p.Loose == loose && Gstr2bMatching.Agrees(document, p.Purchase) && Free(document, p.Purchase)).Purchase;
            if (best != null && used.Add(best.Expense.Id))
                pairs[document] = new Pairing(best, true, false);
        }

        return pairs;
    }

    /// <summary>The credit on a matched document: the lower of the two figures, by head as that side gives them.</summary>
    private static (GstHeads Heads, decimal Cess) Lower(Gstr2bDocument d, Gstr2bPurchase p) =>
        p.Tax < d.Tax
            ? (new GstHeads(p.Igst, p.Cgst, p.Sgst), p.Cess)
            : (new GstHeads(d.Igst, d.Cgst, d.Sgst), d.Cess);

    private static (GstHeads Heads, decimal Cess) Taken(Gstr2bDocument d) =>
        (new GstHeads(-d.Igst, -d.Cgst, -d.Sgst), -d.Cess);

    /// <summary>True for a document from GSTR-2B's amendment tables, which changes a document an earlier GSTR-2B gave.</summary>
    private static bool IsAmendment(Gstr2bDocument d) => d.Section is "b2ba" or "cdnra" or "isda" or "ecoma";

    /// <summary>For an amendment, the version of its document the latest earlier GSTR-2B gave, with that GSTR-2B; null for any other document.</summary>
    private (Gstr2bStatement Statement, Gstr2bDocument Document)? EarlierVersion(Gstr2bStatement statement, Gstr2bDocument document)
    {
        if (!IsAmendment(document))
            return null;

        var gstin = FactsOf(document).Gstin;
        var numbers = new[] { document.Number, document.OriginalNumber ?? document.Number }.Select(Gstr2bMatching.StrictNumber).ToHashSet();
        foreach (var earlier in _newestFirst.Where(m => m.Statement.PeriodEnd < statement.PeriodStart))
        {
            int last = -1;
            foreach (var number in numbers)
            {
                if (earlier.LastByNumber.TryGetValue((document.Kind, gstin, number), out int at) && at > last)
                    last = at;
            }

            if (last >= 0)
                return (earlier.Statement, earlier.Statement.Documents[last]);
        }

        return null;
    }

    /// <summary>An amendment's credit less what the version an earlier GSTR-2B gave claimed there, as GSTR-2B counts only the difference; any other document's credit as it is.</summary>
    private (GstHeads Heads, decimal Cess) LessEarlierVersion((GstHeads Heads, decimal Cess) claim, Gstr2bStatement statement, Gstr2bDocument document)
    {
        if (EarlierVersion(statement, document) is not { } found)
            return claim;

        var (earlier, version) = found;
        var rejected = _months[earlier].Chose(FactsOf(version).Key, Gstr2bChoiceKind.RejectInIms);
        var (heads, cess) = !version.CreditAvailable || rejected ? (default(GstHeads), 0m)
            : version.IsCreditNote ? Taken(version)
            : _pairings[earlier].TryGetValue(version, out var pairing) ? Lower(version, pairing.Purchase)
            : (default(GstHeads), 0m);
        return (claim.Heads - heads, claim.Cess - cess);
    }
}
