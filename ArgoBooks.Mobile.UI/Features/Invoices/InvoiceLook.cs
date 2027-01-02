using System.Globalization;
using System.Text.Json;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>The words and colours a status pill shows.</summary>
public sealed record PillLook(string Text, PillKind Kind, Geometry? Icon = null, bool Busy = false)
{
    public static PillLook For(PendingItem item)
    {
        var (kind, icon, busy) = StatusPill.StyleFor(item.State);
        return new PillLook(item.StatusLabel, kind, icon, busy);
    }

    /// <summary>The same pill in the short words a list row has room for.</summary>
    public static PillLook ForRow(PendingItem item) => For(item) with { Text = PendingText.Short(item) };
}

/// <summary>How invoices read on the phone: status pills, due words, terms, payment names and currencies.</summary>
public static class InvoiceLook
{
    private static readonly HashSet<string> NoDecimals = new(StringComparer.OrdinalIgnoreCase)
    {
        "JPY", "KRW", "VND", "CLP", "ISK", "PYG", "UGX", "XAF", "XOF", "RWF", "KMF", "GNF", "VUV"
    };

    /// <summary>The desktop's status name squeezed for comparing: "Partially Refunded" and "PartiallyRefunded" both give "partiallyrefunded".</summary>
    public static string Key(string? status) => (status ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant();

    /// <summary>The snapshot marks overdue on its own day; an open invoice also counts once the phone's day passes its due date.</summary>
    public static bool IsOverdue(SnapInvoice invoice, DateOnly today) =>
        invoice.IsOverdue || (invoice.IsOpen && invoice.DueDate < today);

    public static int DaysOverdue(SnapInvoice invoice, DateOnly today) => Math.Max(0, today.DayNumber - invoice.DueDate.DayNumber);

    /// <summary>Paid and kept paid: fully paid invoices and ones refunded in part, never drafts or cancelled ones.</summary>
    public static bool IsPaid(SnapInvoice invoice)
    {
        var key = Key(invoice.Status);
        return !invoice.IsDraft && !invoice.IsOpen && invoice.AmountPaid > 0 && key is not ("cancelled" or "writtenoff" or "refunded");
    }

    public static PillLook Pill(SnapInvoice invoice, DateOnly today)
    {
        var key = Key(invoice.Status);
        if (invoice.IsDraft || key == "draft")
            return new PillLook("Draft".Translate(), PillKind.Neutral);
        switch (key)
        {
            case "paid":
                return new PillLook("Paid".Translate(), PillKind.Success, Icons.Check);
            case "cancelled":
                return new PillLook("Cancelled".Translate(), PillKind.Neutral);
            case "writtenoff":
                return new PillLook("Written off".Translate(), PillKind.Neutral);
            case "refunded":
                return new PillLook("Refunded".Translate(), PillKind.Neutral);
            case "partiallyrefunded":
                return new PillLook("Partly refunded".Translate(), PillKind.Neutral);
        }
        if (IsOverdue(invoice, today))
            return new PillLook("Overdue".Translate(), PillKind.Critical, Icons.WarningOutline);
        return key switch
        {
            "partial" => new PillLook("Partly paid".Translate(), PillKind.Partial),
            "sent" => new PillLook("Sent".Translate(), PillKind.Info),
            "viewed" => new PillLook("Viewed".Translate(), PillKind.Info),
            "pending" => new PillLook("Not sent".Translate(), PillKind.Neutral),
            _ => new PillLook(SentenceCase(string.IsNullOrWhiteSpace(invoice.StatusLabel) ? invoice.Status : invoice.StatusLabel), PillKind.Neutral)
        };
    }

    /// <summary>"Due in 5 days", "12 days overdue", "Paid Dec 3", "Not sent yet".</summary>
    public static string DueText(SnapInvoice invoice, DateOnly today)
    {
        var key = Key(invoice.Status);
        if (invoice.IsDraft || key == "draft")
            return "Not sent yet".Translate();
        switch (key)
        {
            case "cancelled":
                return "Cancelled".Translate();
            case "writtenoff":
                return "Written off".Translate();
            case "refunded":
                return "Refunded".Translate();
        }
        if (invoice.IsOpen)
            return DateText.Due(invoice.DueDate, today);
        if (LastPaymentDate(invoice) is { } paid)
            return "Paid {0}".TranslateFormat(DateText.Short(paid, today));
        return key == "paid" ? "Paid".Translate() : "Due {0}".TranslateFormat(DateText.Short(invoice.DueDate, today));
    }

    /// <summary>The day the latest money came in, ignoring refunds, credit notes and write-offs.</summary>
    public static DateOnly? LastPaymentDate(SnapInvoice invoice) =>
        invoice.Payments.Where(p => p.Amount > 0 && !p.IsRefund && !p.IsCreditNote && !p.IsBadDebt)
            .Select(p => (DateOnly?)p.Date)
            .Max();

    /// <summary>"On receipt", "30 days" or "45 days", from the gap between the two dates.</summary>
    public static string Terms(DateOnly issue, DateOnly due)
    {
        var days = due.DayNumber - issue.DayNumber;
        return days switch
        {
            <= 0 => "On receipt".Translate(),
            1 => "1 day".Translate(),
            _ => "{0} days".TranslateFormat(days)
        };
    }

    /// <summary>A write-off is also a credit note and a refund, so the most specific kind is read first.</summary>
    public static string PaymentTitle(SnapPayment payment)
    {
        if (payment.IsBadDebt)
            return "Written off".Translate();
        if (payment.IsCreditNote)
            return "Credit note".Translate();
        if (payment.IsRefund)
            return "Refund".Translate();
        if (payment.IsOnline)
            return "Paid online".Translate();
        var method = SentenceCase(string.IsNullOrWhiteSpace(payment.PaymentMethodLabel) ? payment.PaymentMethod : payment.PaymentMethodLabel);
        return method.Length == 0 ? "Payment".Translate() : method;
    }

    public static string PaymentSubtitle(SnapPayment payment, DateOnly today)
    {
        var parts = new List<string> { DateText.Short(payment.Date, today) };
        if (payment.IsOnline && !payment.IsRefund)
            parts.Add("Through your payment page".Translate());
        else if (payment.IsRefund && !payment.IsBadDebt && !payment.IsCreditNote && !string.IsNullOrWhiteSpace(payment.PaymentMethodLabel))
            parts.Add(SentenceCase(payment.PaymentMethodLabel));
        if (!string.IsNullOrWhiteSpace(payment.Reference))
            parts.Add(payment.Reference.Trim());
        return string.Join(" · ", parts);
    }

    /// <summary>"Credit Card" gives "Credit card"; words with capitals inside, such as PayPal or HST, stay as they are.</summary>
    public static string SentenceCase(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;
        var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < words.Length; i++)
        {
            var word = words[i];
            if (word.Length > 1 && char.IsUpper(word[0]) && word.Skip(1).All(c => !char.IsLetter(c) || char.IsLower(c)))
                words[i] = word.ToLowerInvariant();
        }
        return string.Join(' ', words);
    }

    /// <summary>The currency an invoice's amounts are in: the company's, or its own while the exchange rate is pending.</summary>
    public static CurrencyInfo CurrencyOf(SnapInvoice invoice, PhoneSnapshot? books = null) =>
        invoice.Pending ? ForCode(invoice.Currency, books) : DisplaySettings.Current.Currency;

    /// <summary>The currency of OriginalBalance, which a payment from the phone is measured in.</summary>
    public static CurrencyInfo OriginalCurrencyOf(SnapInvoice invoice, PhoneSnapshot? books = null) => ForCode(invoice.Currency, books);

    /// <summary>The company's currency for its own code; any other shows its code, so it is never mistaken for the company's.</summary>
    public static CurrencyInfo ForCode(string? code, PhoneSnapshot? books = null)
    {
        var company = DisplaySettings.Current.Currency;
        if (string.IsNullOrWhiteSpace(code) || string.Equals(code, company.Code, StringComparison.OrdinalIgnoreCase))
            return company;
        var upper = code.Trim().ToUpperInvariant();
        // The computer's own list says how many decimals each currency has; the guess is for books that list none.
        return new CurrencyInfo(upper, upper + " ", Capture.Logic.CurrencyChoices.Find(books, upper)?.DecimalPlaces ?? (NoDecimals.Contains(upper) ? 0 : 2));
    }

    /// <summary>"GST (5%)"; a rate of 7.5 shows as 7.5%.</summary>
    public static string TaxLabel(SnapTaxPart part)
    {
        var name = string.IsNullOrWhiteSpace(part.Name) ? "Tax".Translate() : part.Name.Trim();
        return part.Percent == 0 ? name : $"{name} ({Percent(part.Percent)})";
    }

    public static string Percent(decimal percent) =>
        percent.ToString("0.###", CultureInfo.InvariantCulture) + "%";

    /// <summary>"2 × $150.00", or "3 hours × $75.00" when the line counts something other than items.</summary>
    public static string QuantityText(decimal quantity, string? unit, decimal unitPrice, CurrencyInfo currency)
    {
        var count = quantity.ToString("0.##", CultureInfo.InvariantCulture);
        var unitWord = string.IsNullOrWhiteSpace(unit) || unit.Trim().ToLowerInvariant() is "each" or "ea" or "item" or "items" or "unit" or "units"
            ? string.Empty
            : " " + unit.Trim().ToLowerInvariant();
        return $"{count}{unitWord} \u00D7 {Money.Display(unitPrice, MoneyStyle.Exact, MoneyDirection.None, currency)}";
    }

    /// <summary>What a history entry says in the phone's words; unknown ones keep the computer's.</summary>
    public static string HistoryTitle(string action) => Key(action) switch
    {
        "created" => "Created".Translate(),
        "sent" => "Sent".Translate(),
        "resent" => "Sent again".Translate(),
        "publishedtoportal" => "Ready to pay online".Translate(),
        "refundissued" => "Refund issued".Translate(),
        "converted" => "Made from a quote".Translate(),
        "accepted" => "Accepted".Translate(),
        "declined" => "Declined".Translate(),
        _ => SentenceCase(action)
    };

    /// <summary>The detail line under a history entry, left out when it only repeats the title.</summary>
    public static string? HistoryDetail(SnapHistoryEntry entry) =>
        Key(entry.Action) == "publishedtoportal" || string.IsNullOrWhiteSpace(entry.Details) ? null : entry.Details.Trim();

    /// <summary>The first time the invoice went to the customer, when the computer noted it.</summary>
    public static DateTime? SentAt(SnapInvoice invoice) =>
        invoice.History.Where(h => Key(h.Action) is "sent" or "resent").Select(h => (DateTime?)h.At).Min();

    /// <summary>A plain check that catches typing slips, not a full address validator.</summary>
    public static bool LooksLikeEmail(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var value = text.Trim();
        var at = value.IndexOf('@');
        if (at <= 0 || at != value.LastIndexOf('@') || value.Any(char.IsWhiteSpace))
            return false;
        var domain = value[(at + 1)..];
        var dot = domain.LastIndexOf('.');
        return dot > 0 && dot < domain.Length - 1;
    }

    /// <summary>The newest price each product sold at, from invoices and sales, for products the computer keeps no price for.</summary>
    public static Dictionary<string, decimal> LastPrices(PhoneSnapshot books)
    {
        var latest = new Dictionary<string, (DateOnly Day, decimal Price)>(StringComparer.Ordinal);
        void Offer(string? productId, DateOnly day, decimal price)
        {
            if (string.IsNullOrEmpty(productId) || price <= 0)
                return;
            if (!latest.TryGetValue(productId, out var seen) || day > seen.Day)
                latest[productId] = (day, price);
        }
        foreach (var invoice in books.Lists.Invoices.Where(i => !i.Pending))
            foreach (var line in invoice.Lines)
                Offer(line.ProductId, invoice.IssueDate, line.UnitPrice);
        foreach (var sale in books.Lists.Transactions.Where(t => t.Kind == SnapTransactionKind.Revenue && !t.Pending))
            foreach (var line in sale.Lines)
                Offer(line.ProductId, sale.Date, line.UnitPrice);
        return latest.ToDictionary(p => p.Key, p => p.Value.Price, StringComparer.Ordinal);
    }

    /// <summary>The share of tax on the customer's latest invoice, else the company's latest, for the phone's rough estimate.</summary>
    public static decimal EstimatedTaxRate(PhoneSnapshot books, string? customerId)
    {
        var priced = books.Lists.Invoices.Where(i => !i.Pending && !i.IsDraft && i.Subtotal > 0).ToList();
        var source = (customerId is null ? null : priced.FirstOrDefault(i => i.CustomerId == customerId)) ?? priced.FirstOrDefault();
        return source is null ? 0m : Math.Round(Math.Max(0m, source.Tax) / source.Subtotal, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>The invoice a phone payment or reminder is for, read straight from the saved op.</summary>
    public static string? TargetInvoiceId(PendingItem item)
    {
        if (item.Op is not { } op || op.Data.ValueKind != JsonValueKind.Object)
            return null;
        return op.Data.TryGetProperty("invoiceId", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
    }

    /// <summary>The amount of a phone payment, read straight from the saved op.</summary>
    public static decimal? PaymentAmount(PendingItem item)
    {
        if (item.Op is not { } op || op.Data.ValueKind != JsonValueKind.Object)
            return item.Amount;
        return op.Data.TryGetProperty("amount", out var amount) && amount.TryGetDecimal(out var value) ? value : item.Amount;
    }

    /// <summary>Items the computer has not settled yet, so their amounts still count against what is left to pay.</summary>
    public static bool IsInFlight(PendingItem item) =>
        item.State is PendingState.Draft or PendingState.Ready or PendingState.Sending or PendingState.Sent;

    /// <summary>A phone payment for this invoice that the books do not show yet.</summary>
    public static bool IsUnbookedPaymentFor(PendingItem item, SnapInvoice invoice) =>
        item.Kind == PhoneOpKinds.PaymentRecord
        && item.State != PendingState.Booked
        && TargetInvoiceId(item) == invoice.Id
        && invoice.Payments.All(p => p.PhoneUid != item.Id);

    /// <summary>True once the books hold the invoice a phone made, so the phone's own copy can step aside.</summary>
    public static bool HasArrived(PendingItem item, PhoneSnapshot books) =>
        books.Lists.Invoices.Any(i => i.PhoneUid == item.Id || (item.Result?.RecordId is { Length: > 0 } recordId && i.Id == recordId));

    /// <summary>The words for a phone payment still on its way, shown on the invoice's row.</summary>
    public static string PendingPaymentNote(PendingItem item, CurrencyInfo currency)
    {
        var amount = PaymentAmount(item) is { } value ? Money.Display(value, MoneyStyle.Exact, MoneyDirection.None, currency) : null;
        return (item.State, amount) switch
        {
            (PendingState.Rejected or PendingState.Held, null) => "Payment needs a look".Translate(),
            (PendingState.Rejected or PendingState.Held, _) => "{0} payment needs a look".TranslateFormat(amount),
            (PendingState.Sending, null) => "Sending a payment".Translate(),
            (PendingState.Sending, _) => "Sending a {0} payment".TranslateFormat(amount),
            (PendingState.Sent, null) => "Payment waiting for your computer".Translate(),
            (PendingState.Sent, _) => "{0} payment waiting for your computer".TranslateFormat(amount),
            (_, null) => "Payment waiting to send".Translate(),
            _ => "{0} payment waiting to send".TranslateFormat(amount)
        };
    }
}
