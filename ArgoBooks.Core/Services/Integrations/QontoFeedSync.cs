using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Integrations;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>What one Qonto sync did: the row for the sync status list, whether the books changed, and the failure behind a failed or ended sync.</summary>
public sealed record QontoSyncOutcome(FeedSyncRecord Record, bool BooksChanged, Exception? Error);

/// <summary>The receipts one action brought in from the bank, so undoing the action takes them out with its expense.</summary>
public sealed class AttachedReceipts
{
    private readonly List<(BankLineAttachment Attachment, Receipt Receipt)> _items = [];

    public int Count => _items.Count;

    public IEnumerable<Receipt> Receipts => _items.Select(i => i.Receipt);

    internal void Add(BankLineAttachment attachment, Receipt receipt) => _items.Add((attachment, receipt));

    public void TakeOut(CompanyData data)
    {
        foreach (var (attachment, receipt) in _items)
        {
            data.Receipts.RemoveRecord(receipt);
            if (attachment.ReceiptId == receipt.Id)
                attachment.ReceiptId = null;
        }
        data.MarkAsModified();
    }

    public void PutBack(CompanyData data)
    {
        foreach (var (attachment, receipt) in _items)
        {
            data.Receipts.RestoreRecord(receipt);
            attachment.ReceiptId = receipt.Id;
        }
        data.MarkAsModified();
    }
}

/// <summary>
/// Brings a business's Qonto accounts into Bank Matching through argorobots.com: each account's transactions by the time
/// they last changed, with Qonto's fees, VAT and the receipts the team added in Qonto.
/// </summary>
/// <param name="files">Downloads the receipt files from the short-lived links Qonto gives; receipts are left alone without it.</param>
public sealed class QontoFeedSync(FeedApiClient api, HttpClient? files = null)
{
    /// <summary>Starts the <see cref="BankImportSession.FeedAccountId"/> of a Qonto account's lines.</summary>
    public const string FeedPrefix = "qonto:";

    /// <summary>The receipt source that marks a file brought in from Qonto.</summary>
    public const string ReceiptSource = "Qonto";

    /// <summary>Qonto refuses a page past 10,000 results, which is page 100 at 100 a page.</summary>
    public const int MaxPage = 100;

    /// <summary>A receipt larger than this is left in Qonto.</summary>
    public const long MaxReceiptBytes = 25 * 1024 * 1024;

    /// <summary>How far each sync reads back past the last one, so a change stamped by a clock a little behind this one is not missed.</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(10);

    // The word for "account" that Qonto's account names often start with in its languages, left out of the name Bank Matching shows.
    private static readonly string[] AccountWords = ["Compte", "Account", "Conto", "Cuenta", "Konto", "Conta", "Rekening"];

    public static string FeedAccountId(string accountId) => FeedPrefix + accountId;

    public static bool IsQontoSession(BankImportSession session) =>
        session.FeedAccountId?.StartsWith(FeedPrefix, StringComparison.Ordinal) == true;

    /// <summary>Reads the organization the business allowed and its accounts, keeping the choices made for accounts already listed.</summary>
    public async Task ReadOrganizationAsync(CompanyData data, CancellationToken ct = default)
    {
        var feed = data.Settings.Integrations.Qonto;
        if (feed.ConnectionToken is not { Length: > 0 } token)
            return;

        var answer = await api.ReadAsync(token, "organization", null, ct);
        var organization = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("organization", out var inner) ? inner : answer;
        feed.HolderId = Text(organization, "id") ?? feed.HolderId;
        feed.HolderName = Text(organization, "name") ?? Text(organization, "legal_name") ?? feed.HolderName;

        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Items(organization, "bank_accounts"))
        {
            if (Text(item, "id") is not { } id || Flag(item, "is_external_account"))
                continue;
            var account = feed.Accounts.FirstOrDefault(a => a.Id == id);
            if (account == null && Text(item, "status") == "closed")
                continue;

            listed.Add(id);
            var bankName = Text(item, "name") ?? id;
            if (account == null)
            {
                account = new BankFeedAccount { Id = id, Name = BankMatchingName(bankName, Mask(Text(item, "iban")), feed.Accounts.Select(a => a.Name)) };
                feed.Accounts.Add(account);
            }
            account.BankName = bankName;
            account.Currency = Text(item, "currency") ?? (account.Currency.Length > 0 ? account.Currency : "EUR");
            account.MaskedNumber = Mask(Text(item, "iban")) ?? account.MaskedNumber;
            account.Balance = Number(item, "balance") ?? account.Balance;
        }

        // An account Qonto no longer lists cannot be read, and asking for it would fail every sync.
        foreach (var gone in feed.Accounts.Where(a => !listed.Contains(a.Id)))
            gone.Included = false;
    }

    /// <summary>
    /// One sync: each included account's transactions changed since its last sync, all pages, into its Bank Matching
    /// lines, then the matcher on the new lines and the receipts of matched expenses. Records the sync in the history.
    /// Returns null when Qonto is not connected.
    /// </summary>
    public async Task<QontoSyncOutcome?> SyncAsync(CompanyData data, DateTime now, CancellationToken ct = default)
    {
        var feed = data.Settings.Integrations.Qonto;
        if (!feed.Connected || feed.ConnectionToken is not { Length: > 0 } token)
            return null;

        var record = new FeedSyncRecord { At = now };
        var read = new List<(BankFeedAccount Account, List<JsonElement> Transactions)>();
        try
        {
            await ReadOrganizationAsync(data, ct);
            var to = now.ToUniversalTime();
            foreach (var account in feed.Accounts.Where(a => a.Included).ToList())
            {
                var from = account.LastSyncTime is { } last ? last.ToUniversalTime() - Overlap : StartOf(feed, now);
                read.Add((account, await ReadTransactionsAsync(token, account.Id, from, to, feed.IncludePending, ct)));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Finish(feed, record, "cancelled", false, null);
        }
        catch (FeedApiException ex) when (ex.ConnectionEnded)
        {
            FeedConnectionEnd.TryEnd(feed, ex, now);
            return new QontoSyncOutcome(new FeedSyncRecord { At = now, Outcome = "ended" }, false, ex);
        }
        catch (Exception ex) when (ex is FeedApiException or HttpRequestException or TaskCanceledException or JsonException)
        {
            return Finish(feed, record, "failed", false, ex);
        }

        var changed = false;
        var fresh = new List<BankStatementLine>();
        foreach (var (account, transactions) in read)
            changed |= Apply(data, feed, account, transactions, fresh);

        if (fresh.Count > 0)
        {
            record.Matched = new BankMatchingService().MatchDeterministic(fresh, data, new BankMatchingOptions()).AutoMatchedCount;
            changed = true;
        }
        record.Lines = fresh.Count;

        feed.LastSyncTime = now;
        foreach (var (account, _) in read)
            account.LastSyncTime = now;

        var attached = new AttachedReceipts();
        FeedApiException? endedWhileAttaching = null;
        if (feed.AttachReceipts && files != null)
        {
            try
            {
                foreach (var line in QontoLines(data).Where(l => ExpenseOf(data, l) != null && MissesReceipt(data, l)).ToList())
                    await AttachAsync(data, token, line, attached, ct);
            }
            catch (FeedApiException ex) when (ex.ConnectionEnded)
            {
                endedWhileAttaching = ex;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The lines are in; the receipts left come with the next sync.
            }
        }
        record.Receipts = attached.Count;
        changed |= attached.Count > 0;

        if (changed)
            data.MarkAsModified();
        var outcome = Finish(feed, record, record.Lines > 0 || record.Receipts > 0 ? "imported" : "nothing", changed, null);
        if (endedWhileAttaching != null)
        {
            FeedConnectionEnd.TryEnd(feed, endedWhileAttaching, now);
            return outcome with { Error = endedWhileAttaching };
        }
        return outcome;
    }

    /// <summary>
    /// Downloads the receipts Qonto holds for a line matched to an expense and attaches them to it, each once.
    /// Returns how many were added. Nothing happens for a line from elsewhere or while receipts are switched off.
    /// </summary>
    public async Task<int> AttachReceiptsAsync(CompanyData data, BankStatementLine line, AttachedReceipts? attached = null, CancellationToken ct = default)
    {
        var feed = data.Settings.Integrations.Qonto;
        if (!feed.AttachReceipts || !feed.Connected || feed.ConnectionToken is not { Length: > 0 } token || files == null
            || !data.BankImportSessions.Any(s => IsQontoSession(s) && s.Lines.Contains(line)))
            return 0;

        attached ??= new AttachedReceipts();
        var before = attached.Count;
        await AttachAsync(data, token, line, attached, ct);
        return attached.Count - before;
    }

    private async Task AttachAsync(CompanyData data, string token, BankStatementLine line, AttachedReceipts attached, CancellationToken ct)
    {
        foreach (var attachment in line.Attachments?.ToList() ?? [])
        {
            if (ExpenseOf(data, line) is not { } expense)
                return;

            if (attachment.ReceiptId is { } kept && data.Receipts.FirstOrDefault(r => r.Id == kept) is { } receipt)
            {
                MoveToMatchedExpense(data, receipt, expense);
                continue;
            }

            var file = await DownloadAsync(token, attachment, ct);
            // The line may have been unlinked while the file came down.
            if (file is not { } got || ExpenseOf(data, line) is not { } target)
                continue;

            var created = new Receipt
            {
                Id = new IdGenerator(data).NextReceiptId(),
                TransactionId = target.Id,
                TransactionType = "Expense",
                FileName = got.Name,
                FileType = got.Type,
                FileSize = got.Bytes.Length,
                FileData = Convert.ToBase64String(got.Bytes),
                Amount = target.Total,
                Date = target.Date,
                Supplier = (target.SupplierId is { } supplierId ? data.GetSupplier(supplierId)?.Name : null) ?? line.CounterpartyName ?? string.Empty,
                Source = ReceiptSource,
                CreatedAt = DateTime.UtcNow
            };
            data.Receipts.Add(created);
            target.ReceiptId ??= created.Id;
            attachment.ReceiptId = created.Id;
            attachment.FileName = got.Name;
            attached.Add(attachment, created);
            data.MarkAsModified();
        }
    }

    // A receipt downloaded for an expense the line is no longer matched to goes with the line to the expense it is matched to now.
    private static void MoveToMatchedExpense(CompanyData data, Receipt receipt, Expense expense)
    {
        if (receipt.TransactionId == expense.Id)
            return;

        var earlier = data.Expenses.FirstOrDefault(e => e.Id == receipt.TransactionId);
        if (earlier?.ReceiptId == receipt.Id)
            earlier.ReceiptId = data.Receipts.FirstOrDefault(r => r != receipt && r.TransactionId == earlier.Id && r.TransactionType == "Expense")?.Id;
        receipt.TransactionId = expense.Id;
        receipt.TransactionType = "Expense";
        receipt.Amount = expense.Total;
        receipt.Date = expense.Date;
        expense.ReceiptId ??= receipt.Id;
        data.MarkAsModified();
    }

    private async Task<(byte[] Bytes, string Name, string Type)?> DownloadAsync(string token, BankLineAttachment attachment, CancellationToken ct)
    {
        try
        {
            var answer = await api.ReadAsync(token, "attachment", new { id = attachment.Id }, ct);
            var item = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("attachment", out var inner) ? inner : answer;
            if (Text(item, "url") is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                return null;

            // The link works for 30 minutes, so the file is fetched straight away.
            using var response = await files!.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxReceiptBytes)
                return null;
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0 || bytes.Length > MaxReceiptBytes)
                return null;

            var name = Text(item, "file_name") ?? (attachment.FileName.Length > 0 ? attachment.FileName : "receipt");
            var type = Text(item, "file_content_type") ?? response.Content.Headers.ContentType?.MediaType ?? MimeTypes.For(name);
            return (bytes, name, type);
        }
        catch (FeedApiException ex) when (!ex.ConnectionEnded)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>Every page of an account's transactions changed in the window, each transaction once with its latest state.</summary>
    private async Task<List<JsonElement>> ReadTransactionsAsync(string token, string accountId, DateTime fromUtc, DateTime toUtc, bool pending, CancellationToken ct)
    {
        var byId = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var order = new List<string>();
        var from = fromUtc;
        var page = 1;
        while (true)
        {
            var answer = await api.ReadAsync(token, "transactions", new
            {
                bank_account_id = accountId,
                updated_at_from = Rfc3339(from),
                updated_at_to = Rfc3339(toUtc),
                include_pending = pending,
                page
            }, ct);

            var batch = Items(answer, "transactions").ToList();
            foreach (var transaction in batch)
            {
                if (Text(transaction, "id") is not { } id)
                    continue;
                if (!byId.ContainsKey(id))
                    order.Add(id);
                byId[id] = transaction.Clone();
            }

            int? next = answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("meta", out var meta) && meta.ValueKind == JsonValueKind.Object
                        && meta.TryGetProperty("next_page", out var n) && n.ValueKind == JsonValueKind.Number
                ? n.GetInt32()
                : null;
            if (next is not { } nextPage || batch.Count == 0)
                break;
            if (nextPage <= MaxPage)
            {
                page = nextPage;
                continue;
            }

            // Past Qonto's last page, the rest is a new search from the last change time read, as the list is in that order.
            var last = batch.Select(t => Time(Text(t, "updated_at"))).LastOrDefault(t => t != null);
            var moved = last is { } l ? new DateTime(l.Ticks - l.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc) : (DateTime?)null;
            if (moved is not { } restart || restart <= from)
                throw new FeedApiException("SEARCH_LIMIT", "Qonto has more changes at one moment than one search can list.");
            from = restart;
            page = 1;
        }
        return order.Select(id => byId[id]).ToList();
    }

    /// <summary>Puts an account's transactions into its Bank Matching session: new ones added, changed ones updated in place, declined ones taken out while unmatched.</summary>
    private static bool Apply(CompanyData data, BankFeedSettings feed, BankFeedAccount account, List<JsonElement> transactions, List<BankStatementLine> fresh)
    {
        var feedId = FeedAccountId(account.Id);
        var session = data.BankImportSessions.FirstOrDefault(s => s.FeedAccountId == feedId);
        var changed = false;

        // With pending payments switched off, an unsettled one leaves and comes back once Qonto settles it.
        if (session != null && !feed.IncludePending)
            changed |= session.Lines.RemoveAll(l => l.IsPending && l.MatchStatus != BankLineMatchStatus.Matched) > 0;

        var byFeedId = new Dictionary<string, BankStatementLine>(StringComparer.Ordinal);
        foreach (var line in session?.Lines ?? [])
            if (line.FeedLineId is { } id)
                byFeedId.TryAdd(id, line);

        var start = feed.ImportFrom?.Date;
        foreach (var transaction in transactions)
        {
            if (Text(transaction, "id") is not { } id)
                continue;
            byFeedId.TryGetValue(id, out var existing);
            var status = Text(transaction, "status");

            if (status is "declined" or "reversed")
            {
                if (existing != null && existing.MatchStatus != BankLineMatchStatus.Matched)
                {
                    session!.Lines.Remove(existing);
                    byFeedId.Remove(id);
                    changed = true;
                }
                continue;
            }
            if (status == "pending" && !feed.IncludePending)
                continue;

            if (existing != null)
            {
                var before = JsonSerializer.Serialize(existing);
                Fill(existing, transaction, account);
                changed |= JsonSerializer.Serialize(existing) != before;
                continue;
            }

            var added = new BankStatementLine { Id = Guid.NewGuid().ToString("N") };
            Fill(added, transaction, account);
            // A transaction from before the start date comes back when something on it changes, and stays out.
            if (start is { } first && added.Date.Date < first)
                continue;

            session ??= NewSession(data, account, feedId);
            session.Lines.Add(added);
            byFeedId[id] = added;
            fresh.Add(added);
        }
        return changed;
    }

    private static BankImportSession NewSession(CompanyData data, BankFeedAccount account, string feedId)
    {
        var session = new BankImportSession
        {
            Id = Guid.NewGuid().ToString("N"),
            ImportedAt = DateTime.UtcNow,
            SourceFileName = account.Name,
            FeedAccountId = feedId
        };
        data.BankImportSessions.Add(session);
        return session;
    }

    /// <summary>Writes a Qonto transaction onto a Bank Matching line, leaving its match as it is.</summary>
    internal static void Fill(BankStatementLine line, JsonElement transaction, BankFeedAccount account)
    {
        var size = Math.Abs(Number(transaction, "amount") ?? Number(transaction, "amount_cents") / 100m ?? 0m);
        var signed = Text(transaction, "side") == "credit" ? size : -size;
        var label = Text(transaction, "label");
        var counterparty = Text(transaction, "clean_counterparty_name") ?? label;

        line.FeedLineId = Text(transaction, "id");
        line.Amount = signed;
        line.Debit = signed < 0 ? -signed : null;
        line.Credit = signed > 0 ? signed : null;
        line.IsPending = Text(transaction, "status") == "pending";
        line.Date = LocalDate(Text(transaction, "settled_at") ?? Text(transaction, "emitted_at") ?? Text(transaction, "created_at")) ?? line.Date;
        line.Description = label ?? counterparty ?? Text(transaction, "operation_type") ?? string.Empty;
        line.CounterpartyName = counterparty;
        line.CounterpartyAccount = CounterpartyAccount(transaction);
        line.RawReference = Text(transaction, "reference") ?? string.Empty;
        line.Balance = Number(transaction, "settled_balance");
        line.Currency = Text(transaction, "currency") ?? (account.Currency.Length > 0 ? account.Currency : null);
        line.IsFeeLine = Text(transaction, "operation_type") == "qonto_fee";
        (line.VatAmount, line.VatRate) = Vat(transaction);
        line.Attachments = Attachments(transaction, line.Attachments);
    }

    /// <summary>Qonto's VAT on a transaction; a rate of -1 means several rates, whose details add up to the amount and leave no single rate.</summary>
    internal static (decimal? Amount, decimal? Rate) Vat(JsonElement transaction)
    {
        var amount = Number(transaction, "vat_amount");
        var rate = Number(transaction, "vat_rate");
        if (rate != -1m)
            return amount is { } given ? (Math.Abs(given), rate) : (null, null);

        var items = Items(Child(transaction, "vat_details"), "items").Where(i => Number(i, "amount") != null).ToList();
        if (items.Count == 0)
            return (amount is { } total ? Math.Abs(total) : null, null);

        var rates = items.Select(i => Number(i, "rate")).Distinct().ToList();
        return (items.Sum(i => Math.Abs(Number(i, "amount")!.Value)), rates.Count == 1 ? rates[0] : null);
    }

    private static List<BankLineAttachment>? Attachments(JsonElement transaction, List<BankLineAttachment>? known)
    {
        var found = new List<BankLineAttachment>();
        foreach (var item in Items(transaction, "attachments"))
            if (Text(item, "id") is { } id && found.All(a => a.Id != id))
                found.Add(new BankLineAttachment { Id = id, FileName = Text(item, "file_name") ?? string.Empty });
        foreach (var item in Items(transaction, "attachment_ids"))
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } id && found.All(a => a.Id != id))
                found.Add(new BankLineAttachment { Id = id });

        foreach (var attachment in found)
        {
            var earlier = known?.FirstOrDefault(k => k.Id == attachment.Id);
            attachment.ReceiptId = earlier?.ReceiptId;
            if (attachment.FileName.Length == 0)
                attachment.FileName = earlier?.FileName is { Length: > 0 } name ? name : "receipt";
        }
        return found.Count > 0 ? found : null;
    }

    private static string? CounterpartyAccount(JsonElement transaction)
    {
        foreach (var kind in new[] { "transfer", "income", "swift_income", "direct_debit", "direct_debit_collection" })
            if (Text(Child(transaction, kind), "counterparty_account_number") is { } number)
                return number;
        return null;
    }

    private static IEnumerable<BankStatementLine> QontoLines(CompanyData data) =>
        data.BankImportSessions.Where(IsQontoSession).SelectMany(s => s.Lines);

    private static Expense? ExpenseOf(CompanyData data, BankStatementLine line) =>
        line is { MatchStatus: BankLineMatchStatus.Matched, MatchedRecordType: BookRecordType.Expense, MatchedRecordId: { } id }
            ? data.Expenses.FirstOrDefault(e => e.Id == id)
            : null;

    private static bool MissesReceipt(CompanyData data, BankStatementLine line) =>
        line.Attachments?.Any(a => a.ReceiptId == null || data.Receipts.All(r => r.Id != a.ReceiptId)
                                   || data.Receipts.First(r => r.Id == a.ReceiptId).TransactionId != line.MatchedRecordId) == true;

    private static QontoSyncOutcome Finish(BankFeedSettings feed, FeedSyncRecord record, string outcome, bool changed, Exception? error)
    {
        record.Outcome = outcome;
        FeedConnectionEnd.AddHistory(feed.SyncHistory, record);
        return new QontoSyncOutcome(record, changed, error);
    }

    private static DateTime StartOf(BankFeedSettings feed, DateTime now) =>
        DateTime.SpecifyKind((feed.ImportFrom ?? now).Date, DateTimeKind.Local).ToUniversalTime();

    /// <summary>"Qonto principal" for "Compte principal": the bank's name for the account after Qonto's, told apart by its IBAN end when two come out the same.</summary>
    internal static string BankMatchingName(string bankName, string? maskedNumber, IEnumerable<string> taken)
    {
        var rest = bankName.Trim();
        foreach (var word in AccountWords)
        {
            if (rest.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase))
            {
                rest = rest[(word.Length + 1)..].Trim();
                break;
            }
        }

        var name = rest.Length == 0 || rest.Equals("Qonto", StringComparison.OrdinalIgnoreCase) ? "Qonto" : "Qonto " + rest;
        var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(name))
            return name;
        if (maskedNumber is { Length: > 4 } masked && !used.Contains($"{name} {masked[^4..]}"))
            return $"{name} {masked[^4..]}";
        for (var n = 2; ; n++)
            if (!used.Contains($"{name} {n}"))
                return $"{name} {n}";
    }

    /// <summary>"FR76 •••• 1513", or null when Qonto still hides the IBAN behind X's.</summary>
    internal static string? Mask(string? iban)
    {
        var compact = iban?.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (compact is not { Length: >= 8 } || compact[^4..].Contains('X', StringComparison.OrdinalIgnoreCase))
            return null;
        return $"{compact[..4]} •••• {compact[^4..]}";
    }

    private static string Rfc3339(DateTime time) =>
        time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateTime? Time(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : null;

    // Qonto gives times in UTC, and the line keeps the day it was in the user's own time.
    private static DateTime? LocalDate(string? text) => Time(text)?.ToLocalTime().Date;

    private static JsonElement Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) ? child : default;

    private static string? Text(JsonElement element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { Length: > 0 } text ? text : null;

    private static bool Flag(JsonElement element, string name) => Child(element, name).ValueKind == JsonValueKind.True;

    /// <summary>A number Qonto sends as a JSON number or, on some endpoints, as a string.</summary>
    private static decimal? Number(JsonElement element, string name)
    {
        var value = Child(element, name);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String
            && decimal.TryParse(value.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
        Child(element, name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];
}
