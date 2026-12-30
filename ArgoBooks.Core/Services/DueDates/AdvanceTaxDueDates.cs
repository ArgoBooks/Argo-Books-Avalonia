using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.TaxReturn;
using ArgoBooks.Core.Services.TaxReturn.India;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>
/// The advance tax an Indian sole proprietor or HUF pays during the year once the year's tax reaches ₹10,000: one payment by 15 March under the
/// presumptive scheme, else four instalments, each for the estimate the Tax Return Summary gives on the day.
/// </summary>
public sealed class AdvanceTaxDueDates(SalesTaxRulesService? salesTax = null) : IDueDateProvider
{
    /// <summary>The screen that records advance tax payments, which the app registers an opener for.</summary>
    public const string Opens = "advance-tax";

    public string Id => "income-tax";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => IndiaIncomeTax.IsIndia(data) ? [DueDateKind.IncomeTax] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        var data = query.Data;
        if (!IndiaIncomeTax.IsIndia(data) || TaxSummaryService.FormFor(data) == null)
            return [];

        var start = IndiaFinancialYear.StartOf(query.Today);
        var summary = IndiaIncomeTax.Build(data, start.Year + 1, query.Today, salesTax);
        if (!summary.AdvanceTaxDue)
            return [];

        var single = summary.Instalments.Count == 1;
        // Each instalment is the year's tax due by its date, so the latest missed one already holds what the earlier missed ones owe.
        var latestMissed = summary.Instalments.LastOrDefault(i => i.StillToPay > 0m && i.Due.Date < query.Today.Date)?.Due;
        return summary.Instalments.Select(instalment => new DueDateItem
        {
            Id = single ? $"income-tax:advance:{summary.YearName}" : $"income-tax:advance:{summary.YearName}:{instalment.Due:MM-dd}",
            Date = instalment.Due,
            Kind = DueDateKind.IncomeTax,
            What = single
                ? new DueText("Advance tax: the whole year")
                : new DueText("Advance tax: {0} of the year's tax", IndiaIncomeTax.Percent(instalment.Percent)),
            For = DueText.FinancialYear(instalment.Due),
            Amount = instalment.StillToPay > 0m && (instalment.Due.Date >= query.Today.Date || instalment.Due == latestMissed) ? instalment.StillToPay : null,
            Task = DueDateTask.Pay,
            IsReady = true,
            DoneOn = instalment.StillToPay == 0m ? instalment.PaidOn ?? instalment.Due : null,
            Opens = Opens,
        }).ToList();
    }
}
