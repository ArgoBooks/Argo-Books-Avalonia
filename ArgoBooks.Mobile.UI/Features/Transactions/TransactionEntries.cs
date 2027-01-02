using System.Globalization;
using System.Text;
using System.Text.Json;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>One row of the list, from the books or made on this phone, with what filtering, search and drawing need.</summary>
public sealed class TransactionEntry
{
    public SnapTransaction? Booked { get; init; }

    public PendingItem? Pending { get; init; }

    /// <summary>The expense or revenue a phone item carries, or null for a draft.</summary>
    public TransactionAddData? Data { get; init; }

    public bool IsRevenue { get; init; }

    public DateOnly Date { get; init; }

    public decimal? Amount { get; init; }

    /// <summary>True when the computer is still waiting for an exchange rate, so the amount is in <see cref="CurrencyCode"/>.</summary>
    public bool RatePending { get; init; }

    public string? CurrencyCode { get; init; }

    /// <summary>The code of a phone item typed in a currency other than the company's, or null.</summary>
    public string? ForeignCurrency { get; init; }

    public string? Category { get; init; }

    public string? PaymentMethod { get; init; }

    public string? PaymentLabel { get; init; }

    public bool HasReceipt { get; init; }

    public string? CounterpartyId { get; init; }

    public string? CounterpartyName { get; init; }

    public string? Description { get; init; }

    public string? InvoiceNumber { get; init; }

    /// <summary>When a phone item was made, for ordering it among its day's phone items.</summary>
    public DateTime CreatedAt { get; init; }

    /// <summary>The position in the books' own list, which keeps a day's records in the computer's order.</summary>
    public int Order { get; init; }

    internal string[] Texts { get; init; } = [];

    internal decimal[] Amounts { get; init; } = [];

    public bool IsPending => Pending is not null;

    /// <summary>Only records in the books, in the company's currency, count toward day and summary totals.</summary>
    public bool CountsInTotals => Booked is not null && !RatePending;
}

/// <summary>Turns the books and this phone's items into list entries.</summary>
public static class TransactionEntries
{
    public static IReadOnlyList<TransactionEntry> Build(PhoneSnapshot? books, IReadOnlyList<PendingItem> pending)
    {
        var entries = new List<TransactionEntry>();
        var labels = PaymentLabels(books);
        var invoices = books?.Lists.Invoices
            .GroupBy(i => i.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => InvoiceNumber(g.First()), StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var attachTargets = AttachTargets(pending);
        var company = books?.Company.Currency.Code;

        if (books is not null)
        {
            var order = 0;
            foreach (var t in books.Lists.Transactions)
                entries.Add(FromBooks(t, order++, labels, invoices, attachTargets, company));
        }

        var phoneUids = new HashSet<string>(StringComparer.Ordinal);
        var recordIds = new HashSet<string>(StringComparer.Ordinal);
        if (books is not null)
        {
            foreach (var t in books.Lists.Transactions)
            {
                recordIds.Add(t.Id);
                if (!string.IsNullOrEmpty(t.PhoneUid))
                    phoneUids.Add(t.PhoneUid);
            }
        }

        foreach (var item in pending)
        {
            if (item.Kind is not (PhoneOpKinds.ExpenseAdd or PhoneOpKinds.RevenueAdd))
                continue;
            if (IsInBooks(item, phoneUids, recordIds))
                continue;
            entries.Add(FromPhone(item, labels, company));
        }
        return entries;
    }

    /// <summary>A booked phone item the books already show, which the list leaves to the books' own row.</summary>
    public static bool IsInBooks(PendingItem item, ISet<string> phoneUids, ISet<string> recordIds) =>
        item.State == PendingState.Booked &&
        (phoneUids.Contains(item.Id) || (item.Result?.RecordId is { } id && recordIds.Contains(id)));

    /// <summary>The ids of records this phone is attaching a receipt photo to.</summary>
    public static ISet<string> AttachTargets(IReadOnlyList<PendingItem> pending)
    {
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in pending)
        {
            if (item.Kind != PhoneOpKinds.ReceiptAttach || Read<ReceiptAttachData>(item.Op) is not { } data)
                continue;
            if (!string.IsNullOrEmpty(data.TransactionId))
                targets.Add(data.TransactionId);
        }
        return targets;
    }

    /// <summary>The words for a payment method value, from the computer's list, else the value with spaces between its words.</summary>
    public static IReadOnlyDictionary<string, string> PaymentLabels(PhoneSnapshot? books)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (books is null)
            return labels;
        foreach (var choice in books.Capabilities.PaymentMethods)
        {
            if (!string.IsNullOrEmpty(choice.Value))
                labels[choice.Value] = Capture.Logic.PaymentMethods.MethodLabel(choice.Value, string.IsNullOrWhiteSpace(choice.Label) ? Spaced(choice.Value) : choice.Label);
        }
        foreach (var t in books.Lists.Transactions)
        {
            if (!string.IsNullOrEmpty(t.PaymentMethod) && !string.IsNullOrWhiteSpace(t.PaymentMethodLabel))
                labels.TryAdd(t.PaymentMethod, Capture.Logic.PaymentMethods.MethodLabel(t.PaymentMethod, t.PaymentMethodLabel));
        }
        return labels;
    }

    public static string LabelFor(IReadOnlyDictionary<string, string> labels, string? value) =>
        string.IsNullOrEmpty(value) ? string.Empty : labels.TryGetValue(value, out var label) ? label : Capture.Logic.PaymentMethods.MethodLabel(value, Spaced(value));

    public static string InvoiceNumber(SnapInvoice invoice) =>
        string.IsNullOrWhiteSpace(invoice.Number) ? invoice.Id : invoice.Number.TrimStart('#');

    /// <summary>Reads an op's data, or null for a draft or data this build can't read.</summary>
    public static T? Read<T>(PhoneOp? op) where T : class
    {
        if (op is null || op.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return null;
        try
        {
            return op.DataAs<T>();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The local day a phone item belongs to: its own date, else the day it was made.</summary>
    public static DateOnly DayOf(PendingItem item) =>
        item.Date ?? DateOnly.FromDateTime(DateTime.SpecifyKind(item.CreatedAt, DateTimeKind.Utc).ToLocalTime());

    private static TransactionEntry FromBooks(SnapTransaction t, int order, IReadOnlyDictionary<string, string> labels,
        IReadOnlyDictionary<string, string> invoices, ISet<string> attachTargets, string? company)
    {
        var invoiceNumber = t.InvoiceId is { } invoiceId && invoices.TryGetValue(invoiceId, out var number) ? number : t.InvoiceId;
        var paymentLabel = string.IsNullOrWhiteSpace(t.PaymentMethodLabel) ? LabelFor(labels, t.PaymentMethod) : t.PaymentMethodLabel;
        var texts = new List<string?>
        {
            t.CounterpartyName, t.Description, t.CategoryName, paymentLabel, t.Id, t.InvoiceId, invoiceNumber, t.Notes, t.ReceiptFileName
        };
        foreach (var line in t.Lines)
        {
            texts.Add(line.Description);
            texts.Add(line.ProductName);
        }
        var ratePending = t.Pending && !string.IsNullOrEmpty(t.Currency) && !string.Equals(t.Currency, company, StringComparison.OrdinalIgnoreCase);
        return new TransactionEntry
        {
            Booked = t,
            IsRevenue = t.Kind == SnapTransactionKind.Revenue,
            Date = t.Date,
            Amount = t.Total,
            RatePending = ratePending,
            CurrencyCode = ratePending ? t.Currency : company,
            Category = string.IsNullOrWhiteSpace(t.CategoryName) ? null : t.CategoryName,
            PaymentMethod = string.IsNullOrEmpty(t.PaymentMethod) ? null : t.PaymentMethod,
            PaymentLabel = paymentLabel,
            HasReceipt = t.HasReceipt || attachTargets.Contains(t.Id),
            CounterpartyId = t.CounterpartyId,
            CounterpartyName = t.CounterpartyName,
            Description = t.Description,
            InvoiceNumber = invoiceNumber,
            Order = order,
            Texts = Clean(texts),
            Amounts = [t.Total, t.OriginalTotal, t.Subtotal]
        };
    }

    private static TransactionEntry FromPhone(PendingItem item, IReadOnlyDictionary<string, string> labels, string? company)
    {
        var data = Read<TransactionAddData>(item.Op);
        var method = data?.PaymentMethod;
        var paymentLabel = data is null ? null : LabelFor(labels, method);
        var texts = new List<string?>
        {
            item.Title, data?.CounterpartyName, data?.Description, paymentLabel, data?.Notes, data?.ReceiptNumber, item.StatusLabel
        };
        if (data is not null)
            texts.AddRange(data.Lines.Select(l => l.Description));
        return new TransactionEntry
        {
            Pending = item,
            Data = data,
            IsRevenue = item.Kind == PhoneOpKinds.RevenueAdd,
            Date = data?.Date is { } date && date != default ? date : DayOf(item),
            Amount = item.Amount ?? data?.Total,
            ForeignCurrency = ForeignCode(data?.Currency, company),
            PaymentMethod = string.IsNullOrEmpty(method) ? null : method,
            PaymentLabel = paymentLabel,
            HasReceipt = item.Attachments.Count > 0,
            CounterpartyId = data?.CounterpartyId,
            CounterpartyName = string.IsNullOrWhiteSpace(data?.CounterpartyName) ? null : data.CounterpartyName,
            Description = data?.Description,
            CreatedAt = item.CreatedAt,
            Texts = Clean(texts),
            Amounts = data is null ? item.Amount is { } a ? [a] : [] : [data.Total, data.Subtotal]
        };
    }

    /// <summary>A currency code that isn't the company's, in capitals, or null.</summary>
    public static string? ForeignCode(string? code, string? company) =>
        string.IsNullOrWhiteSpace(code) || string.Equals(code.Trim(), company, StringComparison.OrdinalIgnoreCase) ? null : code.Trim().ToUpperInvariant();

    private static string[] Clean(IEnumerable<string?> texts) =>
        texts.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).Distinct(StringComparer.Ordinal).ToArray();

    private static string Spaced(string value)
    {
        var text = new StringBuilder(value.Length + 4);
        for (var i = 0; i < value.Length; i++)
        {
            if (i > 0 && char.IsUpper(value[i]) && char.IsLower(value[i - 1]))
                text.Append(' ');
            text.Append(value[i]);
        }
        return text.ToString();
    }
}

/// <summary>Search that works offline over names, descriptions, categories, references and amounts.</summary>
public static class TransactionSearch
{
    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;

    public static string[] Tokens(string? query) =>
        string.IsNullOrWhiteSpace(query) ? [] : query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>True when every word of the search is found in one of the entry's texts or amounts.</summary>
    public static bool Matches(TransactionEntry entry, IReadOnlyList<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (!MatchesToken(entry, token))
                return false;
        }
        return true;
    }

    /// <summary>"$1,250" reads as "1250" and ".5" as "0.5"; null when the word isn't an amount.</summary>
    public static string? AmountKey(string token)
    {
        var start = 0;
        while (start < token.Length && token[start] is '$' or '€' or '£' or '¥' or '+' or '-' or '\u2212')
            start++;
        var digits = new StringBuilder();
        var dot = false;
        for (var i = start; i < token.Length; i++)
        {
            var ch = token[i];
            if (char.IsAsciiDigit(ch))
                digits.Append(ch);
            else if (ch == ',' && !dot)
                continue;
            else if (ch == '.' && !dot)
            {
                dot = true;
                digits.Append('.');
            }
            else
                return null;
        }
        var key = digits.ToString();
        if (key.Length == 0 || key == ".")
            return null;
        return key.StartsWith('.') ? "0" + key : key;
    }

    /// <summary>A whole number matches every amount in that dollar ("84" finds 84.20); with cents it matches as typed so far ("84.2" finds 84.20 to 84.29).</summary>
    public static bool AmountMatches(decimal amount, string key)
    {
        var size = Math.Abs(amount);
        if (!key.Contains('.'))
            return decimal.Truncate(size).ToString(CultureInfo.InvariantCulture) == key.TrimStart('0').PadLeft(1, '0');
        return size.ToString("0.00########", CultureInfo.InvariantCulture).StartsWith(key, StringComparison.Ordinal);
    }

    private static bool MatchesToken(TransactionEntry entry, string token)
    {
        foreach (var text in entry.Texts)
        {
            if (Compare.IndexOf(text, token, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                return true;
        }
        if (AmountKey(token) is { } key)
        {
            foreach (var amount in entry.Amounts)
            {
                if (AmountMatches(amount, key))
                    return true;
            }
        }
        return false;
    }
}
