using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>One filing period of a registration, in the currency it files in, with plain words for what it owes.</summary>
public sealed partial class SalesTaxPeriod : ObservableObject
{
    public SalesTaxPeriod(SnapSalesTaxRow row, CurrencyInfo company, DateOnly today)
    {
        Row = row;
        Currency = InsightsFormat.CurrencyFor(row.Currency, company);
        Label = row.PeriodLabel;
        RangeText = InsightsFormat.Range(row.PeriodStart, row.PeriodEnd, today);
        (PillText, PillKind) = row.Status switch
        {
            SnapSalesTaxStatus.Overdue => ("Overdue".Translate(), PillKind.Critical),
            SnapSalesTaxStatus.Due => ("Due soon".Translate(), PillKind.Warning),
            SnapSalesTaxStatus.Filed => ("Filed".Translate(), PillKind.Success),
            SnapSalesTaxStatus.NothingToPay => ("Nothing to pay".Translate(), PillKind.Neutral),
            _ => ("In progress".Translate(), PillKind.Neutral)
        };
        DueText = row.Filed || row.Status == SnapSalesTaxStatus.Filed
            ? row.FiledOn is { } filed ? "Filed {0}".TranslateFormat(InsightsFormat.DateWithYear(filed)) : "Filed".Translate()
            : row.DueDate is not { } due ? null
            : row.Status == SnapSalesTaxStatus.Overdue ? "Was due {0} · {1}".TranslateFormat(InsightsFormat.DateWithYear(due), DateText.Due(due, today))
            : row.Status == SnapSalesTaxStatus.NothingToPay ? null
            : due.DayNumber - today.DayNumber is > 0 and <= 30 ? "{0} · Due {1}".TranslateFormat(DateText.Due(due, today), InsightsFormat.DateWithYear(due)) : "Due {0}".TranslateFormat(InsightsFormat.DateWithYear(due));
    }

    public SnapSalesTaxRow Row { get; }

    public CurrencyInfo Currency { get; }

    public string Label { get; }

    public string RangeText { get; }

    public decimal Collected => Row.Collected;

    public decimal Refunded => Row.Refunded;

    public bool HasRefunded => Row.Refunded != 0;

    public decimal Claimable => Row.Claimable;

    /// <summary>"You owe", "Refund due" or "Nothing to pay": a refund is never shown as a negative amount.</summary>
    public string OweLabel => Row.Owed > 0 ? "You owe".Translate() : Row.Owed < 0 ? "Refund due".Translate() : "Nothing to pay".Translate();

    public decimal OweAmount => Math.Abs(Row.Owed);

    public MoneyDirection OweDirection => Row.Owed < 0 ? MoneyDirection.In : MoneyDirection.None;

    public string PillText { get; }

    public PillKind PillKind { get; }

    public Geometry? PillIcon => Row.Status == SnapSalesTaxStatus.Overdue ? Icons.WarningOutline : null;

    /// <summary>"Filed Oct 25, 2026", "Due in 5 days · Due Jan 31, 2027" or "Was due Jan 31, 2026 · 12 days overdue".</summary>
    public string? DueText { get; }

    public bool HasDueText => !string.IsNullOrEmpty(DueText);

    public bool IsPending => Row.Pending;

    /// <summary>The short line under a past period's name: what it owes and when it was filed or is due.</summary>
    public string Summary => Row.Owed == 0 ? DueText ?? OweLabel : DueText is null ? OweLabel : OweLabel + " · " + DueText;

    /// <summary>Whether the breakdown under a past period is open.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public bool HasDivider { get; init; }
}

/// <summary>One registration: the agency, its current period and its earlier ones.</summary>
public sealed class SalesTaxCard
{
    /// <summary>The registration id, or empty for a company that files one return without registrations.</summary>
    public required string RegistrationId { get; init; }

    public required string Agency { get; init; }

    public string? Subtitle { get; init; }

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    public required SalesTaxPeriod Current { get; init; }

    public IReadOnlyList<SalesTaxPeriod> Past { get; init; } = [];

    public int FiledCount { get; init; }

    public string PastText => FiledCount switch
    {
        0 => Past.Count == 0 ? "No earlier periods".Translate() : "Earlier periods".Translate(),
        1 => "1 filed period".Translate(),
        _ => "{0} filed periods".TranslateFormat(FiledCount)
    };

    public string Route => SalesTaxViewModel.RouteFor(RegistrationId);
}

/// <summary>Sales tax: one card per registration with the current period, what was collected and can be claimed back, and what is owed or refunded.</summary>
public sealed partial class SalesTaxViewModel : InsightsViewModel
{
    /// <summary>The route segment for a company that files without registrations.</summary>
    public const string NoRegistration = "_";

    public SalesTaxViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    [ObservableProperty]
    public partial IReadOnlyList<SalesTaxCard> Cards { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasCards { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    protected override void OnBooksChanged() => Rebuild();

    public static string RouteFor(string registrationId) =>
        "salestax/" + Uri.EscapeDataString(string.IsNullOrEmpty(registrationId) ? NoRegistration : registrationId);

    [RelayCommand]
    private void OpenCard(SalesTaxCard? card)
    {
        if (card is not null)
            Open(card.Route);
    }

    /// <summary>The cards, the most urgent first: overdue, then due soon, then periods still open.</summary>
    public static IReadOnlyList<SalesTaxCard> BuildCards(PhoneSnapshot books, CurrencyInfo company, DateOnly today) =>
        books.Figures.SalesTax
            .GroupBy(r => r.RegistrationId ?? string.Empty)
            .Select(g => BuildCard(books, g.Key, g.ToList(), company, today))
            .OrderBy(c => Urgency(c.Current.Row))
            .ThenBy(c => c.Current.Row.DueDate ?? DateOnly.MaxValue)
            .ThenBy(c => c.Agency, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>The period a card leads with: the oldest one overdue, else the oldest due, else the newest still open, else the newest.</summary>
    public static SnapSalesTaxRow CurrentPeriod(IReadOnlyList<SnapSalesTaxRow> rows)
    {
        var newestFirst = rows.OrderByDescending(r => r.PeriodEnd).ToList();
        return newestFirst.LastOrDefault(r => r.Status == SnapSalesTaxStatus.Overdue)
            ?? newestFirst.LastOrDefault(r => r.Status == SnapSalesTaxStatus.Due)
            ?? newestFirst.FirstOrDefault(r => r.Status == SnapSalesTaxStatus.Open)
            ?? newestFirst[0];
    }

    public static SalesTaxCard BuildCard(PhoneSnapshot books, string registrationId, IReadOnlyList<SnapSalesTaxRow> rows, CurrencyInfo company, DateOnly today)
    {
        var current = CurrentPeriod(rows);
        var registration = books.Company.TaxRegistrations.FirstOrDefault(r => r.Id == registrationId);
        var past = rows.Where(r => !ReferenceEquals(r, current)).OrderByDescending(r => r.PeriodEnd).ToList();
        var subtitle = registration is null ? null
            : string.Join(" · ", new[] { registration.Number, registration.Frequency, registration.Region }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new SalesTaxCard
        {
            RegistrationId = registrationId,
            Agency = !string.IsNullOrWhiteSpace(registration?.Agency) ? registration!.Agency
                : !string.IsNullOrWhiteSpace(current.Agency) ? current.Agency
                : "Sales tax".Translate(),
            Subtitle = string.IsNullOrEmpty(subtitle) ? null : subtitle,
            Current = new SalesTaxPeriod(current, company, today),
            Past = past.Select((r, i) => new SalesTaxPeriod(r, company, today) { HasDivider = i > 0 }).ToList(),
            FiledCount = rows.Count(r => r.Filed || r.Status == SnapSalesTaxStatus.Filed)
        };
    }

    private static int Urgency(SnapSalesTaxRow row) => row.Status switch
    {
        SnapSalesTaxStatus.Overdue => 0,
        SnapSalesTaxStatus.Due => 1,
        SnapSalesTaxStatus.Open when row.Owed > 0 => 2,
        SnapSalesTaxStatus.Open => 3,
        _ => 4
    };

    private void Rebuild()
    {
        UpdateNotice();
        Cards = Snapshot is { } books ? BuildCards(books, CompanyCurrency, DateText.Today) : [];
        HasCards = Cards.Count > 0;
        ShowEmpty = Snapshot is not null && !HasCards;
    }
}

/// <summary>One registration's sales tax: the current period in full, then every earlier period with its breakdown a tap away.</summary>
public sealed partial class SalesTaxDetailViewModel : InsightsViewModel
{
    private readonly string _registrationId;

    public SalesTaxDetailViewModel(string? registrationId, IBooksHub? hub = null) : base(hub)
    {
        _registrationId = registrationId is null or SalesTaxViewModel.NoRegistration ? string.Empty : registrationId;
        Rebuild();
    }

    [ObservableProperty]
    public partial SalesTaxCard? Card { get; private set; }

    [ObservableProperty]
    public partial bool HasCard { get; private set; }

    [ObservableProperty]
    public partial bool ShowMissing { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "Sales tax".Translate();

    public bool HasPast => Card?.Past.Count > 0;

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void Toggle(SalesTaxPeriod? period)
    {
        if (period is not null)
            period.IsExpanded = !period.IsExpanded;
    }

    private void Rebuild()
    {
        UpdateNotice();
        var rows = Snapshot?.Figures.SalesTax.Where(r => (r.RegistrationId ?? string.Empty) == _registrationId).ToList() ?? [];
        Card = Snapshot is { } books && rows.Count > 0
            ? SalesTaxViewModel.BuildCard(books, _registrationId, rows, CompanyCurrency, DateText.Today)
            : null;
        HasCard = Card is not null;
        ShowMissing = Snapshot is not null && Card is null;
        Title = Card?.Agency ?? "Sales tax".Translate();
        OnPropertyChanged(nameof(HasPast));
    }
}
