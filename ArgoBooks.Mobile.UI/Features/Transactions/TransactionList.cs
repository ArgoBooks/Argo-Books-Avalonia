using System.Windows.Input;
using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using Avalonia.Media;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>A row as the list draws it.</summary>
public sealed class TransactionRow
{
    public required TransactionEntry Entry { get; init; }

    public required string Title { get; init; }

    public string? Subtitle { get; init; }

    public string? LeadingName { get; init; }

    public Geometry? Icon { get; init; }

    public decimal? Amount { get; init; }

    public MoneyDirection Direction { get; init; }

    /// <summary>An amount in another currency, written out because it can't be shown as the company's money.</summary>
    public string? ValueText { get; init; }

    public string? Meta { get; init; }

    public string? PillText { get; init; }

    public PillKind PillKind { get; init; }

    public Geometry? PillIcon { get; init; }

    public bool PillBusy { get; init; }

    public PendingItem? Pending => Entry.Pending;

    public bool HasReceipt => Entry.HasReceipt;

    public bool ShowDivider { get; set; }

    public ICommand? Open { get; set; }

    /// <summary>Where a tap goes: the record's page, or the phone item's page.</summary>
    public string Route => Entry.Booked is { } t ? Navigation.Routes.Transaction(t.Id) : Navigation.Routes.Pending(Entry.Pending!.Id);
}

/// <summary>A day of the list: its header with the day's total, and its rows in one card.</summary>
public sealed class TransactionDay
{
    public required DateOnly Date { get; init; }

    public required string Title { get; init; }

    /// <summary>The day's total of records in the books, written for the header; null when the day only has phone items.</summary>
    public string? TotalText { get; init; }

    public decimal? Total { get; init; }

    public required IReadOnlyList<TransactionRow> Rows { get; init; }

    public Thickness HeaderPadding { get; init; } = new(4, 20, 4, 8);
}

/// <summary>What the filtered list adds up to, from the records in the books only.</summary>
public sealed record TransactionTotals(int BookedCount, int PendingCount, int RatePendingCount, int InCount, int OutCount, decimal In, decimal Out)
{
    public static TransactionTotals Empty { get; } = new(0, 0, 0, 0, 0, 0, 0);
}

/// <summary>Filters, groups and adds up entries; the figures are sums of the rows shown, never new accounting figures.</summary>
public static class TransactionList
{
    public static bool Matches(TransactionEntry entry, TransactionFilter filter, DateOnly today, IReadOnlyList<string>? tokens = null)
    {
        switch (filter.Segment)
        {
            case TransactionSegment.MoneyIn when !entry.IsRevenue:
            case TransactionSegment.MoneyOut when entry.IsRevenue:
                return false;
        }
        if (filter.Range(today) is { } range && !range.Contains(entry.Date))
            return false;
        if (filter.Category is { } category && !string.Equals(entry.Category, category, StringComparison.OrdinalIgnoreCase))
            return false;
        if (filter.PaymentMethod is { } method && !string.Equals(entry.PaymentMethod, method, StringComparison.OrdinalIgnoreCase))
            return false;
        if (filter.Receipt == ReceiptChoice.With && !entry.HasReceipt)
            return false;
        if (filter.Receipt == ReceiptChoice.Without && entry.HasReceipt)
            return false;
        if (filter.CounterpartyId is { } counterparty && !string.Equals(entry.CounterpartyId, counterparty, StringComparison.Ordinal))
            return false;
        var words = tokens ?? TransactionSearch.Tokens(filter.Search);
        return words.Count == 0 || TransactionSearch.Matches(entry, words);
    }

    public static List<TransactionEntry> Filter(IReadOnlyList<TransactionEntry> entries, TransactionFilter filter, DateOnly today)
    {
        var tokens = TransactionSearch.Tokens(filter.Search);
        return entries.Where(e => Matches(e, filter, today, tokens)).ToList();
    }

    public static int Count(IReadOnlyList<TransactionEntry> entries, TransactionFilter filter, DateOnly today)
    {
        var tokens = TransactionSearch.Tokens(filter.Search);
        return entries.Count(e => Matches(e, filter, today, tokens));
    }

    public static TransactionTotals Totals(IEnumerable<TransactionEntry> visible)
    {
        int booked = 0, pending = 0, ratePending = 0, inCount = 0, outCount = 0;
        decimal moneyIn = 0, moneyOut = 0;
        foreach (var entry in visible)
        {
            if (entry.IsPending)
            {
                pending++;
                continue;
            }
            if (entry.RatePending)
            {
                ratePending++;
                continue;
            }
            booked++;
            if (entry.IsRevenue)
            {
                inCount++;
                moneyIn += entry.Amount ?? 0;
            }
            else
            {
                outCount++;
                moneyOut += entry.Amount ?? 0;
            }
        }
        return new TransactionTotals(booked, pending, ratePending, inCount, outCount, moneyIn, moneyOut);
    }

    /// <summary>Newest day first; on each day the phone's items come first, newest first, then the books' records in the computer's order.</summary>
    public static IReadOnlyList<TransactionDay> Group(IEnumerable<TransactionEntry> visible, TransactionSegment segment, DateOnly today, DateOnly? historyFrom = null)
    {
        var days = new List<TransactionDay>();
        foreach (var group in visible.GroupBy(e => e.Date).OrderByDescending(g => g.Key))
        {
            var ordered = group
                .OrderBy(e => e.IsPending ? 0 : 1)
                .ThenByDescending(e => e.IsPending ? e.CreatedAt : DateTime.MinValue)
                .ThenBy(e => e.Order)
                .ToList();
            var rows = ordered.Select(e => TransactionRows.For(e, today)).ToList();
            for (var i = 0; i < rows.Count; i++)
                rows[i].ShowDivider = i < rows.Count - 1;
            var counted = ordered.Where(e => e.CountsInTotals).ToList();
            decimal? total = null;
            string? totalText = null;
            if (counted.Count > 0)
            {
                total = segment switch
                {
                    TransactionSegment.MoneyIn => counted.Sum(e => e.Amount ?? 0),
                    TransactionSegment.MoneyOut => counted.Sum(e => e.Amount ?? 0),
                    _ => counted.Sum(e => e.IsRevenue ? e.Amount ?? 0 : -(e.Amount ?? 0))
                };
                totalText = DayTotalText(total.Value, segment);
            }
            days.Add(new TransactionDay
            {
                Date = group.Key,
                Title = DateText.Day(group.Key, today),
                Total = total,
                TotalText = totalText,
                Rows = rows,
                HeaderPadding = days.Count == 0 ? new Thickness(4, 16, 4, 8) : new Thickness(4, 20, 4, 8)
            });
        }
        return days;
    }

    /// <summary>A day's total: money in and the net of a mixed day carry their sign, money out reads as a plain amount.</summary>
    public static string DayTotalText(decimal total, TransactionSegment segment) => segment switch
    {
        TransactionSegment.MoneyOut => Money.Display(total),
        _ => Money.Display(total, MoneyStyle.Signed, MoneyDirection.In)
    };

    /// <summary>"$4,210.50 across 38 expenses", and the phone's items that aren't in the books yet.</summary>
    public static string? SummaryText(TransactionTotals totals, TransactionSegment segment)
    {
        var parts = new List<string>();
        if (totals.BookedCount > 0)
        {
            parts.Add(segment switch
            {
                TransactionSegment.MoneyOut => totals.OutCount == 1
                    ? "{0} across 1 expense".TranslateFormat(Money.Display(totals.Out))
                    : "{0} across {1} expenses".TranslateFormat(Money.Display(totals.Out), Count(totals.OutCount)),
                TransactionSegment.MoneyIn => totals.InCount == 1
                    ? "{0} across 1 sale".TranslateFormat(Money.Display(totals.In))
                    : "{0} across {1} sales".TranslateFormat(Money.Display(totals.In), Count(totals.InCount)),
                _ => AllText(totals)
            });
        }
        if (totals.PendingCount > 0)
            parts.Add(totals.PendingCount == 1 ? "1 not in your books yet".Translate() : "{0} not in your books yet".TranslateFormat(totals.PendingCount));
        if (totals.RatePendingCount > 0)
            parts.Add(totals.RatePendingCount == 1 ? "1 waiting for an exchange rate".Translate() : "{0} waiting for an exchange rate".TranslateFormat(totals.RatePendingCount));
        if (parts.Count == 0)
            return null;
        if (totals.BookedCount == 0)
            return Capitalise(string.Join(", ", parts));
        return parts.Count switch
        {
            1 => parts[0],
            2 => "{0}, plus {1}".TranslateFormat(parts[0], parts[1]),
            _ => "{0}, plus {1} and {2}".TranslateFormat(parts[0], parts[1], parts[2])
        };
    }

    private static string Count(int count) => count.ToString("N0", PhoneLanguage.Culture);

    private static string AllText(TransactionTotals totals)
    {
        var amounts = (totals.InCount > 0, totals.OutCount > 0) switch
        {
            (true, true) => "{0} in and {1} out".TranslateFormat(Money.Display(totals.In), Money.Display(totals.Out)),
            (true, false) => "{0} in".TranslateFormat(Money.Display(totals.In)),
            _ => "{0} out".TranslateFormat(Money.Display(totals.Out))
        };
        return totals.BookedCount == 1
            ? "{0} across 1 transaction".TranslateFormat(amounts)
            : "{0} across {1} transactions".TranslateFormat(amounts, Count(totals.BookedCount));
    }

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpper(text[0], PhoneLanguage.Culture) + text[1..];
}

/// <summary>The words, avatar, amount and pill of each row.</summary>
public static class TransactionRows
{
    public const string Uncategorized = "Uncategorized";

    public static TransactionRow For(TransactionEntry entry, DateOnly today) =>
        entry.Booked is { } t ? Booked(entry, t, today) : Phone(entry, entry.Pending!);

    private static TransactionRow Booked(TransactionEntry entry, SnapTransaction t, DateOnly today)
    {
        var title = TitleOf(t);
        var (pill, kind, icon) = PillFor(t, today);
        return new TransactionRow
        {
            Entry = entry,
            Title = title,
            Subtitle = SubtitleOf(entry, t, title),
            LeadingName = t.CounterpartyName,
            Icon = string.IsNullOrWhiteSpace(t.CounterpartyName) ? KindIcon(entry.IsRevenue) : null,
            Amount = entry.RatePending ? null : t.Total,
            Direction = entry.IsRevenue ? MoneyDirection.In : MoneyDirection.Out,
            ValueText = entry.RatePending ? ForeignAmount(t.Total, t.Currency) : null,
            Meta = entry.RatePending ? "Rate pending".Translate() : null,
            PillText = pill,
            PillKind = kind,
            PillIcon = icon
        };
    }

    private static TransactionRow Phone(TransactionEntry entry, PendingItem item)
    {
        var isDraft = item.State == PendingState.Draft;
        var title = string.IsNullOrWhiteSpace(item.Title) ? PendingDescriber.KindName(item.Kind) : item.Title;
        var named = entry.CounterpartyName is not null;
        var (kind, icon, busy) = StatusPill.StyleFor(item.State);
        return new TransactionRow
        {
            Entry = entry,
            Title = title,
            Subtitle = isDraft ? SourceText(item.Source) : PhoneSubtitle(entry, title, item),
            LeadingName = named ? entry.CounterpartyName : title,
            Icon = isDraft ? Icons.DocumentScanner : named ? null : KindIcon(entry.IsRevenue),
            Amount = entry.ForeignCurrency is null ? entry.Amount : null,
            Direction = entry.IsRevenue ? MoneyDirection.In : MoneyDirection.Out,
            ValueText = entry.ForeignCurrency is { } code && entry.Amount is { } amount ? ForeignAmount(amount, code) : null,
            PillText = PendingText.Short(item),
            PillKind = kind,
            PillIcon = icon,
            PillBusy = busy
        };
    }

    public static string TitleOf(SnapTransaction t)
    {
        if (!string.IsNullOrWhiteSpace(t.CounterpartyName))
            return t.CounterpartyName;
        if (!string.IsNullOrWhiteSpace(t.Description))
            return t.Description;
        return t.Kind == SnapTransactionKind.Revenue ? "Revenue".Translate() : "Expense".Translate();
    }

    public static Geometry KindIcon(bool isRevenue) => isRevenue ? Icons.Payments : Icons.ShoppingBag;

    /// <summary>A category name to show, with the computer's "Uncategorized" in the phone's language.</summary>
    public static string? CategoryText(string? name) =>
        string.Equals(name?.Trim(), Uncategorized, StringComparison.OrdinalIgnoreCase) ? "Uncategorized".Translate() : name;

    /// <summary>Whether a category name says something; "Uncategorized" doesn't.</summary>
    public static bool IsMeaningful(string? category) =>
        !string.IsNullOrWhiteSpace(category) && !string.Equals(category, Uncategorized, StringComparison.OrdinalIgnoreCase);

    /// <summary>The invoice a sale came from, a refund's own words, the category, the description or the payment method, whichever says most.</summary>
    public static string? SubtitleOf(TransactionEntry entry, SnapTransaction t, string title)
    {
        var description = string.IsNullOrWhiteSpace(t.Description) || t.Description.Equals(title, StringComparison.OrdinalIgnoreCase)
            ? null
            : t.Description;
        if (t.Total < 0 && description is not null)
            return description;
        if (entry.InvoiceNumber is { } invoice)
            return "Invoice {0}".TranslateFormat(invoice);
        if (IsMeaningful(t.CategoryName))
            return t.CategoryName;
        if (description is not null)
            return description;
        return string.IsNullOrWhiteSpace(entry.PaymentLabel) ? null : entry.PaymentLabel;
    }

    /// <summary>Refund, Unpaid, Overdue or Partly paid; a paid record needs no pill.</summary>
    public static (string? Text, PillKind Kind, Geometry? Icon) PillFor(SnapTransaction t, DateOnly today)
    {
        if (t.Total < 0)
            return ("Refund".Translate(), PillKind.Neutral, null);
        if (t.Kind == SnapTransactionKind.Revenue)
        {
            return t.PaymentStatus?.ToLowerInvariant() switch
            {
                "unpaid" when t.DueDate is { } due && due < today => ("Overdue".Translate(), PillKind.Critical, Icons.WarningOutline),
                "unpaid" => ("Unpaid".Translate(), PillKind.Warning, null),
                "partial" => ("Partly paid".Translate(), PillKind.Partial, null),
                _ => (null, PillKind.Neutral, null)
            };
        }
        if (t.IsBill && !t.IsPaid)
        {
            return t.DueDate is { } due && due < today
                ? ("Overdue".Translate(), PillKind.Critical, Icons.WarningOutline)
                : ("Unpaid".Translate(), PillKind.Warning, null);
        }
        return (null, PillKind.Neutral, null);
    }

    /// <summary>"84.20 EUR": an amount the computer hasn't turned into the company's money yet.</summary>
    public static string ForeignAmount(decimal amount, string currency) =>
        DisplaySettings.Current.HideAmounts
            ? Money.HiddenText
            : (amount < 0 ? Money.MinusSign : string.Empty) + Money.Number(Math.Abs(amount), 2) + "\u00A0" + currency.ToUpperInvariant();

    public static string SourceText(string? source) => source switch
    {
        PhoneOpSources.Scan => "Scanned on this phone".Translate(),
        PhoneOpSources.Share => "Shared to this phone".Translate(),
        _ => "Added on this phone".Translate()
    };

    private static string PhoneSubtitle(TransactionEntry entry, string title, PendingItem item)
    {
        if (!string.IsNullOrWhiteSpace(entry.Description) && !entry.Description.Equals(title, StringComparison.OrdinalIgnoreCase))
            return entry.Description;
        if (!string.IsNullOrWhiteSpace(entry.PaymentLabel))
            return entry.PaymentLabel;
        return SourceText(item.Source);
    }
}
