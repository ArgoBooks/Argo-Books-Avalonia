using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels.Dashboard;

/// <summary>
/// Shared calculation helpers used by dashboard widgets and the main dashboard ViewModel.
/// </summary>
public static class DashboardCalculations
{
    public static (DateTime prevStart, DateTime prevEnd) GetComparisonPeriod()
    {
        var chartSettings = ChartSettingsService.Instance;
        return ComparisonPeriod.For(
            DateRangePresetExtensions.ParseDateRange(chartSettings.SelectedDateRange),
            chartSettings.StartDate, chartSettings.EndDate);
    }

    /// <summary>
    /// The Total Revenue figure (Rule 1, Rule 2, §8): collected revenue less refunds, each converted at
    /// its own date, or Pending. The dashboard card and the Revenue page card both show this.
    /// </summary>
    public static string FormatRevenue(CompanyData data, DateTime start, DateTime end) =>
        FormatOrPending(DashboardFigures.Revenue(data, start, end, CurrencyService.CurrentCurrencyCode));

    /// <summary>
    /// The Total Expenses figure (§9): every expense, tax included, each converted at its own date, or
    /// Pending. The dashboard card and the Expenses page card both show this.
    /// </summary>
    public static string FormatExpenses(CompanyData data, DateTime start, DateTime end) =>
        FormatOrPending(DashboardFigures.Expenses(data, start, end, CurrencyService.CurrentCurrencyCode));

    private static string FormatOrPending(decimal? amount) =>
        amount is { } value ? CurrencyService.Format(value) : CurrencyService.PendingMarker;

    /// <summary>This month so far, as the dashboard's This Month preset has it.</summary>
    public static (DateTime Start, DateTime End) ThisMonth() => DatePresetNames.GetDateRange(DatePresetNames.ThisMonth);

    public static bool HasSufficientPriorData(CompanyData data, DateTime prevStartDate) =>
        DashboardFigures.HasSufficientPriorData(data, prevStartDate);

    public static double? CalculatePercentageChange(decimal previous, decimal current) =>
        DashboardFigures.PercentageChange(previous, current);

    public static string? FormatPercentageChange(double? change)
    {
        if (!change.HasValue) return null;
        return $"{Math.Abs(change.Value):F1}%";
    }
}
