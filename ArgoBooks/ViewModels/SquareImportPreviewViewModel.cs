using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One day of one location in the Square preview, or the totals under them.</summary>
public sealed record SquareDayRow(
    string Day, string Orders, string GrossSales, string Discounts, string Refunds, string NetSales, string Tax, string Tips, string CardFees,
    bool IsTotal = false);

/// <summary>One payout in the Square preview and the deposit it matched in Bank Matching.</summary>
public sealed record SquarePayoutRow(string Arrives, string Covers, string Amount, string Match, SquarePayoutMatch State)
{
    public bool IsMatched => State == SquarePayoutMatch.Matched;
    public bool IsWaiting => State == SquarePayoutMatch.AwaitingStatement;
    public bool IsNotFound => State == SquarePayoutMatch.NotFound;
}

/// <summary>The Square preview: each day's sales and the payouts with their bank deposits, so nothing is saved until the seller chooses Import.</summary>
public partial class SquareImportPreviewViewModel : ViewModelBase, ICompanyWindow
{
    private const string Minus = "\u2212";

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _taxHeader = string.Empty;

    public ObservableCollection<SquareDayRow> Days { get; } = [];

    public ObservableCollection<SquarePayoutRow> Payouts { get; } = [];

    /// <summary>Where each part goes, in the Shopify preview's shape.</summary>
    public ObservableCollection<ShopifyPreviewRow> Destinations { get; } = [];

    [ObservableProperty]
    private string? _daysNote;

    [ObservableProperty]
    private string? _payoutsNote;

    private TaskCompletionSource<bool>? _completionSource;

    /// <summary>Shows what the sync found and returns true when the seller chooses Import.</summary>
    public Task<bool> ShowAsync(SquareSyncPreview preview, CompanyData data, IReadOnlyList<DateTime> closedDays, int leftOut = 0)
    {
        _completionSource?.TrySetResult(false);
        var money = CurrencyInfo.GetByCode(preview.Currency);
        string Amount(decimal value) => money.Format(value);
        string Less(decimal value) => value == 0 ? "-" : Minus + money.Format(value);

        var square = data.Settings.Integrations.Square;
        var taxName = square.TaxCodes.Count == 1 ? square.TaxCodes[0].SquareName : "Tax".Translate();
        TaxHeader = taxName;

        Days.Clear();
        var showLocation = preview.Days.Select(d => d.LocationName).Distinct().Count() > 1;
        foreach (var day in preview.Days.OrderBy(d => d.Date).ThenBy(d => d.LocationName))
        {
            Days.Add(new SquareDayRow(
                showLocation ? "{0}, {1}".TranslateFormat(DayText(day.Date), day.LocationName) : DayText(day.Date),
                day.Orders.ToString("N0"), Amount(day.GrossSales), Less(day.Discounts), Less(day.Refunds), Amount(day.NetSales),
                Amount(day.Tax), Amount(day.Tips), Less(day.CardFees)));
        }
        Days.Add(new SquareDayRow("Total".Translate(), preview.Days.Sum(d => d.Orders).ToString("N0"),
            Amount(preview.Days.Sum(d => d.GrossSales)), Less(preview.Days.Sum(d => d.Discounts)), Less(preview.Days.Sum(d => d.Refunds)),
            Amount(preview.Days.Sum(d => d.NetSales)), Amount(preview.Days.Sum(d => d.Tax)), Amount(preview.Days.Sum(d => d.Tips)),
            Less(preview.Days.Sum(d => d.CardFees)), IsTotal: true));
        var notes = new List<string>();
        if (closedDays.Count > 0)
            notes.Add("No sales on {0}.".TranslateFormat(string.Join(", ", closedDays.Select(DateFormatService.Format))));
        if (preview.UpdatedDays == 1)
            notes.Add("1 day already in your books is updated with Square's latest figures.".Translate());
        else if (preview.UpdatedDays > 1)
            notes.Add("{0} days already in your books are updated with Square's latest figures.".TranslateFormat(preview.UpdatedDays));
        if (leftOut > 0)
            notes.Add(IntegrationImportFlow.FiledText(leftOut));
        DaysNote = notes.Count == 0 ? null : string.Join(" ", notes);

        Payouts.Clear();
        foreach (var payout in preview.Payouts.OrderBy(p => p.ArrivalDate))
            Payouts.Add(new SquarePayoutRow(DateFormatService.Format(payout.ArrivalDate), CoversText(payout, preview), Amount(payout.Amount),
                MatchText(payout), payout.Match));
        var waiting = preview.Payouts.Count(p => p.Match == SquarePayoutMatch.AwaitingStatement);
        var statementLines = data.BankImportSessions.SelectMany(s => s.Lines).ToList();
        PayoutsNote = waiting == 0
            ? null
            : statementLines.Count == 0
                ? "Import your bank statement and the payouts are matched by themselves.".Translate()
                : "Bank statements are imported up to {0}. Import the next one and the rest are matched by themselves.".TranslateFormat(
                    DateFormatService.Format(statementLines.Max(l => l.Date)));

        Destinations.Clear();
        var sales = preview.Days.Count;
        var salesCategory = CategoryName(data, square.SalesCategoryId, "Square sales");
        var tipsCategory = CategoryName(data, square.TipsCategoryId, "Tips");
        var feesCategory = CategoryName(data, square.FeesCategoryId, "Card processing fees");
        Destinations.Add(new ShopifyPreviewRow(
            (sales == 1 ? "1 sale → Revenue, {0}" : "{1} sales → Revenue, {0}").TranslateFormat(salesCategory, sales),
            Amount(preview.Days.Sum(d => d.GrossSales - d.Discounts)), false));
        Destinations.Add(new ShopifyPreviewRow("{0}, on {1} sales".TranslateFormat(taxName, sales), Amount(preview.Days.Sum(d => d.Tax)), true));
        Destinations.Add(new ShopifyPreviewRow("Tips, a line on each sale in {0}".TranslateFormat(tipsCategory), Amount(preview.Days.Sum(d => d.Tips)), true));
        var refunds = preview.Days.Count(d => d.Refunds > 0);
        if (refunds > 0)
            Destinations.Add(new ShopifyPreviewRow(
                refunds == 1 ? "1 day's refunds → a return on that day's sale".Translate() : "{0} days' refunds → a return on each day's sale".TranslateFormat(refunds),
                Minus + Amount(preview.Days.Sum(d => d.Refunds)), false));
        Destinations.Add(new ShopifyPreviewRow("Card fees → Expenses, {0}, one a day".TranslateFormat(feesCategory), Less(preview.Days.Sum(d => d.CardFees)), false));
        Destinations.Add(new ShopifyPreviewRow(
            preview.Payouts.Count == 1 ? "1 payout → Banking, ready to match".Translate() : "{0} payouts → Banking, ready to match".TranslateFormat(preview.Payouts.Count),
            Amount(preview.Payouts.Sum(p => p.Amount)), false));

        var locations = string.Join(", ", preview.Days.Select(d => d.LocationName).Distinct());
        Subtitle = preview.Days.Count == 0
            ? "Nothing goes into your books until you choose Import.".Translate()
            : "{0}, {1} to {2}. Nothing goes into your books until you choose Import.".TranslateFormat(locations,
                DateFormatService.Format(preview.Days.Min(d => d.Date)), DateFormatService.Format(preview.Days.Max(d => d.Date)));
        _completionSource = new TaskCompletionSource<bool>();
        IsOpen = true;
        return _completionSource.Task;
    }

    private static string DayText(DateTime date) => "{0} {1}".TranslateFormat(date.ToString("ddd"), DateFormatService.Format(date));

    /// <summary>"Sales of Dec 28", or "Sales of Dec 31 to Jan 3" for a payout after a holiday or a weekend.</summary>
    private static string CoversText(SquarePayout payout, SquareSyncPreview preview)
    {
        var earlier = preview.Payouts.Where(p => p.ArrivalDate < payout.ArrivalDate).Select(p => p.ArrivalDate).DefaultIfEmpty(DateTime.MinValue).Max();
        var days = preview.Days.Where(d => d.Date < payout.ArrivalDate && d.Date >= earlier).Select(d => d.Date).Distinct().OrderBy(d => d).ToList();
        return days.Count switch
        {
            0 => "-",
            1 => "Sales of {0}".TranslateFormat(DateFormatService.Format(days[0])),
            _ => "Sales of {0} to {1}".TranslateFormat(DateFormatService.Format(days[0]), DateFormatService.Format(days[^1]))
        };
    }

    private static string MatchText(SquarePayout payout) => payout.Match switch
    {
        SquarePayoutMatch.Matched => "Matched to \u201c{0}\u201d on {1}".TranslateFormat(payout.BankLineDescription ?? string.Empty,
            DateFormatService.Format(payout.BankLineDate ?? payout.ArrivalDate)),
        SquarePayoutMatch.AwaitingStatement => "Waiting for your next bank statement".Translate(),
        _ => "No deposit for this amount in your bank statement".Translate()
    };

    private static string CategoryName(CompanyData data, string? id, string fallback) =>
        (id == null ? null : data.GetCategory(id)?.Name) ?? fallback.Translate();

    [RelayCommand]
    private void Import() => Close(true);

    [RelayCommand]
    private void Cancel() => Close(false);

    /// <summary>Cancels the sync, since the company it was going to import into has closed.</summary>
    public void CloseForCompanyChange() => Close(false);

    private void Close(bool import)
    {
        IsOpen = false;
        _completionSource?.TrySetResult(import);
        _completionSource = null;
    }
}
