using System.Globalization;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Controls.Charts;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>A change against the previous period in words, with its arrow (null for none) and whether it is good news.</summary>
public sealed record Delta(string Text, DeltaTone Tone, bool? Up);

/// <summary>The hero: profit or loss for the chosen period and how it compares.</summary>
public sealed record HeroFigures(string Label, decimal Amount, Delta? Delta, bool RatesPending);

/// <summary>What one KPI tile shows.</summary>
public sealed record KpiFigures(decimal? Amount, string? Value, Delta? Delta, IReadOnlyList<double>? Trend, string? PillText);

/// <summary>The strip that says what waits to leave this phone.</summary>
public sealed record OutboxFigures(string Title, string? Detail, bool ShowSend, bool IsSending, bool WaitingForComputer);

public enum NeedsLookKind { OverdueInvoices, Drafts, NeedsAttention, SalesTax }

/// <summary>One line of the "Needs a look" card.</summary>
public sealed record NeedsLookItem(NeedsLookKind Kind, string Title, string? Subtitle, decimal? Amount, string? AmountText, string? Meta,
    string? ActionText, string Route)
{
    public bool ShowDivider { get; init; }

    public bool IsCritical => Kind == NeedsLookKind.OverdueInvoices;

    public bool IsWarning => Kind is NeedsLookKind.NeedsAttention or NeedsLookKind.SalesTax;

    public bool ShowChevron => Amount is null && AmountText is null && ActionText is null;
}

/// <summary>One meter row of top spending.</summary>
public sealed record SpendingItem(string Name, decimal Amount, double Fraction, string ShareText);

public sealed record SpendingFigures(IReadOnlyList<SpendingItem> Items, decimal Total, bool RatesPending);

/// <summary>One row of recent activity: a transaction, an invoice or something made on this phone.</summary>
public sealed record ActivityItem(string Title, string? Subtitle, string LeadingName, decimal? Amount, MoneyDirection Direction,
    string? AmountText, string? Meta, bool HasReceipt, PendingItem? Pending, string? PillText, PillKind PillKind, string Route)
{
    public bool ShowDivider { get; init; }
}

/// <summary>A shortcut under the activity list.</summary>
public sealed record QuickAction(string Key, string Text, string Route);

/// <summary>One choice in the period sheet.</summary>
public sealed record PeriodRow(string Key, string Title, string Range, decimal NetProfit, bool IsSelected)
{
    public string ProfitWord => NetProfit < 0 ? "Loss".Translate() : "Profit".Translate();
}

/// <summary>One company in the switcher.</summary>
public sealed record CompanyRow(string Uid, string Name, string Detail, bool IsCurrent, bool NeedsAttention);

/// <summary>Reads Home's figures from the books the computer sent; it picks, sorts and words them but never works out an accounting figure.</summary>
public static class HomeFigures
{
    public const int RecentCount = 8;
    public const int SpendingCount = 5;
    public const int SalesTaxWindowDays = 30;
    public const int TrendMonths = 12;
    public const int CashFlowMonths = 6;

    private static readonly string[] ActivityKinds =
        [PhoneOpKinds.ExpenseAdd, PhoneOpKinds.RevenueAdd, PhoneOpKinds.InvoiceCreate, PhoneOpKinds.PaymentRecord];

    /// <summary>The periods in the order the sheet lists them, with any the phone doesn't know last.</summary>
    public static IReadOnlyList<SnapPeriod> Periods(PhoneSnapshot books) =>
        books.Figures.Periods.OrderBy(p => Rank(p.Key)).ToList();

    private static int Rank(string key)
    {
        for (var i = 0; i < SnapPeriodKeys.All.Count; i++)
        {
            if (string.Equals(SnapPeriodKeys.All[i], key, StringComparison.Ordinal))
                return i;
        }
        return int.MaxValue;
    }

    /// <summary>The chosen period, or the first one there is when the books don't have it.</summary>
    public static SnapPeriod? Period(PhoneSnapshot books, string key) =>
        books.Figures.Periods.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal)) ?? Periods(books).FirstOrDefault();

    /// <summary>Words a percentage change the computer worked out; null when it gave none.</summary>
    public static Delta? Change(double? percent, string previous, bool upIsGood, bool longWords)
    {
        if (percent is not { } value || double.IsNaN(value) || double.IsInfinity(value))
            return null;
        var change = new PercentChange((decimal)Math.Clamp(value, -1_000_000d, 1_000_000d));
        if (change.IsSteady)
            return new Delta(longWords ? "About the same as {0}".TranslateFormat(previous) : "About the same".Translate(), DeltaTone.Neutral, null);
        var up = value > 0;
        return new Delta("{0} vs {1}".TranslateFormat(change.Text, previous), up == upIsGood ? DeltaTone.Good : DeltaTone.NotGood, up);
    }

    public static HeroFigures Hero(SnapPeriod period)
    {
        var loss = period.NetProfit < 0;
        var delta = Change(period.Change.NetProfit, HomeText.PreviousLong(period.Key, period.Previous), upIsGood: true, longWords: true);
        return new HeroFigures(HomeText.HeroLabel(period.Key, loss, period.Label), period.NetProfit, delta,
            period.NetProfitPending || period.RevenuePending || period.ExpensesPending);
    }

    public static KpiFigures MoneyIn(PhoneSnapshot books, SnapPeriod period) =>
        new(period.Revenue, null,
            Change(period.Change.Revenue, HomeText.PreviousShort(period.Key, period.Previous), upIsGood: true, longWords: false),
            Monthly(books, period.To, m => (double)m.MoneyIn), null);

    public static KpiFigures MoneyOut(PhoneSnapshot books, SnapPeriod period) =>
        new(period.Expenses, null,
            Change(period.Change.Expenses, HomeText.PreviousShort(period.Key, period.Previous), upIsGood: false, longWords: false),
            Monthly(books, period.To, m => (double)m.MoneyOut), null);

    public static KpiFigures Owed(PhoneSnapshot books)
    {
        var owed = books.Figures.Receivables;
        Delta? open = owed.OverdueCount == 0 && owed.OutstandingCount > 0
            ? new Delta(HomeText.Count(owed.OutstandingCount, "1 invoice open".Translate(), "{0} invoices open".Translate()), DeltaTone.Neutral, null)
            : null;
        return new KpiFigures(owed.Outstanding, null, open, null, owed.OverdueCount > 0 ? "{0} overdue".TranslateFormat(owed.OverdueCount.ToString(CultureInfo.InvariantCulture)) : null);
    }

    public static KpiFigures Margin(PhoneSnapshot books, SnapPeriod period)
    {
        // The trend is only the shape of each month's margin, so a month with almost no money in cannot stretch the line off the tile.
        var trend = Monthly(books, period.To, m => m.MoneyIn > 0 ? Math.Clamp((double)((m.MoneyIn - m.MoneyOut) / m.MoneyIn), -1d, 1d) : 0d);
        return period.Margin is { } margin
            ? new KpiFigures(null, HomeText.Percent(margin), null, trend, null)
            : new KpiFigures(null, "\u2013", new Delta(HomeText.NoSales, DeltaTone.Neutral, null), trend, null);
    }

    /// <summary>The five age buckets of what customers owe, newest first.</summary>
    public static IReadOnlyList<decimal> OwedByAge(PhoneSnapshot books)
    {
        var aging = books.Figures.Receivables.Aging;
        return [aging.Current, aging.Days1To30, aging.Days31To60, aging.Days61To90, aging.Over90];
    }

    /// <summary>Twelve monthly values ending with the month of the given day, oldest first; null when the books have no months.</summary>
    public static IReadOnlyList<double>? Monthly(PhoneSnapshot books, DateOnly endingWith, Func<SnapCashFlowMonth, double> pick, int count = TrendMonths)
    {
        var months = MonthMap(books);
        if (months.Count == 0)
            return null;
        var end = new DateOnly(endingWith.Year, endingWith.Month, 1);
        var values = new double[count];
        for (var i = 0; i < count; i++)
        {
            var month = end.AddMonths(i - count + 1);
            values[i] = months.TryGetValue(month, out var m) ? pick(m) : 0d;
        }
        return values;
    }

    /// <summary>The cash flow chart's months, ending with the period's last month.</summary>
    public static IReadOnlyList<CashFlowPoint> CashFlow(PhoneSnapshot books, DateOnly endingWith, int count = CashFlowMonths)
    {
        var months = MonthMap(books);
        if (months.Count == 0)
            return [];
        var end = new DateOnly(endingWith.Year, endingWith.Month, 1);
        var points = new List<CashFlowPoint>(count);
        for (var i = 0; i < count; i++)
        {
            var month = end.AddMonths(i - count + 1);
            months.TryGetValue(month, out var m);
            points.Add(new CashFlowPoint(DateText.MonthShort(month), m?.MoneyIn ?? 0m, m?.MoneyOut ?? 0m, DateText.Month(month)));
        }
        return points;
    }

    /// <summary>What waits to leave this phone, or null when nothing does.</summary>
    public static OutboxFigures? Outbox(IReadOnlyList<PendingItem> pending, SyncStatus status, DateTimeOffset now)
    {
        var toSend = pending.Where(p => p.State is PendingState.Ready or PendingState.Sending && !p.WaitingForComputerUpdate).ToList();
        var sent = pending.Where(p => p.State == PendingState.Sent).ToList();
        if (toSend.Count > 0)
        {
            var sending = status.Sending || toSend.Any(p => p.State == PendingState.Sending);
            var things = HomeText.Things(toSend);
            string? detail = null;
            if (!status.Online)
                detail = toSend.Count == 1 ? "It sends when you're back online.".Translate() : "They send when you're back online.".Translate();
            else if (sent.Count > 0)
                detail = "{0} sent, waiting for your computer.".TranslateFormat(HomeText.Things(sent));
            return new OutboxFigures(sending ? "Sending {0}".TranslateFormat(things) : "{0} waiting to send".TranslateFormat(things), detail, status.Online, sending, false);
        }
        if (sent.Count > 0)
        {
            var detail = status.ComputerLastSeenAt is { } seen
                ? "Your computer last synced {0}.".TranslateFormat(RelativeTime.Format(Utc(seen), now))
                : sent.Count == 1 ? "Open Argo Books on your computer to add it.".Translate() : "Open Argo Books on your computer to add them.".Translate();
            return new OutboxFigures("{0} waiting for your computer".TranslateFormat(HomeText.Things(sent)), detail, false, false, true);
        }
        return null;
    }

    /// <summary>The lines of the "Needs a look" card, empty when nothing needs the user.</summary>
    public static IReadOnlyList<NeedsLookItem> NeedsLook(PhoneSnapshot? books, IReadOnlyList<PendingItem> pending, DateOnly today, CurrencyInfo currency)
    {
        var items = new List<NeedsLookItem>();
        if (books is not null && books.Figures.Receivables is { OverdueCount: > 0 } owed)
        {
            var names = books.Lists.Invoices
                .Where(i => i.IsOverdue && !string.IsNullOrWhiteSpace(i.CustomerName))
                .OrderBy(i => i.DueDate)
                .Select(i => i.CustomerName.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            items.Add(new NeedsLookItem(NeedsLookKind.OverdueInvoices, HomeText.Count(owed.OverdueCount, "1 overdue invoice".Translate(), "{0} overdue invoices".Translate()),
                names.Count > 0 ? HomeText.Names(names) : null, owed.Overdue, null, null, HomeText.Remind, "invoices?filter=overdue"));
        }

        var drafts = pending.Count(p => p.State == PendingState.Draft);
        if (drafts > 0)
            items.Add(new NeedsLookItem(NeedsLookKind.Drafts, HomeText.Count(drafts, "1 receipt to finish".Translate(), "{0} receipts to finish".Translate()),
                drafts == 1 ? "Check the details, then send it to your computer.".Translate() : "Check the details, then send them to your computer.".Translate(),
                null, null, null, null, Routes.Drafts));

        var attention = pending.Where(p => p.NeedsAttention).ToList();
        if (attention.Count > 0)
            items.Add(new NeedsLookItem(NeedsLookKind.NeedsAttention, attention.Count == 1 ? "1 item needs a look".Translate() : "{0} items need a look".TranslateFormat(attention.Count),
                FirstText(attention[0].Error, attention[0].Title), null, null, null, null, "activity"));

        if (books is not null)
        {
            foreach (var row in SalesTaxDue(books, today))
            {
                var foreign = !string.Equals(row.Currency, currency.Code, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(row.Currency);
                items.Add(new NeedsLookItem(NeedsLookKind.SalesTax, row.Agency, "{0} sales tax · {1}".TranslateFormat(row.PeriodLabel, DateText.Due(row.DueDate!.Value, today)),
                    foreign ? null : row.Owed,
                    foreign ? Money.Display(row.Owed, MoneyStyle.Exact, MoneyDirection.None, ForeignCurrency(row.Currency)) : null,
                    row.Pending ? HomeText.RatePending : null, null, "salestax"));
            }
        }

        return items.Select((item, i) => item with { ShowDivider = i > 0 }).ToList();
    }

    /// <summary>Sales tax the computer says is owed and due within 30 days, or already late, soonest first.</summary>
    public static IReadOnlyList<SnapSalesTaxRow> SalesTaxDue(PhoneSnapshot books, DateOnly today) =>
        books.Figures.SalesTax
            .Where(r => !r.Filed && r.Status is not (SnapSalesTaxStatus.Filed or SnapSalesTaxStatus.NothingToPay)
                        && r.Owed > 0 && r.DueDate is { } due && due.DayNumber - today.DayNumber <= SalesTaxWindowDays)
            .OrderBy(r => r.DueDate)
            .ToList();

    /// <summary>The five biggest expense categories of a period, then everything else, sized against the biggest row.</summary>
    public static SpendingFigures TopSpending(PhoneSnapshot books, string periodKey)
    {
        var set = books.Figures.TopExpenseCategories.FirstOrDefault(c => string.Equals(c.PeriodKey, periodKey, StringComparison.Ordinal));
        if (set is null || set.Categories.Count == 0)
            return new SpendingFigures([], set?.Total ?? 0m, set?.Pending ?? false);
        var top = set.Categories.Where(c => c.Amount > 0).OrderByDescending(c => c.Amount).Take(SpendingCount).ToList();
        var rest = set.Total - top.Sum(c => c.Amount);
        var rows = top.Select(c => (Name: string.IsNullOrWhiteSpace(c.Name) ? "Uncategorized".Translate() : c.Name, c.Amount)).ToList();
        if (rest >= 0.01m)
            rows.Add((HomeText.EverythingElse, rest));
        var largest = rows.Count == 0 ? 0m : rows.Max(r => r.Amount);
        var items = rows.Select(r => new SpendingItem(r.Name, r.Amount, largest > 0 ? (double)(r.Amount / largest) : 0d, HomeText.Share(r.Amount, set.Total))).ToList();
        return new SpendingFigures(items, set.Total, set.Pending);
    }

    /// <summary>The last eight things that happened: this phone's items not yet in the books first, then transactions and invoices, newest first.</summary>
    public static IReadOnlyList<ActivityItem> Recent(PhoneSnapshot? books, IReadOnlyList<PendingItem> pending, DateOnly today, CurrencyInfo currency, int count = RecentCount)
    {
        var rows = new List<ActivityItem>(count);
        foreach (var item in pending
                     .Where(p => p.State is PendingState.Ready or PendingState.Sending or PendingState.Sent or PendingState.Rejected or PendingState.Held
                                 && ActivityKinds.Contains(p.Kind))
                     .OrderByDescending(p => p.CreatedAt))
        {
            if (rows.Count == count)
                break;
            rows.Add(PendingRow(item, today));
        }

        if (books is not null && rows.Count < count)
        {
            var booked = new Dictionary<string, PendingItem>(StringComparer.Ordinal);
            foreach (var item in pending.Where(p => p.State == PendingState.Booked))
            {
                booked.TryAdd(item.Id, item);
                if (item.Result?.RecordId is { Length: > 0 } recordId)
                    booked.TryAdd(recordId, item);
            }

            var records = books.Lists.Transactions.Select((t, i) => (Date: t.Date, Order: i, Transaction: (SnapTransaction?)t, Invoice: (SnapInvoice?)null))
                .Concat(books.Lists.Invoices.Select((v, i) => (Date: v.IssueDate, Order: i, Transaction: (SnapTransaction?)null, Invoice: (SnapInvoice?)v)))
                .OrderByDescending(r => r.Date)
                .ThenBy(r => r.Order);
            foreach (var record in records)
            {
                if (rows.Count == count)
                    break;
                rows.Add(record.Transaction is { } t
                    ? TransactionRow(t, Booked(booked, t.PhoneUid, t.Id), today, currency)
                    : InvoiceRow(record.Invoice!, Booked(booked, record.Invoice!.PhoneUid, record.Invoice.Id), today, currency));
            }
        }

        return rows.Select((row, i) => row with { ShowDivider = i > 0 }).ToList();
    }

    public static IReadOnlyList<QuickAction> QuickActions(PhoneSnapshot? books) =>
    [
        new("scan", "Scan receipt".Translate(), Routes.Scan),
        new("expense", "Add expense".Translate(), Routes.NewExpense),
        new("invoice", "New invoice".Translate(), Routes.NewInvoice),
        books?.Company.Features.Mileage == false
            ? new QuickAction("revenue", "Add revenue".Translate(), Routes.NewRevenue)
            : new QuickAction("trip", "Log a trip".Translate(), Routes.NewTrip)
    ];

    /// <summary>The period sheet's rows with each period's dates and profit.</summary>
    public static IReadOnlyList<PeriodRow> PeriodRows(PhoneSnapshot books, string selectedKey, DateOnly today, bool dayFirst)
    {
        var selected = Period(books, selectedKey)?.Key;
        return Periods(books)
            .Select(p => new PeriodRow(p.Key, HomeText.PeriodName(p.Key, p.Label), HomeText.Range(p.From, p.To, today, dayFirst), p.NetProfit,
                string.Equals(p.Key, selected, StringComparison.Ordinal)))
            .ToList();
    }

    /// <summary>Every paired company with how fresh its books are, current first in pairing order otherwise.</summary>
    public static IReadOnlyList<CompanyRow> Companies(IBooksHub hub, DateTimeOffset now)
    {
        var current = hub.Current?.CompanyUid;
        return hub.Companies.Select(books =>
        {
            var (detail, attention) = Freshness(books, now);
            var waiting = books.Pending.Count(p => p.IsOnlyOnPhone && p.State != PendingState.Draft);
            if (waiting > 0)
                detail += " \u00B7 " + "{0} waiting to send".TranslateFormat(waiting.ToString(CultureInfo.InvariantCulture));
            var name = string.IsNullOrWhiteSpace(books.CompanyName) ? "Company".Translate() : books.CompanyName;
            return new CompanyRow(books.CompanyUid, name, detail, string.Equals(books.CompanyUid, current, StringComparison.Ordinal), attention);
        }).ToList();
    }

    /// <summary>"Showing your books from 9:41" while offline with books on the phone; null otherwise.</summary>
    public static string? OfflineNote(SyncStatus status, PhoneSnapshot? books, DateTimeOffset now)
    {
        if (status.Online || books is null || status.BooksUpdatedAt is not { } updated)
            return null;
        var local = Utc(updated).ToLocalTime();
        var day = DateOnly.FromDateTime(local.DateTime);
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var when = day == today ? DateText.Time(local) : day == today.AddDays(-1) ? "yesterday".Translate() : DateText.Day(day, today);
        return "Showing your books from {0}".TranslateFormat(when);
    }

    private static (string Detail, bool Attention) Freshness(IBooks books, DateTimeOffset now)
    {
        var status = books.Status;
        if (status.Revoked)
            return ("Disconnected from your computer".Translate(), true);
        if (status.NeedsPairing)
            return ("Pair again to see the latest books".Translate(), true);
        if (status.AppNeedsUpdate)
            return ("Update this app to see the latest books".Translate(), true);
        if (books.Snapshot is null || status.WaitingForFirstSync)
            return ("Waiting for your computer".Translate(), false);
        if (status.BooksUpdatedAt is not { } updated)
            return ("Not updated yet".Translate(), false);
        return (RelativeTime.Updated(Utc(updated), now), status.Stale || status.IsStaleAt(now.UtcDateTime));
    }

    private static ActivityItem PendingRow(PendingItem item, DateOnly today)
    {
        var direction = item.Kind switch
        {
            PhoneOpKinds.RevenueAdd or PhoneOpKinds.PaymentRecord => MoneyDirection.In,
            PhoneOpKinds.ExpenseAdd => MoneyDirection.Out,
            _ => MoneyDirection.None
        };
        var day = item.Date ?? DateOnly.FromDateTime(Utc(item.CreatedAt).LocalDateTime);
        var title = string.IsNullOrWhiteSpace(item.Title) ? PendingDescriber.KindName(item.Kind) : item.Title;
        return new ActivityItem(title, PendingDescriber.KindName(item.Kind) + " \u00B7 " + DateText.Day(day, today), title, item.Amount, direction,
            null, null, item.Attachments.Count > 0, item, null, PillKind.Neutral, Routes.Pending(item.Id));
    }

    private static ActivityItem TransactionRow(SnapTransaction t, PendingItem? booked, DateOnly today, CurrencyInfo currency)
    {
        var revenue = t.Kind == SnapTransactionKind.Revenue;
        var direction = revenue ? MoneyDirection.In : MoneyDirection.Out;
        var name = FirstText(t.CounterpartyName, t.Description, revenue ? "Revenue".Translate() : "Expense".Translate());
        var category = Transactions.TransactionRows.CategoryText(t.CategoryName);
        var detail = string.IsNullOrWhiteSpace(t.CounterpartyName) ? category : FirstText(category, t.Description);
        var subtitle = string.IsNullOrWhiteSpace(detail) ? DateText.Day(t.Date, today) : detail + " \u00B7 " + DateText.Day(t.Date, today);
        var (amount, text, meta) = Amount(t.Total, t.OriginalTotal, t.Currency, t.Pending, direction, currency);
        return new ActivityItem(name, subtitle, name, amount, direction, text, meta, t.HasReceipt, booked, null, PillKind.Neutral, Routes.Transaction(t.Id));
    }

    private static ActivityItem InvoiceRow(SnapInvoice invoice, PendingItem? booked, DateOnly today, CurrencyInfo currency)
    {
        var name = FirstText(invoice.CustomerName, "Invoice".Translate());
        var number = string.IsNullOrWhiteSpace(invoice.Number) ? "Invoice".Translate() : "Invoice {0}".TranslateFormat(invoice.Number);
        var (amount, text, meta) = Amount(invoice.Total, invoice.OriginalTotal, invoice.Currency, invoice.Pending, MoneyDirection.None, currency);
        var (pill, kind) = booked is not null
            ? ((string?)null, PillKind.Neutral)
            : invoice.IsOverdue ? (Words(invoice.StatusLabel, "Overdue".Translate()), PillKind.Critical)
            : invoice.IsDraft ? (Words(invoice.StatusLabel, "Draft".Translate()), PillKind.Neutral)
            : invoice.IsOpen ? (Words(invoice.StatusLabel, "Sent".Translate()), PillKind.Info)
            : (Words(invoice.StatusLabel, "Paid".Translate()), PillKind.Success);
        return new ActivityItem(name, number + " \u00B7 " + DateText.Day(invoice.IssueDate, today), name, amount, MoneyDirection.None, text, meta, false,
            booked, pill, kind, Routes.Invoice(invoice.Id));
    }

    // A row in another currency whose rate hasn't come yet shows its own currency's amount, with a quiet note in place of a converted one.
    private static (decimal? Amount, string? Text, string? Meta) Amount(decimal total, decimal original, string? code, bool pending, MoneyDirection direction, CurrencyInfo currency)
    {
        if (!pending || string.IsNullOrWhiteSpace(code) || string.Equals(code, currency.Code, StringComparison.OrdinalIgnoreCase))
            return (total, null, null);
        return (null, Money.Display(original, MoneyStyle.Signed, direction, ForeignCurrency(code)), HomeText.RatePending);
    }

    private static PendingItem? Booked(Dictionary<string, PendingItem> booked, string? phoneUid, string id) =>
        phoneUid is { Length: > 0 } && booked.TryGetValue(phoneUid, out var byUid) ? byUid
        : booked.TryGetValue(id, out var byId) ? byId
        : null;

    private static CurrencyInfo ForeignCurrency(string code) => new(code.ToUpperInvariant(), code.ToUpperInvariant() + " ", 2);

    private static Dictionary<DateOnly, SnapCashFlowMonth> MonthMap(PhoneSnapshot books)
    {
        var map = new Dictionary<DateOnly, SnapCashFlowMonth>();
        foreach (var month in books.Figures.CashFlow)
        {
            if (DateOnly.TryParseExact(month.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first))
                map[first] = month;
        }
        return map;
    }

    private static DateTimeOffset Utc(DateTime time) => new(DateTime.SpecifyKind(time, DateTimeKind.Utc));

    private static string FirstText(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    // The computer writes some labels in title case ("Partially Refunded"); the phone writes sentence case.
    private static string Words(string? label, string fallback)
    {
        var text = string.IsNullOrWhiteSpace(label) ? fallback : Contacts.ContactsText.StatusText(label.Trim());
        return text.Length <= 1 ? text : text[0] + text[1..].ToLower(PhoneLanguage.Culture);
    }
}
