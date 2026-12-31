using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Settings;

/// <summary>
/// Whether a German business was over the turnover that lets it keep sending paper or PDF invoices until
/// the end of 2027 (§ 27 Abs. 38 Nr. 2 UStG: total turnover of the year before at most EUR 800,000).
/// </summary>
public static class GermanTurnover
{
    /// <summary>The most a business may have turned over in the year before to keep its paper invoices.</summary>
    public const decimal Threshold = 800_000m;

    /// <summary>The sales in the books for a calendar year, before tax and in euros, or null when there are none or one has no rate.</summary>
    public static decimal? InYear(CompanyData data, int year)
    {
        var total = 0m;
        var any = false;
        foreach (var revenue in data.Revenues.Where(r => r.Date.Year == year))
        {
            if (DisplayCurrency.FromNative(revenue.Total - revenue.TaxAmount, revenue.OriginalCurrency, "EUR", revenue.Date) is not { } euros)
                return null;
            total += euros;
            any = true;
        }
        return any ? total : null;
    }

    /// <summary>True when the books show more than the threshold for the year, or null when they can't tell.</summary>
    public static bool? OverThreshold(CompanyData data, int year) => InYear(data, year) is { } total ? total > Threshold : null;
}
