using System.Globalization;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>One line of the statement: a sales account, a fee, or a line of the profit and loss.</summary>
public sealed record StatementRow(string Label, string Amount, string? Detail = null, bool IsLeftOut = false, bool IsTotal = false, string? Share = null,
    string? Compare = null, bool IsHigh = false)
{
    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool HasShare => !string.IsNullOrEmpty(Share);

    public bool HasCompare => !string.IsNullOrEmpty(Compare);
}

/// <summary>A monthly report laid out as the statement both sides see: gross sales, the fees on them, how they are paid, and the profit and loss.</summary>
public sealed class RoyaltyStatementParts
{
    public RoyaltyStatementParts(FranchiseTemplate template, MonthlyReport report, FranchiseAgreement agreement,
        IReadOnlyDictionary<string, decimal>? systemShares = null)
    {
        foreach (var line in report.Sales.Where(s => s.Counts))
            SalesRows.Add(new StatementRow($"{line.Account}  {line.Name}", FranchiseText.Money(line.Amount)));
        if (report.Refunds != 0 && template.RefundsComeOff)
            SalesRows.Add(new StatementRow("Refunds to customers".Translate(), FranchiseText.Money(-report.Refunds)));
        foreach (var line in report.Sales.Where(s => !s.Counts))
            LeftOutRows.Add(new StatementRow($"{line.Account}  {line.Name}", FranchiseText.Money(line.Amount), line.LeftOutBecause, IsLeftOut: true));

        GrossSales = FranchiseText.Money(report.GrossSales);
        foreach (var fee in report.Fees)
        {
            var basis = fee.Basis == FeeBasis.PercentOfGrossSales
                ? "{0} of {1}".TranslateFormat(FranchiseText.Percent(fee.Rate), GrossSales)
                : "Each month".Translate();
            FeeRows.Add(new StatementRow(fee.Name, FranchiseText.Money(fee.Amount), basis));
        }
        FeesBeforeTax = FranchiseText.Money(report.FeesBeforeTax);
        TaxLabel = "{0} {1} on the fees".TranslateFormat(report.SalesTaxName, FranchiseText.Percent(report.SalesTaxRate));
        Tax = FranchiseText.Money(report.SalesTax);
        Total = FranchiseText.Money(report.Total);
        MonthName = FranchiseText.Month(report.Month);

        var day = report.PaymentDate.ToString("dddd, MMMM d, yyyy", CultureInfo.CurrentCulture);
        PaymentText = agreement.Collection == FeeCollection.PreAuthorizedDebit
            ? "{0} collects {1} by pre-authorized debit on {2}, from the account ending {3}.".TranslateFormat(
                template.HeadOffice.LegalName, Total, day, agreement.AccountEnding ?? "-")
            : "Pay {0} to {1} by {2}.".TranslateFormat(Total, template.HeadOffice.LegalName, day);

        foreach (var figure in ReportLayoutFigures.For(template, report))
        {
            string? compare = null;
            var high = false;
            if (figure.Share is { } share && systemShares?.TryGetValue(figure.Title, out var system) == true)
            {
                compare = "System {0}".TranslateFormat(FranchiseText.Share(system));
                high = !figure.IsTotal && share - system > 0.015m;
            }
            LayoutRows.Add(new StatementRow(figure.Title, FranchiseText.Money(figure.Amount), null, IsTotal: figure.IsTotal,
                Share: figure.Share is { } s ? FranchiseText.Share(s) : null, Compare: compare, IsHigh: high));
        }
    }

    public List<StatementRow> SalesRows { get; } = [];

    public List<StatementRow> LeftOutRows { get; } = [];

    public bool HasLeftOut => LeftOutRows.Count > 0;

    public string GrossSales { get; }

    public List<StatementRow> FeeRows { get; } = [];

    public string FeesBeforeTax { get; }

    public string TaxLabel { get; }

    public string Tax { get; }

    public string Total { get; }

    public string MonthName { get; }

    public string PaymentText { get; }

    public List<StatementRow> LayoutRows { get; } = [];

    public bool HasProfitAndLoss => LayoutRows.Count > 0;
}

/// <summary>The few ways franchise figures are written, so every franchise window says them the same way.</summary>
public static class FranchiseText
{
    public static string Money(decimal amount) => CurrencyService.Format(amount);

    public static string Percent(decimal rate) => rate.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    public static string Share(decimal share) => (share * 100m).ToString("0.0", CultureInfo.CurrentCulture) + "%";

    public static string Day(DateTime date) => date.ToString("MMM d", CultureInfo.CurrentCulture);

    public static string Month(DateTime date) => date.ToString("MMMM yyyy", CultureInfo.CurrentCulture);

    public static string ProvinceName(string code) => code switch
    {
        "AB" => "Alberta".Translate(),
        "ON" => "Ontario".Translate(),
        "BC" => "British Columbia".Translate(),
        "SK" => "Saskatchewan".Translate(),
        "MB" => "Manitoba".Translate(),
        _ => code
    };
}
