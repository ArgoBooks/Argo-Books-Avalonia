using System.Globalization;
using ArgoBooks.Mobile.UI.Controls.Charts;
using ArgoBooks.Mobile.UI.Formatting;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>One age group of what customers owe, with its bar shaded darker as it ages.</summary>
public sealed record AgingMeter(string Label, decimal Amount, double Fraction, string? ShareText, bool IsOverdue, int Shade)
{
    public bool HasShare => !string.IsNullOrEmpty(ShareText);
}

/// <summary>An open invoice under its age group.</summary>
public sealed record ReceivableRow(string InvoiceId, string Customer, string Subtitle, decimal? Amount, string? ValueText, string? PillText)
{
    /// <summary>Every row but the first has a hairline above it.</summary>
    public bool HasDivider { get; init; }
}

/// <summary>An age group's heading and the invoices in it, most overdue first.</summary>
public sealed record AgingGroup(string Title, decimal Amount, IReadOnlyList<ReceivableRow> Rows);

/// <summary>Who owes you by age: the computer's totals per age group, then the invoices that make up each group.</summary>
public sealed partial class ReceivablesViewModel : InsightsViewModel
{
    public static readonly string[] BucketNames = ["Current", "1 to 30 days", "31 to 60 days", "61 to 90 days", "Over 90 days"];

    public ReceivablesViewModel(IBooksHub? hub = null) : base(hub)
    {
        Rebuild();
    }

    [ObservableProperty]
    public partial decimal Outstanding { get; private set; }

    [ObservableProperty]
    public partial string CountText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? OverdueText { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<AgingMeter> Meters { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AgingGroup> Groups { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasOwed { get; private set; }

    [ObservableProperty]
    public partial bool ShowEmpty { get; private set; }

    [ObservableProperty]
    public partial string? Note { get; private set; }

    protected override void OnBooksChanged() => Rebuild();

    [RelayCommand]
    private void OpenInvoice(ReceivableRow? row)
    {
        if (row is not null)
            Open(Routes.Invoice(row.InvoiceId));
    }

    [RelayCommand]
    private void NewInvoice() => Open(Routes.NewInvoice);

    /// <summary>The age group of an invoice on a day: 0 when not yet late, then 1 to 30, 31 to 60, 61 to 90 and over 90 days late.</summary>
    public static int Bucket(DateOnly due, DateOnly today)
    {
        var late = today.DayNumber - due.DayNumber;
        return late <= 0 ? 0 : late <= 30 ? 1 : late <= 60 ? 2 : late <= 90 ? 3 : 4;
    }

    private void Rebuild()
    {
        UpdateNotice();
        if (Snapshot is not { } books)
        {
            HasOwed = ShowEmpty = false;
            Meters = [];
            Groups = [];
            return;
        }

        var owed = books.Figures.Receivables;
        var aging = owed.Aging;
        var company = CurrencyInfo.From(books.Company.Currency);
        var open = books.Lists.Invoices.Where(i => i.IsOpen && !i.IsDraft).ToList();
        HasOwed = owed.Outstanding > 0 || open.Count > 0;
        ShowEmpty = !HasOwed;
        Outstanding = owed.Outstanding;
        CountText = InsightsFormat.Count(owed.OutstandingCount, "invoice", "invoices");
        OverdueText = owed.OverdueCount > 0 ? $"{owed.OverdueCount} overdue" : null;
        Note = owed.Pending || aging.Pending ? "Some invoices wait for an exchange rate, so these totals may change." : null;

        decimal[] amounts = [aging.Current, aging.Days1To30, aging.Days31To60, aging.Days61To90, aging.Over90];
        var largest = amounts.Max();
        var total = aging.Total > 0 ? aging.Total : amounts.Sum();
        Meters = amounts.Select((amount, i) => new AgingMeter(
            BucketNames[i],
            amount,
            largest <= 0 ? 0 : (double)(amount / largest),
            amount <= 0 || total <= 0 ? null : Share(amount, total),
            i > 0 && amount > 0,
            i)).ToList();

        var today = books.Today == default ? DateText.Today : books.Today;
        Groups = open
            .GroupBy(i => Bucket(i.DueDate, today))
            .OrderByDescending(g => g.Key)
            .Select(g => new AgingGroup(
                BucketNames[g.Key],
                amounts[g.Key],
                g.OrderBy(i => i.DueDate).ThenBy(i => i.Number, StringComparer.Ordinal)
                    .Select((i, index) => Row(i, today, company) with { HasDivider = index > 0 }).ToList()))
            .ToList();
    }

    private static string Share(decimal amount, decimal total)
    {
        var percent = amount / total * 100;
        return percent < 0.5m
            ? "Under 1% of what you're owed"
            : Math.Round(percent, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "% of what you're owed";
    }

    // A row waiting for an exchange rate shows its own currency, never the company's.
    private static ReceivableRow Row(SnapInvoice invoice, DateOnly today, CurrencyInfo company)
    {
        var subtitle = string.Join(" · ", new[] { invoice.Number, DateText.Due(invoice.DueDate, today) }.Where(s => !string.IsNullOrEmpty(s)));
        if (invoice.Pending)
        {
            var currency = InsightsFormat.CurrencyFor(invoice.Currency, company);
            return new ReceivableRow(invoice.Id, invoice.CustomerName, subtitle, null,
                Money.Display(invoice.OriginalBalance, MoneyStyle.Exact, MoneyDirection.None, currency), "Rate pending");
        }
        return new ReceivableRow(invoice.Id, invoice.CustomerName, subtitle, invoice.Balance, null, null);
    }
}

/// <summary>A meter bar shaded by age: the first age group lightest and the oldest darkest, all one hue.</summary>
public sealed class AgingMeterBar : MeterBar
{
    public static readonly StyledProperty<int> ShadeProperty =
        AvaloniaProperty.Register<AgingMeterBar, int>(nameof(Shade));

    public AgingMeterBar()
    {
        ActualThemeVariantChanged += (_, _) => UpdateFill();
        AttachedToVisualTree += (_, _) => UpdateFill();
    }

    public int Shade
    {
        get => GetValue(ShadeProperty);
        set => SetValue(ShadeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ShadeProperty)
            UpdateFill();
    }

    private void UpdateFill() => Fill = ArgoBooks.Mobile.UI.Controls.ThemeBrushes.Get(this, "Aging" + Math.Clamp(Shade, 0, 4) + "Brush");
}
