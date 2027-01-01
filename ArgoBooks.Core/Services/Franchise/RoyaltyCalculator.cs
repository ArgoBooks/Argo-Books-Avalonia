using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Works out the monthly statement: gross sales, each fee at the location's rate, and the sales tax head office charges on them.</summary>
public static class RoyaltyCalculator
{
    private static readonly HashSet<string> HstProvinces = ["ON", "NB", "NS", "NL", "PE"];

    /// <summary>The short name of the sales tax on a supply made in the province.</summary>
    public static string TaxNameFor(string province) => HstProvinces.Contains(province) ? "HST" : "GST";

    /// <summary>The GST or HST rate for the province, from the template's tax code for franchise fees.</summary>
    public static decimal TaxRateFor(FranchiseTemplate template, string province) =>
        template.TaxCodes.FirstOrDefault(c => c.Key == FranchiseTaxCodes.Fees)?.Rates.GetValueOrDefault(province) ?? 0m;

    /// <summary>Fills the report's gross sales, fees, sales tax and payment date from its sales and refunds.</summary>
    public static void Work(MonthlyReport report, FranchiseTemplate template, FranchiseAgreement agreement)
    {
        report.GrossSales = report.SalesBeforeRefunds - (template.RefundsComeOff ? report.Refunds : 0m);
        report.Fees = template.Fees.Select(agreement.FeeFor).Select(fee => new FeeLine
        {
            Key = fee.Key,
            Name = fee.Name,
            Basis = fee.Basis,
            Rate = fee.Rate,
            Account = fee.AccountNumber,
            SalesTaxApplies = fee.SalesTaxApplies,
            Amount = fee.Basis == FeeBasis.PercentOfGrossSales
                ? Math.Round(report.GrossSales * fee.Rate / 100m, 2, MidpointRounding.AwayFromZero)
                : fee.Rate
        }).ToList();

        report.SalesTaxName = TaxNameFor(report.Province);
        report.SalesTaxRate = TaxRateFor(template, report.Province);
        var taxable = report.Fees.Where(f => f.SalesTaxApplies).Sum(f => f.Amount);
        report.SalesTax = Math.Round(taxable * report.SalesTaxRate / 100m, 2, MidpointRounding.AwayFromZero);
        report.PaymentDate = new DateTime(report.Month.Year, report.Month.Month, 1).AddMonths(1).AddDays(template.PaymentDay - 1);
    }

    public static DateTime ReportDue(FranchiseTemplate template, DateTime month) =>
        new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(template.ReportDueDay - 1);
}

/// <summary>The keys of the fees and tax codes every template has, so a location's own rate and the statement can find them.</summary>
public static class FranchiseTaxCodes
{
    public const string Sales = "sales";
    public const string GiftCards = "gift-cards";
    public const string Fees = "fees";
}

public static class FranchiseFeeKeys
{
    public const string Royalty = "royalty";
    public const string AdFund = "ad-fund";
    public const string Technology = "technology";
}
