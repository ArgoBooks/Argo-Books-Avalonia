using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Matches imported bank statement lines against recorded book entries (expenses, revenue,
/// invoices, payments). Matching is deterministic and runs locally.
/// </summary>
public class BankMatchingService
{
    // Score weights. amount(0.6) + date(0.3) + description(0.1) = 1.0 maximum.
    private const double AmountExactScore = 0.6;
    private const double AmountToleranceScore = 0.4;
    private const double DateMaxScore = 0.3;
    private const double DescMaxScore = 0.1;

    private static readonly HashSet<string> NoiseTokens =
    [
        "pos", "ach", "debit", "credit", "card", "purchase", "payment", "pmt", "ref",
        "reference", "transaction", "txn", "visa", "mastercard", "amex", "eft", "online",
        "pre", "auth", "authorized", "withdrawal", "deposit", "transfer", "the", "and", "inc", "llc", "ltd"
    ];

    #region Deterministic matching

    public const string StripePayoutIgnoreReason = "Stripe payout (already imported)";

    public const string ShopifyPayoutIgnoreReason = "Shopify payout (already imported)";

    public const string SquarePayoutIgnoreReason = "Square payout (already imported)";

    /// <summary>
    /// Runs deterministic matching over the lines, auto-confirming unambiguous high-confidence
    /// matches and surfacing the rest as suggestions. Mutates the matched book records' flags.
    /// </summary>
    public BankMatchingResult MatchDeterministic(IReadOnlyList<BankStatementLine> lines, CompanyData data, BankMatchingOptions options)
    {
        var result = new BankMatchingResult { Lines = lines.ToList() };

        ReleaseStaleMatches(result.Lines, data);
        ReconnectRestoredRecords(result.Lines, data);
        AutoIgnoreStripePayouts(result.Lines, data, options);
        AutoIgnoreShopifyPayouts(result.Lines, data, options);
        AutoIgnoreSquarePayouts(result.Lines, data, options);
        Integrations.SallaPayouts.AutoIgnore(result.Lines, data);

        // All in-scope book records, aligned to bank sign convention, that aren't already matched.
        var records = new RecordsByAmount(UnmatchedRecordRefs(data, options.Scope));

        // A UTR names one payment, so its lines settle before amounts can hand their records to other lines; only Indian books are searched, as elsewhere a 12-digit number is usually a policy or account number.
        var byUtr = India.IndiaCompany.Is(data) ? RecordsByUtr(data) : [];
        foreach (var line in result.Lines)
        {
            if (line.MatchStatus is BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored || byUtr.Count == 0)
                continue;
            if (MatchByUtr(line, byUtr, records, options) is not { } named || !ConfirmMatch(line, named, data))
                continue;
            records.Remove(named.RecordType, named.RecordId);
            result.AutoMatchedCount++;
        }

        // A Czech payer writes the invoice's number as the variable symbol, which names the invoice more surely than an amount and a date can.
        var byVariableSymbol = result.Lines.Any(l => l.VariableSymbol != null) ? RecordsByVariableSymbol(data) : [];
        var namedByVariableSymbol = new Dictionary<string, List<BankMatchCandidate>>(StringComparer.Ordinal);
        foreach (var line in result.Lines)
        {
            if (line.MatchStatus is BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored || line.Amount <= 0
                || line.VariableSymbol is not { } symbol || !byVariableSymbol.TryGetValue(symbol, out var invoices))
                continue;
            var (match, named) = MatchByVariableSymbol(line, invoices, records, options);
            if (match != null && ConfirmMatch(line, match, data))
            {
                records.Remove(match.RecordType, match.RecordId);
                result.AutoMatchedCount++;
                continue;
            }
            namedByVariableSymbol[line.Id] = named;
        }

        foreach (var line in result.Lines)
        {
            if (line.MatchStatus is BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored)
                continue;

            var candidates = ScoreCandidates(line, records.Near(line.Amount, options.AmountTolerance), options);
            // A line whose symbol names an invoice belongs to that invoice, so its records come first and nothing else is matched to it without the user.
            var namesInvoice = namedByVariableSymbol.TryGetValue(line.Id, out var namedCandidates);
            if (namesInvoice)
            {
                var stillOpen = namedCandidates!.Where(c => records.Find(c.RecordType, c.RecordId) != null).ToList();
                candidates = [.. stillOpen, .. candidates.Where(c => !stillOpen.Any(n => n.RecordType == c.RecordType && n.RecordId == c.RecordId))];
            }

            if (candidates.Count == 0)
            {
                line.MatchStatus = BankLineMatchStatus.Unmatched;
                result.UnmatchedLineCount++;
                continue;
            }

            var best = candidates[0];
            var gap = candidates.Count > 1 ? best.Confidence - candidates[1].Confidence : 1.0;

            if (best.Confidence >= options.AutoMatchThreshold && gap >= options.AutoMatchAmbiguityGap && !namesInvoice)
            {
                best.IsAutoMatch = true;
                ConfirmMatch(line, best, data);
                records.Remove(best.RecordType, best.RecordId);
                result.AutoMatchedCount++;
            }
            else if (best.Confidence >= options.SuggestThreshold)
            {
                line.MatchStatus = BankLineMatchStatus.Suggested;
                result.CandidatesByLineId[line.Id] = candidates.Where(c => c.Confidence >= options.SuggestThreshold).ToList();
                result.SuggestedCount++;
            }
            else
            {
                line.MatchStatus = BankLineMatchStatus.Unmatched;
                result.UnmatchedLineCount++;
            }
        }

        // Reverse view: in-scope book records still unmatched (possibly missing from the statement).
        var stillUnmatched = UnmatchedRecordRefs(data, options.Scope);
        FlagDuplicates(stillUnmatched, options.DateWindowDays);
        result.UnmatchedBookRecords = stillUnmatched;

        return result;
    }

    /// <summary>The unmatched records ordered by amount, so each line scores only those whose amount can match it rather than every record in the books.</summary>
    private sealed class RecordsByAmount
    {
        private readonly List<BookRecordRef> _records;
        private readonly int[] _byAmount;
        private readonly decimal[] _sortedAmounts;
        private readonly bool[] _removed;
        private readonly Dictionary<(BookRecordType Type, string Id), List<int>> _byKey = [];

        public RecordsByAmount(List<BookRecordRef> records)
        {
            _records = records;
            _byAmount = Enumerable.Range(0, records.Count).OrderBy(i => records[i].Amount).ToArray();
            _sortedAmounts = _byAmount.Select(i => records[i].Amount).ToArray();
            _removed = new bool[records.Count];
            for (var i = 0; i < records.Count; i++)
            {
                var key = (records[i].Type, records[i].Id);
                if (!_byKey.TryGetValue(key, out var indices))
                    _byKey[key] = indices = [];
                indices.Add(i);
            }
        }

        /// <summary>The records within <paramref name="tolerance"/> of the amount, in the books' own order, which decides between equally good candidates.</summary>
        public List<BookRecordRef> Near(decimal amount, decimal tolerance)
        {
            var found = new List<int>();
            tolerance = Math.Max(0m, tolerance);
            for (var k = FirstAtLeast(amount - tolerance); k < _sortedAmounts.Length && _sortedAmounts[k] <= amount + tolerance; k++)
            {
                if (!_removed[_byAmount[k]])
                    found.Add(_byAmount[k]);
            }
            found.Sort();
            return found.ConvertAll(i => _records[i]);
        }

        /// <summary>The record with this type and id that no line has taken yet, or null.</summary>
        public BookRecordRef? Find(BookRecordType type, string id)
        {
            if (!_byKey.TryGetValue((type, id), out var indices))
                return null;
            foreach (var i in indices)
            {
                if (!_removed[i])
                    return _records[i];
            }
            return null;
        }

        public void Remove(BookRecordType type, string id)
        {
            if (_byKey.TryGetValue((type, id), out var indices))
                foreach (var i in indices)
                    _removed[i] = true;
        }

        private int FirstAtLeast(decimal value)
        {
            int low = 0, high = _sortedAmounts.Length;
            while (low < high)
            {
                var mid = (low + high) / 2;
                if (_sortedAmounts[mid] < value) low = mid + 1;
                else high = mid;
            }
            return low;
        }
    }

    /// <summary>The records each UTR stands for, best first: a payment's own record, then the sale it paid, which usually stands in for it.</summary>
    private static Dictionary<string, List<(BookRecordType Type, string Id)>> RecordsByUtr(CompanyData data)
    {
        var byUtr = new Dictionary<string, List<(BookRecordType, string)>>(StringComparer.Ordinal);
        void Add(string? reference, BookRecordType type, string? id)
        {
            if (string.IsNullOrEmpty(id) || India.UpiReferences.Clean(reference) is not { } utr)
                return;
            if (!byUtr.TryGetValue(utr, out var keys))
                byUtr[utr] = keys = [];
            keys.Add((type, id));
        }

        var salesByInvoice = data.Revenues.Where(r => !string.IsNullOrEmpty(r.InvoiceId) && !r.IsKeptDeposit).ToLookup(r => r.InvoiceId!);
        foreach (var payment in data.Payments.Where(p => !p.IsCreditNote))
        {
            Add(payment.ReferenceNumber, BookRecordType.Payment, PaymentGroups.RecordIdOf(payment));
            if (!string.IsNullOrEmpty(payment.RevenueId))
                Add(payment.ReferenceNumber, BookRecordType.Revenue, payment.RevenueId);
            foreach (var sale in salesByInvoice[payment.InvoiceId])
                Add(payment.ReferenceNumber, BookRecordType.Revenue, sale.Id);
        }
        foreach (var revenue in data.Revenues)
            Add(revenue.ReferenceNumber, BookRecordType.Revenue, revenue.Id);
        foreach (var expense in data.Expenses)
            Add(expense.ReferenceNumber, BookRecordType.Expense, expense.Id);
        return byUtr;
    }

    /// <summary>The unmatched record a UTR in the line's description names, when its amount is the line's.</summary>
    private static BankMatchCandidate? MatchByUtr(
        BankStatementLine line, Dictionary<string, List<(BookRecordType Type, string Id)>> byUtr, RecordsByAmount records, BankMatchingOptions options)
    {
        foreach (var utr in India.UpiReferences.InText(line.Description))
        {
            if (!byUtr.TryGetValue(utr, out var keys))
                continue;
            foreach (var (type, id) in keys)
            {
                if (records.Find(type, id) is not { } record || Math.Abs(line.Amount - record.Amount) > Math.Max(0m, options.AmountTolerance))
                    continue;
                return new BankMatchCandidate
                {
                    LineId = line.Id,
                    RecordType = record.Type,
                    RecordId = record.Id,
                    RecordDescription = record.Description,
                    RecordDate = record.Date,
                    RecordAmount = record.Amount,
                    Confidence = 1.0,
                    Reason = MatchReason.UpiReference,
                    IsAutoMatch = true
                };
            }
        }
        return null;
    }

    /// <summary>For each variable symbol, the records of each issued invoice whose number gives that symbol, best first: its payments, its sale, then the invoice itself.</summary>
    private static Dictionary<string, List<List<(BookRecordType Type, string Id)>>> RecordsByVariableSymbol(CompanyData data)
    {
        var bySymbol = new Dictionary<string, List<List<(BookRecordType Type, string Id)>>>(StringComparer.Ordinal);
        var paymentsByInvoice = data.Payments.Where(p => !p.IsCreditNote && !p.IsRefund).ToLookup(p => p.InvoiceId);
        var salesByInvoice = data.Revenues.Where(r => !string.IsNullOrEmpty(r.InvoiceId) && !r.IsKeptDeposit).ToLookup(r => r.InvoiceId!);
        foreach (var invoice in data.Invoices)
        {
            if (invoice.Status is InvoiceStatus.Draft or InvoiceStatus.Cancelled || string.IsNullOrEmpty(invoice.Id)
                || Czech.QrPlatba.VariableSymbol(invoice.InvoiceNumber) is not { } symbol)
                continue;
            var keys = new List<(BookRecordType Type, string Id)>();
            keys.AddRange(paymentsByInvoice[invoice.Id].Select(p => (BookRecordType.Payment, PaymentGroups.RecordIdOf(p))));
            keys.AddRange(salesByInvoice[invoice.Id].Select(r => (BookRecordType.Revenue, r.Id)));
            keys.Add((BookRecordType.Invoice, invoice.Id));
            if (!bySymbol.TryGetValue(symbol, out var invoices))
                bySymbol[symbol] = invoices = [];
            invoices.Add(keys);
        }
        return bySymbol;
    }

    /// <summary>The record to match when exactly one invoice with the line's symbol has an unmatched record of the line's amount; otherwise the records to offer, as a part payment, an overpayment or a symbol two invoices share.</summary>
    private static (BankMatchCandidate? Match, List<BankMatchCandidate> Named) MatchByVariableSymbol(
        BankStatementLine line, List<List<(BookRecordType Type, string Id)>> invoices, RecordsByAmount records, BankMatchingOptions options)
    {
        var tolerance = Math.Max(0m, options.AmountTolerance);
        var open = invoices
            .Select(keys => keys.Select(k => records.Find(k.Type, k.Id)).OfType<BookRecordRef>().ToList())
            .Where(found => found.Count > 0)
            .ToList();
        var exact = open
            .Select(found => found.FirstOrDefault(r => Math.Abs(line.Amount - r.Amount) <= tolerance))
            .OfType<BookRecordRef>()
            .ToList();
        if (exact.Count == 1)
            return (VariableSymbolCandidate(line, exact[0], isAutoMatch: true), []);

        var offered = exact.Count > 1 ? exact : open.Select(found => found[0]).ToList();
        return (null, offered.Select(r => VariableSymbolCandidate(line, r, isAutoMatch: false)).ToList());
    }

    private static BankMatchCandidate VariableSymbolCandidate(BankStatementLine line, BookRecordRef record, bool isAutoMatch) => new()
    {
        LineId = line.Id,
        RecordType = record.Type,
        RecordId = record.Id,
        RecordDescription = record.Description,
        RecordDate = record.Date,
        RecordAmount = record.Amount,
        Confidence = 1.0,
        Reason = MatchReason.VariableSymbol,
        IsAutoMatch = isAutoMatch
    };

    /// <summary>
    /// Puts a Matched line back to Unmatched when its record no longer points back at it: the
    /// record was deleted, its id was reused by a new record after an undo restored the id
    /// counters, or the record is flagged to a different line. Matching skips Matched lines, so
    /// without this such a line would stay Matched for good.
    /// </summary>
    private void ReleaseStaleMatches(List<BankStatementLine> lines, CompanyData data)
    {
        var released = false;
        foreach (var line in lines)
        {
            if (line.MatchStatus != BankLineMatchStatus.Matched) continue;

            // A flag with no line id can't be checked against the line, so it is trusted.
            if (line.MatchedRecordType is { } type && line.MatchedRecordId is { } id &&
                GetRecordMatchFlags(data, type, id) is { Matched: true } flags &&
                (flags.LineId == null || flags.LineId == line.Id))
                continue;

            RejectMatch(line);
            released = true;
        }

        if (released) data.MarkAsModified();
    }

    /// <summary>
    /// A record still flagged to a line that no longer names it, which is what undoing the record's
    /// delete leaves, takes the line back while the line is free, and otherwise lets go of the flag.
    /// Matching skips flagged records, so without this the record would stay matched to nothing.
    /// </summary>
    private void ReconnectRestoredRecords(List<BankStatementLine> lines, CompanyData data)
    {
        var lineById = new Dictionary<string, BankStatementLine>(StringComparer.Ordinal);
        foreach (var line in lines)
            if (!string.IsNullOrEmpty(line.Id)) lineById.TryAdd(line.Id, line);

        var flagged = data.Expenses.Select(e => (BookRecordType.Expense, e.Id, e.BankMatched, e.BankMatchedLineId, e.BankMatchedDate))
            .Concat(data.Revenues.Select(r => (BookRecordType.Revenue, r.Id, r.BankMatched, r.BankMatchedLineId, r.BankMatchedDate)))
            .Concat(data.Invoices.Select(i => (BookRecordType.Invoice, i.Id, i.BankMatched, i.BankMatchedLineId, i.BankMatchedDate)))
            .Concat(data.Payments.GroupBy(PaymentGroups.RecordIdOf).Select(g => g.First()).Select(p => (BookRecordType.Payment, PaymentGroups.RecordIdOf(p), p.BankMatched, p.BankMatchedLineId, p.BankMatchedDate)))
            .Concat(data.SalesTaxFilings.Select(f => (BookRecordType.SalesTaxFiling, f.Id, f.BankMatched, f.BankMatchedLineId, f.BankMatchedDate)))
            .Concat(data.OwnerMoney.Select(o => (BookRecordType.OwnerMoney, o.Id, o.BankMatched, o.BankMatchedLineId, o.BankMatchedDate)))
            .Concat(data.LoanEntries.Select(l => (BookRecordType.Loan, l.Id, l.BankMatched, l.BankMatchedLineId, l.BankMatchedDate)))
            .Where(r => r.BankMatched && r.BankMatchedLineId != null)
            .ToList();

        var changed = false;
        foreach (var (type, id, _, lineId, matchedDate) in flagged)
        {
            if (!lineById.TryGetValue(lineId!, out var line)) continue;
            if (line.MatchStatus == BankLineMatchStatus.Matched && line.MatchedRecordType == type && line.MatchedRecordId == id) continue;

            if (line.MatchStatus is BankLineMatchStatus.Unmatched or BankLineMatchStatus.Suggested)
            {
                line.MatchStatus = BankLineMatchStatus.Matched;
                line.MatchedRecordType = type;
                line.MatchedRecordId = id;
                line.MatchedDate = matchedDate ?? DateTime.UtcNow;
                line.MatchConfidence = 1.0;
            }
            else
            {
                SetRecordMatchState(data, type, id, matched: false, null, null);
            }
            changed = true;
        }

        if (changed) data.MarkAsModified();
    }

    /// <summary>A payout an integration imported, with its amount in the smallest unit of its currency.</summary>
    private sealed record RememberedPayout(string Id, long AmountCents, string? Currency, DateTime Date);

    private static void AutoIgnoreStripePayouts(List<BankStatementLine> lines, CompanyData data, BankMatchingOptions options) =>
        AutoIgnorePayouts(lines, data, options,
            data.Settings.Integrations.Stripe.ImportedPayouts.Select(p => new RememberedPayout(p.StripePayoutId, p.AmountCents, p.Currency, p.Date)).ToList(),
            StripePayoutIgnoreReason, l => l.StripePayoutId, (l, id) => l.StripePayoutId = id);

    private static void AutoIgnoreShopifyPayouts(List<BankStatementLine> lines, CompanyData data, BankMatchingOptions options) =>
        AutoIgnorePayouts(lines, data, options,
            data.Settings.Integrations.Shopify.ImportedPayouts.Select(p => new RememberedPayout(p.PayoutId, p.AmountCents, p.Currency, p.Date)).ToList(),
            ShopifyPayoutIgnoreReason, l => l.ShopifyPayoutId, (l, id) => l.ShopifyPayoutId = id);

    private static void AutoIgnoreSquarePayouts(List<BankStatementLine> lines, CompanyData data, BankMatchingOptions options) =>
        AutoIgnorePayouts(lines, data, options,
            (data.Settings.Integrations.SquareIfUsed?.ImportedPayouts ?? []).Select(p => new RememberedPayout(p.PayoutId, p.AmountCents, p.Currency, p.ArrivalDate)).ToList(),
            SquarePayoutIgnoreReason, l => l.SquarePayoutId, (l, id) => l.SquarePayoutId = id);

    /// <summary>
    /// Auto-ignores deposits that are an already-imported payout (amount within one minor
    /// unit, a cent or a yen, OR 1%, date within DateWindowDays), so they aren't double-counted
    /// against a book record. A payout accounts for one deposit, the closest by date and then by
    /// amount, and the line keeps the payout's id so a later run can't spend the same payout on
    /// another deposit.
    /// </summary>
    private static void AutoIgnorePayouts(
        List<BankStatementLine> lines, CompanyData data, BankMatchingOptions options, List<RememberedPayout> payouts,
        string reason, Func<BankStatementLine, string?> payoutIdOf, Action<BankStatementLine, string> setPayoutId)
    {
        if (payouts.Count == 0) return;
        var companyCurrency = data.Settings.Localization.Currency;

        var spent = lines
            .Where(l => l.MatchStatus == BankLineMatchStatus.Ignored && payoutIdOf(l) != null)
            .Select(l => payoutIdOf(l)!)
            .ToHashSet(StringComparer.Ordinal);

        // Lines ignored before the payout id was recorded claim a payout first, so a file saved by
        // an older version doesn't spend that payout again on a different deposit.
        var pairs = new List<(BankStatementLine Line, RememberedPayout Payout, bool Legacy, double Days, long CentsOff)>();
        foreach (var line in lines)
        {
            var legacy = line.MatchStatus == BankLineMatchStatus.Ignored && payoutIdOf(line) == null &&
                         line.IgnoreReason == reason;
            var open = line.Amount > 0 &&
                       line.MatchStatus is not (BankLineMatchStatus.Matched or BankLineMatchStatus.Ignored);
            if (!legacy && !open) continue;

            foreach (var payout in payouts)
            {
                if (!spent.Contains(payout.Id) && PayoutFit(line, payout, companyCurrency, options) is { } fit)
                    pairs.Add((line, payout, legacy, fit.Days, fit.CentsOff));
            }
        }

        var claimed = new HashSet<BankStatementLine>();
        foreach (var (line, payout, legacy, _, _) in pairs
                     .OrderBy(p => p.Legacy ? 0 : 1).ThenBy(p => p.Days).ThenBy(p => p.CentsOff))
        {
            if (claimed.Contains(line) || !spent.Add(payout.Id)) continue;

            claimed.Add(line);
            setPayoutId(line, payout.Id);
            if (legacy) continue;

            line.MatchStatus = BankLineMatchStatus.Ignored;
            line.IgnoreReason = reason;
        }
    }

    private static (double Days, long CentsOff)? PayoutFit(
        BankStatementLine line, RememberedPayout payout, string companyCurrency,
        BankMatchingOptions options)
    {
        var currency = string.IsNullOrWhiteSpace(payout.Currency) ? companyCurrency : payout.Currency;
        var lineUnits = Integrations.ArgoMoney.ToMinorUnits(line.Amount, currency);
        var diff = Math.Abs(payout.AmountCents - lineUnits);
        var within = diff <= 1 || diff <= (long)Math.Round(Math.Abs(payout.AmountCents) * 0.01);
        var days = Math.Abs((payout.Date.Date - line.Date.Date).TotalDays);
        return within && days <= options.DateWindowDays ? (days, diff) : null;
    }

    /// <summary>
    /// Returns ranked match candidates (≥ SuggestThreshold) for a single line against the
    /// currently unmatched, in-scope book records. Pure: does not mutate anything.
    /// </summary>
    public List<BankMatchCandidate> FindCandidates(BankStatementLine line, CompanyData data, BankMatchingOptions options)
    {
        var records = UnmatchedRecordRefs(data, options.Scope);
        return ScoreCandidates(line, records, options)
            .Where(c => c.Confidence >= options.SuggestThreshold)
            .ToList();
    }

    /// <summary>
    /// Returns every in-scope book record paired with whether it is currently matched to a bank line.
    /// Reads the live BankMatched flags, so it reflects manual matches made during the session. Used to
    /// build the books-side month overview (matched vs total per month).
    /// </summary>
    public List<(BookRecordRef Record, bool IsMatched)> GetBookRecordsWithStatus(CompanyData data, BankMatchingOptions options) =>
        BuildRecordRefs(data, options.Scope);

    /// <summary>
    /// Returns all unmatched, in-scope records the user can manually pick to match a line,
    /// filtered to the line's direction: each record's amount is already signed the way its money
    /// moves, so a refund payment is money out and a refunded sales tax return is money in. Not scored.
    /// </summary>
    public List<BankMatchCandidate> GetManualMatchOptions(BankStatementLine line, CompanyData data, BankMatchingOptions options)
    {
        return UnmatchedRecordRefs(data, options.Scope)
            .Where(r => line.Amount == 0 || r.Amount == 0 || Math.Sign(r.Amount) == Math.Sign(line.Amount))
            .OrderByDescending(r => r.Date)
            .Select(r => new BankMatchCandidate
            {
                LineId = line.Id,
                RecordType = r.Type,
                RecordId = r.Id,
                RecordDescription = r.Description,
                RecordDate = r.Date,
                RecordAmount = r.Amount,
                Reason = MatchReason.Manual
            })
            .ToList();
    }

    /// <summary>A line that names its currency, as a Wise or Qonto line does, matches only records in that currency.</summary>
    private static bool SameCurrency(BankStatementLine line, BookRecordRef record) =>
        string.IsNullOrWhiteSpace(line.Currency) || string.IsNullOrWhiteSpace(record.Currency)
        || string.Equals(line.Currency, record.Currency, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Scores every amount-compatible record against a line and returns candidates ranked best-first.
    /// </summary>
    private static List<BankMatchCandidate> ScoreCandidates(BankStatementLine line, IEnumerable<BookRecordRef> records, BankMatchingOptions options)
    {
        var candidates = new List<BankMatchCandidate>();
        foreach (var record in records)
        {
            if (!SameCurrency(line, record))
                continue;
            var amountDiff = Math.Abs(line.Amount - record.Amount);
            double amountScore;
            if (amountDiff == 0m) amountScore = AmountExactScore;
            else if (amountDiff <= options.AmountTolerance) amountScore = AmountToleranceScore;
            else continue; // amount must match (exactly or within tolerance)

            var daysApart = Math.Abs((line.Date.Date - record.Date.Date).TotalDays);
            if (daysApart > options.DateWindowDays && amountScore < AmountExactScore)
                continue; // outside window and not an exact-amount hit
            var dateScore = daysApart <= options.DateWindowDays
                ? DateMaxScore * (1 - daysApart / Math.Max(1, options.DateWindowDays))
                : 0;

            var descScore = DescMaxScore * Similarity(NormalizeDescription(line.Description), NormalizeDescription(record.Description));

            var confidence = amountScore + dateScore + descScore;

            candidates.Add(new BankMatchCandidate
            {
                LineId = line.Id,
                RecordType = record.Type,
                RecordId = record.Id,
                RecordDescription = record.Description,
                RecordDate = record.Date,
                RecordAmount = record.Amount,
                Confidence = Math.Round(confidence, 4),
                Reason = DetermineReason(amountScore, daysApart, descScore)
            });
        }

        // Rank best first; for money-in ties prefer Payment over Invoice to avoid double counting.
        return candidates
            .OrderByDescending(c => c.Confidence)
            .ThenBy(c => RecordTypeRank(c.RecordType, line.Amount))
            .ToList();
    }

    private static int RecordTypeRank(BookRecordType type, decimal lineAmount)
    {
        // For money-in lines, rank Payment ahead of Invoice (payments are the actual cash event), and a sale ahead of owner money and loans.
        if (lineAmount > 0)
            return type switch
            {
                BookRecordType.Payment => 0,
                BookRecordType.Revenue => 1,
                BookRecordType.OwnerMoney => 2,
                BookRecordType.Loan => 3,
                BookRecordType.Invoice => 4,
                _ => 5
            };
        return 0;
    }

    private static MatchReason DetermineReason(double amountScore, double daysApart, double descScore)
    {
        var amountExact = amountScore >= AmountExactScore;
        if (amountExact && daysApart <= 1) return MatchReason.ExactAmountAndDate;
        if (amountExact && descScore > 0) return MatchReason.ExactAmountFuzzyDesc;
        return MatchReason.AmountWithinWindow;
    }

    private static void FlagDuplicates(List<BookRecordRef> records, int dateWindowDays)
    {
        // Group by amount first so we only compare records that could possibly be duplicates,
        // then compare within each (typically tiny) group by date proximity.
        foreach (var group in records.GroupBy(r => r.Amount).Where(g => g.Count() > 1))
        {
            var byDate = group.OrderBy(r => r.Date).ToList();
            for (int i = 0; i < byDate.Count; i++)
            {
                for (int j = i + 1; j < byDate.Count; j++)
                {
                    var daysApart = (byDate[j].Date.Date - byDate[i].Date.Date).TotalDays;
                    if (daysApart > dateWindowDays) break; // sorted by date: no later record can be closer
                    byDate[i].IsPossibleDuplicate = true;
                    byDate[j].IsPossibleDuplicate = true;
                }
            }
        }
    }

    #endregion

    #region Confirm / reject / unlink

    /// <summary>
    /// Confirms a candidate as the match for a line, setting the persisted flag on the book record.
    /// Returns false, changing nothing, when the record is already matched to a different line: one
    /// record backing two lines lets unlinking either clear the flag the other still relies on.
    /// </summary>
    public bool ConfirmMatch(BankStatementLine line, BankMatchCandidate candidate, CompanyData data)
    {
        if (GetRecordMatchFlags(data, candidate.RecordType, candidate.RecordId) is { Matched: true } flags &&
            flags.LineId != line.Id)
            return false;

        // If the line was already matched to a different record, release that record first so it
        // doesn't stay flagged as matched (which would orphan it in the unmatched view).
        if (line.MatchedRecordType is { } prevType && line.MatchedRecordId is { } prevId &&
            (prevType != candidate.RecordType || prevId != candidate.RecordId))
        {
            SetRecordMatchState(data, prevType, prevId, matched: false, null, null);
        }

        line.MatchStatus = BankLineMatchStatus.Matched;
        line.MatchedRecordType = candidate.RecordType;
        line.MatchedRecordId = candidate.RecordId;
        line.MatchedDate = DateTime.UtcNow;
        line.MatchConfidence = candidate.Confidence;

        SetRecordMatchState(data, candidate.RecordType, candidate.RecordId, matched: true, line.Id, line.Date);
        data.MarkAsModified();
        return true;
    }

    /// <summary>Marks a line as unmatched without touching any book record (rejects suggestions).</summary>
    public void RejectMatch(BankStatementLine line)
    {
        line.MatchStatus = BankLineMatchStatus.Unmatched;
        line.MatchedRecordType = null;
        line.MatchedRecordId = null;
        line.MatchedDate = null;
        line.MatchConfidence = 0;
    }

    /// <summary>Unlinks a confirmed match, clearing the flag on the previously matched book record.</summary>
    public void UnlinkMatch(BankStatementLine line, CompanyData data)
    {
        if (line.MatchedRecordType is { } type && line.MatchedRecordId is { } id)
        {
            SetRecordMatchState(data, type, id, matched: false, null, null);
            data.MarkAsModified();
        }
        RejectMatch(line);
    }

    private static void SetRecordMatchState(CompanyData data, BookRecordType type, string id, bool matched, string? lineId, DateTime? lineDate)
    {
        var date = matched ? (DateTime?)DateTime.UtcNow : null;
        switch (type)
        {
            case BookRecordType.Expense:
                var expense = data.Expenses.FirstOrDefault(e => e.Id == id);
                SettleBill(expense);
                Apply(expense);
                break;
            case BookRecordType.Revenue:
                Apply(data.Revenues.FirstOrDefault(r => r.Id == id));
                break;
            case BookRecordType.Invoice:
                ApplyInvoice(data.Invoices.FirstOrDefault(i => i.Id == id));
                break;
            case BookRecordType.Payment:
                foreach (var part in PaymentGroups.Parts(data, id))
                    ApplyPayment(part);
                break;
            case BookRecordType.SalesTaxFiling when data.SalesTaxFilings.FirstOrDefault(f => f.Id == id) is { } filing:
                filing.BankMatched = matched;
                filing.BankMatchedDate = date;
                filing.BankMatchedLineId = lineId;
                break;
            case BookRecordType.OwnerMoney when data.OwnerMoney.FirstOrDefault(o => o.Id == id) is { } owner:
                owner.BankMatched = matched;
                owner.BankMatchedDate = date;
                owner.BankMatchedLineId = lineId;
                break;
            case BookRecordType.Loan when data.LoanEntries.FirstOrDefault(l => l.Id == id) is { } loanEntry:
                loanEntry.BankMatched = matched;
                loanEntry.BankMatchedDate = date;
                loanEntry.BankMatchedLineId = lineId;
                break;
        }

        // The bank line is the payment: matching one to an unpaid bill pays it that day, and unmatching it owes it again.
        void SettleBill(Expense? bill)
        {
            if (bill == null) return;
            if (matched && !bill.IsPaid && lineDate is { } paidOn)
            {
                bill.PaidDate = paidOn.Date;
                bill.PaidByBankLineId = lineId;
                ReturnRefunds.FollowBill(data, bill);
                India.ReverseChargePurchases.Issue(data, bill);
            }
            else if (!matched && bill.PaidByBankLineId != null && bill.PaidByBankLineId == bill.BankMatchedLineId)
            {
                bill.PaidDate = null;
                bill.PaidByBankLineId = null;
                ReturnRefunds.FollowBill(data, bill);
                India.ReverseChargePurchases.Issue(data, bill);
            }
        }

        void Apply(Transaction? t)
        {
            if (t == null) return;
            t.BankMatched = matched;
            t.BankMatchedDate = date;
            t.BankMatchedLineId = lineId;
        }
        void ApplyInvoice(Invoice? inv)
        {
            if (inv == null) return;
            inv.BankMatched = matched;
            inv.BankMatchedDate = date;
            inv.BankMatchedLineId = lineId;
        }
        void ApplyPayment(Payment? p)
        {
            if (p == null) return;
            p.BankMatched = matched;
            p.BankMatchedDate = date;
            p.BankMatchedLineId = lineId;
        }
    }

    /// <summary>The record's bank-match flag and the line it names, or null when no such record exists.</summary>
    private static (bool Matched, string? LineId)? GetRecordMatchFlags(CompanyData data, BookRecordType type, string id)
    {
        switch (type)
        {
            case BookRecordType.Expense when data.Expenses.FirstOrDefault(e => e.Id == id) is { } e:
                return (e.BankMatched, e.BankMatchedLineId);
            case BookRecordType.Revenue when data.Revenues.FirstOrDefault(r => r.Id == id) is { } r:
                return (r.BankMatched, r.BankMatchedLineId);
            case BookRecordType.Invoice when data.Invoices.FirstOrDefault(i => i.Id == id) is { } i:
                return (i.BankMatched, i.BankMatchedLineId);
            case BookRecordType.Payment when PaymentGroups.Parts(data, id).FirstOrDefault() is { } p:
                return (p.BankMatched, p.BankMatchedLineId);
            case BookRecordType.SalesTaxFiling when data.SalesTaxFilings.FirstOrDefault(f => f.Id == id) is { } f:
                return (f.BankMatched, f.BankMatchedLineId);
            case BookRecordType.OwnerMoney when data.OwnerMoney.FirstOrDefault(o => o.Id == id) is { } o:
                return (o.BankMatched, o.BankMatchedLineId);
            case BookRecordType.Loan when data.LoanEntries.FirstOrDefault(l => l.Id == id) is { } l:
                return (l.BankMatched, l.BankMatchedLineId);
            default:
                return null;
        }
    }

    #endregion

    #region Record extraction

    private static List<BookRecordRef> UnmatchedRecordRefs(CompanyData data, HashSet<BookRecordType> scope) =>
        BuildRecordRefs(data, scope).Where(r => !r.IsMatched).Select(r => r.Record).ToList();

    /// <summary>
    /// Every in-scope book record with its bank-match flag. Matching works by id and flags the
    /// first record with that id, so the first record's flag stands for every record sharing it;
    /// otherwise a duplicate would stay listed as unmatched however often it was matched.
    /// </summary>
    private static List<(BookRecordRef Record, bool IsMatched)> BuildRecordRefs(CompanyData data, HashSet<BookRecordType> scope)
    {
        var refs = new List<(BookRecordRef Record, bool IsMatched)>();
        var companyCurrency = data.Settings.Localization.Currency;
        // Income is matched through its sale, so a grouped payment is offered whenever sales are in scope.
        var offerGroups = scope.Contains(BookRecordType.Payment) || scope.Contains(BookRecordType.Revenue);
        var groupedInvoiceIds = offerGroups
            ? data.Payments.Where(p => p.GroupId != null).Select(p => p.InvoiceId).ToHashSet(StringComparer.Ordinal)
            : [];

        if (scope.Contains(BookRecordType.Expense))
        {
            var matched = MatchedById(data.Expenses, e => e.Id, e => e.BankMatched);
            // No bank line pays a loan payment's interest alone, so interest expenses are left out of matching.
            var interestIds = LoanBook.InterestExpenseIds(data);
            refs.AddRange(data.Expenses.Where(e => !interestIds.Contains(e.Id ?? string.Empty)).Select(e => (new BookRecordRef
            {
                // A bill's money leaves when it is paid, or around its due date while it is owed. The supplier gets it less any TDS or IRPF withheld, which is paid to the government apart.
                Type = BookRecordType.Expense, Id = e.Id, Description = e.Description, Date = e.CashDate ?? e.DueDate ?? e.Date, Amount = -India.SupplierTds.PaidToSupplier(e),
                Currency = e.OriginalCurrency
            }, matched[e.Id ?? string.Empty])));
        }

        if (scope.Contains(BookRecordType.Revenue))
        {
            var matched = MatchedById(data.Revenues, r => r.Id, r => r.BankMatched);
            // A grouped payment stands in for the sales of its invoices, so one deposit is not offered both.
            refs.AddRange(data.Revenues.Where(r => r.InvoiceId == null || !groupedInvoiceIds.Contains(r.InvoiceId)).Select(r => (new BookRecordRef
            {
                Type = BookRecordType.Revenue, Id = r.Id, Description = r.Description, Date = r.Date, Amount = r.Total, Currency = r.OriginalCurrency
            }, matched[r.Id ?? string.Empty])));
        }

        if (offerGroups)
        {
            // A credit note moves no money, so no bank line can be it.
            // A payment on an invoice whose sale is withheld is offered too, so a later deposit for the rest of it has a record to match.
            var groups = data.Payments.Where(p => !p.IsCreditNote && (scope.Contains(BookRecordType.Payment) || p.GroupId != null
                                                                      || (!p.IsRefund && groupedInvoiceIds.Contains(p.InvoiceId))))
                .GroupBy(PaymentGroups.RecordIdOf);
            refs.AddRange(groups.Select(g =>
            {
                var parts = g.ToList();
                return (new BookRecordRef
                {
                    Type = BookRecordType.Payment,
                    Id = g.Key,
                    Description = parts.Count == 1 ? (string.IsNullOrWhiteSpace(parts[0].Notes) ? parts[0].ReferenceNumber ?? string.Empty : parts[0].Notes) : PaymentGroups.Describe(data, parts),
                    Date = parts[0].Date,
                    Amount = parts.Sum(p => p.Amount), // refunds are stored negative => money out
                    Currency = parts[0].OriginalCurrency
                }, parts[0].BankMatched);
            }));
        }

        if (scope.Contains(BookRecordType.SalesTaxFiling))
        {
            var matched = MatchedById(data.SalesTaxFilings, f => f.Id, f => f.BankMatched);
            refs.AddRange(data.SalesTaxFilings.Select(f => (new BookRecordRef
            {
                Type = BookRecordType.SalesTaxFiling, Id = f.Id, Description = SalesTaxPeriods.Describe(f),
                Date = f.PaidDate, Amount = -f.Amount, Currency = f.Currency ?? companyCurrency
            }, matched[f.Id ?? string.Empty])));
        }

        if (scope.Contains(BookRecordType.OwnerMoney))
        {
            var matched = MatchedById(data.OwnerMoney, o => o.Id, o => o.BankMatched);
            refs.AddRange(data.OwnerMoney.Select(o => (new BookRecordRef
            {
                Type = BookRecordType.OwnerMoney, Id = o.Id, Description = o.Description, Date = o.Date, Amount = o.SignedAmount, Currency = o.Currency ?? companyCurrency
            }, matched[o.Id ?? string.Empty])));
        }

        if (scope.Contains(BookRecordType.Loan))
        {
            var matched = MatchedById(data.LoanEntries, l => l.Id, l => l.BankMatched);
            var loanNames = data.Loans.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First().Name);
            var loanCurrencies = data.Loans.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First().Currency);
            // An opening balance is what was owed before the books began, so no bank line is it.
            refs.AddRange(data.LoanEntries.Where(l => l.Kind != LoanEntryKind.Opening).Select(l => (new BookRecordRef
            {
                Type = BookRecordType.Loan,
                Id = l.Id,
                Description = string.IsNullOrWhiteSpace(l.Description) ? loanNames.GetValueOrDefault(l.LoanId) ?? string.Empty : l.Description,
                Date = l.Date,
                Amount = l.Kind == LoanEntryKind.Borrowed ? l.Amount : -l.Amount,
                Currency = loanCurrencies.GetValueOrDefault(l.LoanId) ?? companyCurrency
            }, matched[l.Id ?? string.Empty])));
        }

        if (scope.Contains(BookRecordType.Invoice))
        {
            var matched = MatchedById(data.Invoices, i => i.Id, i => i.BankMatched);
            refs.AddRange(data.Invoices.Select(i => (new BookRecordRef
            {
                Type = BookRecordType.Invoice, Id = i.Id, Description = i.InvoiceNumber, Date = i.IssueDate, Amount = i.Total, Currency = i.OriginalCurrency
            }, matched[i.Id ?? string.Empty])));
        }

        return refs;
    }

    private static Dictionary<string, bool> MatchedById<T>(List<T> records, Func<T, string?> id, Func<T, bool> isMatched)
    {
        var matched = new Dictionary<string, bool>(records.Count, StringComparer.Ordinal);
        foreach (var record in records)
            matched.TryAdd(id(record) ?? string.Empty, isMatched(record));
        return matched;
    }

    #endregion

    #region Text similarity

    /// <summary>
    /// Normalizes a description for fuzzy comparison: lowercase, strip punctuation and common
    /// bank/noise tokens and bare numbers, collapse whitespace.
    /// </summary>
    internal static string NormalizeDescription(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;

        var sb = new StringBuilder(description.Length);
        foreach (var ch in description.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');

        var tokens = sb.ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => !NoiseTokens.Contains(t))
            .Where(t => !t.All(char.IsDigit)); // drop bare numbers (card trailers, refs)

        return string.Join(' ', tokens);
    }

    /// <summary>
    /// Token-set (Jaccard) similarity of two normalized strings, in the range 0..1.
    /// </summary>
    internal static double Similarity(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0;
        var setA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var setB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (setA.Count == 0 || setB.Count == 0) return 0;

        var intersection = setA.Count(setB.Contains);
        var union = setA.Count + setB.Count - intersection;
        return union == 0 ? 0 : (double)intersection / union;
    }

    #endregion
}
