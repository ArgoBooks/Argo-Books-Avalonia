using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.India;

namespace ArgoBooks.Core.Services.India;

/// <summary>Whether a company collects TCS on its sales, the rate and code of each kind of goods under section 394(1), and when the money and Form 143 are due.</summary>
public static class IndiaTcs
{
    /// <summary>The rate when the buyer hasn't given a PAN: twice the usual rate or 5%, whichever is higher, under section 397(2)(b).</summary>
    public const decimal NoPanRate = 5m;

    /// <summary>A motor vehicle takes TCS only when its sale is above this.</summary>
    public const decimal MotorVehicleLimit = 10_00_000m;

    /// <summary>False because the department's page of section 394 leaves blank the date Act No. 4 of 2026 brought in the 2% rates; the rest was read there and in rules 215, 218 and 219 on 29 December 2026.</summary>
    public const bool IsCheckedAtSource = false;

    /// <summary>Whether the company collects TCS: it sells such goods, and is a company, firm or co-operative society, or an individual or HUF above last year's turnover line.</summary>
    public static bool MustCollect(CompanyInfo company) =>
        company.India?.SellsTcsGoods == true && company.BusinessType switch
        {
            null or CompanyInfo.SoleProprietorship or CompanyInfo.HinduUndividedFamily => IndiaTds.MustDeduct(company),
            CompanyInfo.Trust or CompanyInfo.Charity or CompanyInfo.NonProfit or CompanyInfo.OtherBusinessType => false,
            _ => true
        };

    /// <summary>The rate in percent for a buyer with a PAN.</summary>
    public static decimal RateFor(TcsGoods goods) => goods == TcsGoods.MotorVehicle ? 1m : 2m;

    /// <summary>The rate for a buyer without a valid PAN, which is 5% for every kind the app collects on.</summary>
    public static decimal NoPanRateFor(TcsGoods goods) => Math.Min(20m, Math.Max(RateFor(goods) * 2m, NoPanRate));

    /// <summary>The collection code Form 143 reports the goods under, from Annexure 2 of the file format.</summary>
    public static string CollectionCode(TcsGoods goods) => goods switch
    {
        TcsGoods.Timber => "1071",
        TcsGoods.ForestProduce => "1072",
        TcsGoods.Minerals => "1074",
        TcsGoods.MotorVehicle => "1075",
        _ => "1073"
    };

    /// <summary>The day TCS collected on <paramref name="collectedOn"/> must reach the government under rule 218(2), which is the TDS day.</summary>
    public static DateTime DepositDue(DateTime collectedOn) => IndiaTds.DepositDue(collectedOn);

    /// <summary>The day a quarter's Form 143 is due under rule 219(4), which is the Form 140 day.</summary>
    public static DateTime Form143Due(DateTime quarterStart) => IndiaTds.Form140Due(quarterStart);

    /// <summary>The day each buyer's Form 133 certificate is due under rule 215: fifteen days after the statement's due date.</summary>
    public static DateTime Form133Due(DateTime quarterStart) => Form143Due(quarterStart).AddDays(15);
}
