using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.India;

/// <summary>Whether a company deducts TDS from what it pays suppliers, the rate and limits of each kind of payment, and when the money goes to the government.</summary>
public static class IndiaTds
{
    /// <summary>An individual's or HUF's business turnover last year above which it deducts TDS from suppliers.</summary>
    public const decimal BusinessTurnoverLine = 1_00_00_000m;

    /// <summary>The same line for a profession's receipts.</summary>
    public const decimal ProfessionTurnoverLine = 50_00_000m;

    /// <summary>The turnover last year above which a business is a "buyer" that deducts TDS on goods it buys.</summary>
    public const decimal GoodsBuyerTurnoverLine = 10_00_00_000m;

    /// <summary>The rate when the supplier hasn't given a PAN.</summary>
    public const decimal NoPanRate = 20m;

    /// <summary>The rate on goods bought from a supplier without a PAN.</summary>
    public const decimal NoPanGoodsRate = 5m;

    /// <summary>One contract bill above this takes TDS whatever the year's total.</summary>
    public const decimal ContractBillLimit = 30_000m;

    public const decimal ContractYearLimit = 1_00_000m;

    public const decimal FeesYearLimit = 50_000m;

    public const decimal CommissionYearLimit = 20_000m;

    public const decimal RentMonthLimit = 50_000m;

    /// <summary>Goods bought from one supplier in a year take TDS only on the part above this.</summary>
    public const decimal GoodsYearLimit = 50_00_000m;

    /// <summary>The rates, limits and dates were read on the department's pages of the Act and Rules on 29 December 2026.</summary>
    public const bool IsCheckedAtSource = true;

    /// <summary>Whether the company deducts TDS from supplier payments: a firm or company always, an individual or HUF only above last year's turnover line.</summary>
    public static bool MustDeduct(CompanyInfo company)
    {
        if (company.BusinessType is not (null or CompanyInfo.SoleProprietorship or CompanyInfo.HinduUndividedFamily))
            return true;
        var line = company.India?.IsProfession == true ? ProfessionTurnoverLine : BusinessTurnoverLine;
        return (company.India?.TurnoverLastYear ?? 0) > line;
    }

    /// <summary>Whether last year's turnover makes the company a buyer that deducts TDS on goods, whatever kind of business it is.</summary>
    public static bool IsGoodsBuyer(CompanyInfo company) => (company.India?.TurnoverLastYear ?? 0) > GoodsBuyerTurnoverLine;

    /// <summary>A payer under the turnover line takes TDS under item 6(ii) only once one supplier's contract work, professional fees or commission pass this in a year.</summary>
    public const decimal SmallPayerYearLimit = 50_00_000m;

    /// <summary>The item 6(ii) rate for a payer under the turnover line.</summary>
    public const decimal SmallPayerRate = 2m;

    /// <summary>Whether a payer under the turnover line still takes TDS on the payment under item 6(ii), paid with Form 141.</summary>
    public static bool IsSmallPayerPayment(TdsPayment payment) =>
        payment is TdsPayment.ContractWork or TdsPayment.ProfessionalFees or TdsPayment.Commission;

    /// <summary>The rate in percent for a payment to a supplier with a PAN. Contract work is 1% for a person or HUF and 2% for anyone else; item 6(ii) is 2% on all three kinds.</summary>
    public static decimal RateFor(TdsPayment payment, string? pan, bool form141 = false) => form141 ? SmallPayerRate : payment switch
    {
        TdsPayment.ContractWork => IsPersonOrHuf(pan) ? 1m : 2m,
        TdsPayment.ProfessionalFees => 10m,
        TdsPayment.TechnicalServices => 2m,
        TdsPayment.Commission => 2m,
        TdsPayment.RentOfProperty => 10m,
        TdsPayment.RentOfMachinery => 2m,
        _ => 0.1m
    };

    /// <summary>The rate for a supplier without a valid PAN: the higher of the usual rate and 20%, or 5% on goods.</summary>
    public static decimal NoPanRateFor(TdsPayment payment, bool form141 = false) =>
        Math.Max(RateFor(payment, null, form141), payment == TdsPayment.BuyingGoods ? NoPanGoodsRate : NoPanRate);

    /// <summary>Whether the PAN belongs to a person or a Hindu undivided family, from its fourth character.</summary>
    public static bool IsPersonOrHuf(string? pan) => IndianIds.PanHolder(pan) is "Individual" or "HUF";

    /// <summary>The section code Form 140 reports the payment under, with contract work without a PAN reported as paid to a firm since nothing shows it is a person.</summary>
    public static string SectionCode(TdsPayment payment, string? pan) => payment switch
    {
        TdsPayment.ContractWork => IsPersonOrHuf(pan) ? "1023" : "1024",
        TdsPayment.TechnicalServices => "1026",
        TdsPayment.ProfessionalFees => "1027",
        TdsPayment.Commission => "1006",
        TdsPayment.RentOfMachinery => "1008",
        TdsPayment.RentOfProperty => "1009",
        _ => "1031"
    };

    /// <summary>Whether the limit is counted each month rather than each financial year.</summary>
    public static bool IsMonthly(TdsPayment payment) => payment is TdsPayment.RentOfProperty or TdsPayment.RentOfMachinery;

    /// <summary>The most one bill can be before it takes TDS on its own, or null when only the yearly or monthly total counts.</summary>
    public static decimal? BillLimit(TdsPayment payment, bool form141 = false) => payment == TdsPayment.ContractWork && !form141 ? ContractBillLimit : null;

    /// <summary>The most a supplier can be paid in the year, or in the month for rent, before TDS applies.</summary>
    public static decimal PeriodLimit(TdsPayment payment, bool form141 = false) => form141 ? SmallPayerYearLimit : payment switch
    {
        TdsPayment.ContractWork => ContractYearLimit,
        TdsPayment.ProfessionalFees or TdsPayment.TechnicalServices => FeesYearLimit,
        TdsPayment.Commission => CommissionYearLimit,
        TdsPayment.RentOfProperty or TdsPayment.RentOfMachinery => RentMonthLimit,
        _ => GoodsYearLimit
    };

    /// <summary>The day TDS taken on <paramref name="deductedOn"/> must reach the government: 30 April for March, otherwise the 7th of the next month.</summary>
    public static DateTime DepositDue(DateTime deductedOn)
    {
        var month = new DateTime(deductedOn.Year, deductedOn.Month, 1);
        return month.Month == 3 ? new DateTime(month.Year, 4, 30) : month.AddMonths(1).AddDays(6);
    }

    /// <summary>The day Form 141 for TDS taken on <paramref name="deductedOn"/> is due: thirty days after the month ends, under rules 218(3) and 219(5).</summary>
    public static DateTime Form141Due(DateTime deductedOn) =>
        new DateTime(deductedOn.Year, deductedOn.Month, 1).AddMonths(1).AddDays(29);

    /// <summary>The day the TDS reaches the government: with Form 141, or with the monthly challan.</summary>
    public static DateTime DepositDue(DateTime deductedOn, bool form141) => form141 ? Form141Due(deductedOn) : DepositDue(deductedOn);

    /// <summary>The day the Form 140 statement for a quarter is due under rule 219(4), from the quarter's first day: the last day of the month after it, or 31 May for January to March.</summary>
    public static DateTime Form140Due(DateTime quarterStart) =>
        quarterStart.Month == 1 ? new DateTime(quarterStart.Year, 5, 31) : quarterStart.AddMonths(4).AddDays(-1);

    /// <summary>The day each supplier's Form 131 certificate for a quarter is due under rule 215: fifteen days after the statement's due date.</summary>
    public static DateTime Form131Due(DateTime quarterStart) => Form140Due(quarterStart).AddDays(15);
}
