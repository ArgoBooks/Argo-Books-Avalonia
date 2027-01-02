using ArgoBooks.Core.Models.Franchise;

namespace ArgoBooks.Core.Services.Franchise;

/// <summary>Works out the monthly statement: gross sales, each fee at the location's rate, and the sales tax head office charges on them.</summary>
public static class RoyaltyCalculator
{
    /// <summary>The short name of the sales tax on a supply made in the province.</summary>
    public static string TaxNameFor(string province) => FranchiseTax.NameFor(province);

    /// <summary>The GST, HST, or GST and QST rate on the fees in the province for the month, from the same built-in code head office's invoice charges, so the statement and the invoice agree.</summary>
    public static decimal FeeTaxRate(string province, DateTime month) =>
        new SalesTax.TaxCodeCatalog(new Data.CompanyData()).Resolve(HeadOfficeBooks.FeeCodeFor(province, month), month)?.Percent ?? 0m;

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
            Amount = fee.Basis == FeeBasis.PercentOfGrossSales ? Cents(report.GrossSales * fee.Rate / 100m) : fee.Rate
        }).ToList();

        report.SalesTaxName = TaxNameFor(report.Province);
        report.SalesTaxRate = FeeTaxRate(report.Province, report.Month);
        var taxable = report.Fees.Where(f => f.SalesTaxApplies).Sum(f => f.Amount);
        // Quebec's GST and QST are each worked out on the fees and rounded on their own, since each is shown and remitted apart.
        report.Taxes = FranchiseTax.PartsFor(report.Province, report.SalesTaxRate)
            .Select(p => new FeeTax { Name = p.Name, Rate = p.Rate, Amount = Cents(taxable * p.Rate / 100m) }).ToList();
        report.SalesTax = report.Taxes.Sum(t => t.Amount);
        report.PaymentDate = DayOf(report.Month, template.PaymentDay);
    }

    public static DateTime ReportDue(FranchiseTemplate template, DateTime month) => DayOf(month, template.ReportDueDay);

    /// <summary>The given day of the month after <paramref name="month"/>, held to that month's last day.</summary>
    private static DateTime DayOf(DateTime month, int day)
    {
        var next = new DateTime(month.Year, month.Month, 1).AddMonths(1);
        return next.AddDays(Math.Clamp(day, 1, DateTime.DaysInMonth(next.Year, next.Month)) - 1);
    }

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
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
