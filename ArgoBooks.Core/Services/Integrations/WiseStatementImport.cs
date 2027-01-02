using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What one Wise balance brought in.</summary>
/// <param name="Name">The balance's name in Bank Matching, such as "Wise EUR".</param>
/// <param name="Skipped">Lines already in Bank Matching from an earlier import, which were left out.</param>
public sealed record WiseBalanceImported(string Currency, string Name, int Added, int Skipped, decimal Balance);

/// <summary>What a Wise statement import brought into Bank Matching, and how to take all of it back out as one step.</summary>
public sealed class WiseStatementImportResult
{
    public List<WiseBalanceImported> Balances { get; } = [];

    public int LinesAdded => Balances.Sum(b => b.Added);

    public int LinesSkipped => Balances.Sum(b => b.Skipped);

    /// <summary>The new lines that are Wise's own fees.</summary>
    public int FeeLines { get; internal set; }

    /// <summary>Conversions between two balances whose two lines were paired.</summary>
    public int Conversions { get; internal set; }

    /// <summary>New lines the matcher matched to a record in the books straight away.</summary>
    public int Matched { get; internal set; }

    /// <summary>Whether the import changed the company file at all.</summary>
    public bool Changed => _createdSessions.Count > 0 || _addedLines.Count > 0 || _setAside.Count > 0
                           || _accountsBefore != _accountsAfter || _holderBefore != _holderAfter;

    private readonly List<BankImportSession> _createdSessions = [];
    private readonly List<(BankImportSession Session, List<BankStatementLine> Lines)> _addedLines = [];
    private readonly List<(BankStatementLine Line, BankLineMatchStatus Status, string? Reason, string? Transfer, string NewReason, string NewTransfer)> _setAside = [];
    private readonly string _accountsBefore;
    private readonly string? _holderBefore;
    private string _accountsAfter;
    private string? _holderAfter;

    internal WiseStatementImportResult(BankFeedSettings wise)
    {
        _accountsBefore = _accountsAfter = JsonSerializer.Serialize(wise.Accounts);
        _holderBefore = _holderAfter = wise.HolderName;
    }

    internal void Created(BankImportSession session) => _createdSessions.Add(session);

    internal void Added(BankImportSession session, List<BankStatementLine> lines) => _addedLines.Add((session, lines));

    internal void SetAside(BankStatementLine line, string reason, string transfer) =>
        _setAside.Add((line, line.MatchStatus, line.IgnoreReason, line.TransferAccountId, reason, transfer));

    internal void Finish(BankFeedSettings wise)
    {
        _accountsAfter = JsonSerializer.Serialize(wise.Accounts);
        _holderAfter = wise.HolderName;
    }

    /// <summary>Every line the import added, in new and existing sessions.</summary>
    public IEnumerable<BankStatementLine> AddedLines =>
        _createdSessions.SelectMany(s => s.Lines).Concat(_addedLines.SelectMany(a => a.Lines));

    public void Undo(CompanyData data)
    {
        var matcher = new BankMatchingService();
        foreach (var line in AddedLines.Where(l => l.MatchStatus == BankLineMatchStatus.Matched).ToList())
            matcher.UnlinkMatch(line, data);
        foreach (var (session, lines) in _addedLines)
            session.Lines.RemoveAll(lines.Contains);
        foreach (var session in _createdSessions)
            data.BankImportSessions.Remove(session);
        foreach (var (line, status, reason, transfer, _, _) in _setAside)
        {
            line.MatchStatus = status;
            line.IgnoreReason = reason;
            line.TransferAccountId = transfer;
        }

        var wise = data.Settings.Integrations.Wise;
        wise.Accounts = JsonSerializer.Deserialize<List<BankFeedAccount>>(_accountsBefore) ?? [];
        wise.HolderName = _holderBefore;
        data.MarkAsModified();
    }

    public void Redo(CompanyData data)
    {
        foreach (var session in _createdSessions.Where(s => !data.BankImportSessions.Contains(s)))
            data.BankImportSessions.Add(session);
        foreach (var (session, lines) in _addedLines)
            session.Lines.AddRange(lines.Where(l => !session.Lines.Contains(l)));
        foreach (var (line, _, _, _, reason, transfer) in _setAside)
        {
            line.MatchStatus = BankLineMatchStatus.Ignored;
            line.IgnoreReason = reason;
            line.TransferAccountId = transfer;
        }

        var wise = data.Settings.Integrations.Wise;
        wise.Accounts = JsonSerializer.Deserialize<List<BankFeedAccount>>(_accountsAfter) ?? [];
        wise.HolderName = _holderAfter;
        new BankMatchingService().MatchDeterministic(AddedLines.ToList(), data, new BankMatchingOptions());
        data.MarkAsModified();
    }
}

/// <summary>Brings read Wise statements into Bank Matching, each currency as its own account ("wise:EUR"), skipping lines already there.</summary>
public static class WiseStatementImport
{
    public const string FeedAccountPrefix = "wise:";

    public static WiseStatementImportResult Import(CompanyData data, IReadOnlyList<WiseStatement> statements)
    {
        var wise = data.Settings.Integrations.Wise;
        var result = new WiseStatementImportResult(wise);
        var sources = new Dictionary<BankStatementLine, WiseStatementLine>();
        var added = new List<BankStatementLine>();

        foreach (var statement in statements.Where(s => s.Currency is { Length: 3 }))
        {
            var currency = statement.Currency.ToUpperInvariant();
            var account = UpdateAccount(wise, statement, currency);
            if (statement.HolderName is { Length: > 0 } holder)
                wise.HolderName ??= holder;

            var feedAccountId = FeedAccountPrefix + currency;
            var session = data.BankImportSessions.FirstOrDefault(s => s.FeedAccountId == feedAccountId);
            var held = (session?.Lines ?? []).Where(l => l.FeedLineId != null).Select(Key).ToHashSet();

            var fresh = new List<BankStatementLine>();
            var skipped = 0;
            foreach (var (line, source) in BankLines(statement, currency))
            {
                if (!held.Add(Key(line)))
                {
                    skipped++;
                    continue;
                }
                fresh.Add(line);
                if (source != null)
                    sources[line] = source;
            }

            if (fresh.Count > 0)
            {
                if (session == null)
                {
                    session = new BankImportSession
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        ImportedAt = DateTime.UtcNow,
                        SourceFileName = account.Name,
                        FeedAccountId = feedAccountId,
                        Lines = fresh
                    };
                    data.BankImportSessions.Add(session);
                    result.Created(session);
                }
                else
                {
                    session.Lines.AddRange(fresh);
                    result.Added(session, fresh);
                }
            }

            added.AddRange(fresh);
            result.FeeLines += fresh.Count(l => l.IsFeeLine);
            result.Balances.Add(new WiseBalanceImported(currency, account.Name, fresh.Count, skipped, account.Balance));
        }

        result.Conversions = PairConversions(data, wise, sources, result);
        if (added.Count > 0)
            result.Matched = new BankMatchingService().MatchDeterministic(added, data, new BankMatchingOptions()).AutoMatchedCount;

        result.Finish(wise);
        if (result.Changed)
            data.MarkAsModified();
        return result;
    }

    /// <summary>The balance's account in the Wise settings, made the first time its currency comes in, with the file's balance when the file is the newest.</summary>
    private static BankFeedAccount UpdateAccount(BankFeedSettings wise, WiseStatement statement, string currency)
    {
        var account = wise.Accounts.FirstOrDefault(a => string.Equals(a.Id, currency, StringComparison.OrdinalIgnoreCase));
        if (account == null)
        {
            account = new BankFeedAccount
            {
                Id = currency,
                BankName = currency + " balance",
                Name = "Wise " + currency,
                Currency = currency,
                Included = true
            };
            wise.Accounts.Add(account);
        }

        if (statement.AccountNumber is { Length: > 0 } number)
            account.MaskedNumber = Masked(number);

        var end = statement.EndDate;
        var newest = account.StatementUpTo == null || end >= account.StatementUpTo;
        var afterSync = account.LastSyncTime is not { } synced || end >= synced.Date;
        if (statement.ClosingBalance is { } closing && newest && afterSync)
            account.Balance = closing;
        if (end != null && newest)
            account.StatementUpTo = end;
        return account;
    }

    /// <summary>"BE71 •••• 4402" for an IBAN, "•••• 7731" for an account number.</summary>
    internal static string Masked(string number)
    {
        var compact = number.Replace(" ", "").ToUpperInvariant();
        if (compact.Length <= 4)
            return compact;
        var isIban = compact.Length > 8 && char.IsAsciiLetter(compact[0]) && char.IsAsciiLetter(compact[1]) && char.IsAsciiDigit(compact[2]) && char.IsAsciiDigit(compact[3]);
        return isIban ? $"{compact[..4]} •••• {compact[^4..]}" : $"•••• {compact[^4..]}";
    }

    /// <summary>The line's id, whether money came in or went out and its day, since Wise gives each refund the id of the payment it refunds.</summary>
    private static (string?, bool, DateTime) Key(BankStatementLine line) => (line.FeedLineId, line.Amount > 0, line.Date.Date);

    /// <summary>The statement's lines as Bank Matching lines, with each fee split onto its own line when the statement has no fee lines of its own.</summary>
    private static List<(BankStatementLine Line, WiseStatementLine? Source)> BankLines(WiseStatement statement, string currency)
    {
        var hasFeeLines = statement.Lines.Any(l => l.IsFee);
        var mainIds = statement.Lines.Where(l => !l.IsFee).Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        var used = new Dictionary<(string, bool, DateTime), int>();
        var lines = new List<(BankStatementLine, WiseStatementLine?)>();

        // Repeats are counted within their day, so a file that starts after an earlier repeat still numbers the later ones as every other file does.
        string UniqueId(string id, bool incoming, DateTime date)
        {
            var key = (id, incoming, date.Date);
            var count = used.GetValueOrDefault(key) + 1;
            used[key] = count;
            return count == 1 ? id : $"{id}:{count}";
        }

        foreach (var source in statement.Lines)
        {
            var fee = hasFeeLines || source.IsFee ? 0m : source.Fees;
            var main = source.Amount + fee;
            var isFee = source.IsFee;
            if (fee > 0 && main == 0)
            {
                // A line that is nothing but Wise's fee is a fee line itself.
                main = source.Amount;
                fee = 0;
                isFee = true;
            }

            var line = NewLine(source, currency, main, source.RunningBalance + fee, source.Description);
            line.IsFeeLine = isFee;
            if (isFee)
                line.CounterpartyName ??= "Wise";
            line.FeedLineId = UniqueId(isFee && mainIds.Contains(source.Id) ? source.Id + ":fee" : source.Id, main > 0, source.Date);
            lines.Add((line, isFee ? null : source));

            if (fee > 0)
            {
                var feeLine = NewLine(source, currency, -fee, source.RunningBalance, FeeDescription(source));
                feeLine.IsFeeLine = true;
                feeLine.FeedLineId = UniqueId(source.Id + ":fee", false, source.Date);
                feeLine.CounterpartyName = "Wise";
                feeLine.CounterpartyAccount = null;
                lines.Add((feeLine, null));
            }
        }
        return lines;
    }

    private static BankStatementLine NewLine(WiseStatementLine source, string currency, decimal amount, decimal? balance, string description) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = source.Date,
        Description = description,
        Amount = amount,
        Debit = amount < 0 ? -amount : null,
        Credit = amount > 0 ? amount : null,
        Balance = balance,
        RawReference = source.Reference ?? source.Id,
        CounterpartyName = source.CounterpartyName,
        CounterpartyAccount = source.CounterpartyAccount,
        Currency = currency,
        MatchStatus = BankLineMatchStatus.Unmatched
    };

    private static string FeeDescription(WiseStatementLine source) =>
        source.IsConversion && source.SourceCurrency != null && source.TargetCurrency != null
            ? $"Wise fee for converting {source.SourceCurrency} to {source.TargetCurrency}"
            : $"Wise fee: {source.Description}";

    /// <summary>One line of a conversion, in the balance it moved money out of or into.</summary>
    private sealed record ConversionSide(BankStatementLine Line, string Currency, string Id, bool IsNew, decimal Gross,
        string? SourceCurrency, decimal? SourceAmount, string? TargetCurrency, decimal? TargetAmount);

    /// <summary>Pairs the two lines of each conversion between balances, by their shared id or else by the day and amounts, and sets both aside.</summary>
    private static int PairConversions(CompanyData data, BankFeedSettings wise, Dictionary<BankStatementLine, WiseStatementLine> sources,
        WiseStatementImportResult result)
    {
        var sides = new List<ConversionSide>();
        foreach (var session in data.BankImportSessions.Where(s => s.FeedAccountId?.StartsWith(FeedAccountPrefix, StringComparison.Ordinal) == true))
        {
            var currency = session.FeedAccountId![FeedAccountPrefix.Length..];
            foreach (var line in session.Lines.Where(l => !l.IsFeeLine && l.MatchStatus is BankLineMatchStatus.Unmatched or BankLineMatchStatus.Suggested))
            {
                if (sources.TryGetValue(line, out var source))
                {
                    if (source.IsConversion)
                        sides.Add(new ConversionSide(line, currency, source.Id, true, Math.Abs(source.Amount),
                            source.SourceCurrency, source.SourceAmount, source.TargetCurrency, source.TargetAmount));
                }
                else if (EarlierConversion(line, currency) is { } earlier)
                {
                    sides.Add(earlier);
                }
            }
        }

        var outs = sides.Where(s => s.Line.Amount < 0).OrderBy(s => s.Line.Date).ToList();
        var ins = sides.Where(s => s.Line.Amount > 0).OrderBy(s => s.Line.Date).ToList();
        var pairs = new List<(ConversionSide Out, ConversionSide In)>();

        void Pair(Func<ConversionSide, ConversionSide, bool> same)
        {
            foreach (var from in outs.ToList())
            {
                var to = ins.FirstOrDefault(i => i.Currency != from.Currency && (i.IsNew || from.IsNew) && same(from, i));
                if (to == null)
                    continue;
                pairs.Add((from, to));
                outs.Remove(from);
                ins.Remove(to);
            }
        }

        Pair((o, i) => string.Equals(o.Id, i.Id, StringComparison.OrdinalIgnoreCase));
        Pair((o, i) => o.Line.Date.Date == i.Line.Date.Date && (Fits(o, o, i) || Fits(i, o, i)));

        if (wise.ConversionsAsTransfers)
        {
            foreach (var (from, to) in pairs)
            {
                SetAside(from, "Moved to " + NameOf(wise, to.Currency), "wise:" + to.Currency, result);
                SetAside(to, "Moved from " + NameOf(wise, from.Currency), "wise:" + from.Currency, result);
            }
        }
        return pairs.Count;
    }

    /// <summary>Whether what one side says about the conversion fits the amounts both lines moved.</summary>
    private static bool Fits(ConversionSide said, ConversionSide from, ConversionSide to) =>
        said.SourceCurrency == from.Currency && said.TargetCurrency == to.Currency
        && (said.SourceAmount == -from.Line.Amount || said.SourceAmount == from.Gross)
        && said.TargetAmount == to.Line.Amount;

    /// <summary>A conversion line brought in by an earlier import, known by Wise's id for balance moves or its description.</summary>
    private static ConversionSide? EarlierConversion(BankStatementLine line, string currency)
    {
        var id = line.FeedLineId?.Split(':')[0];
        var described = line.Description.StartsWith("Converted ", StringComparison.OrdinalIgnoreCase);
        if (id == null || (!described && !id.StartsWith("BALANCE-", StringComparison.OrdinalIgnoreCase)))
            return null;
        var text = WiseStatementReader.Converted(line.Description);
        return new ConversionSide(line, currency, id, false, Math.Abs(line.Amount), text.SourceCurrency, text.SourceAmount, text.TargetCurrency, text.TargetAmount);
    }

    private static void SetAside(ConversionSide side, string reason, string transfer, WiseStatementImportResult result)
    {
        if (!side.IsNew)
            result.SetAside(side.Line, reason, transfer);
        side.Line.MatchStatus = BankLineMatchStatus.Ignored;
        side.Line.IgnoreReason = reason;
        side.Line.TransferAccountId = transfer;
    }

    private static string NameOf(BankFeedSettings wise, string currency) =>
        wise.Accounts.FirstOrDefault(a => string.Equals(a.Id, currency, StringComparison.OrdinalIgnoreCase))?.Name is { Length: > 0 } name
            ? name
            : "Wise " + currency;
}
