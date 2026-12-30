namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>The figures for statutory bonus, gratuity and the final pay of someone who leaves.</summary>
public class IndiaLeavingRules
{
    #region Bonus (Code on Wages, Chapter IV)

    /// <summary>Employees drawing monthly wages above this get no statutory bonus.</summary>
    [JsonPropertyName("bonusWageCeiling")]
    public decimal BonusWageCeiling { get; set; }

    /// <summary>Bonus is worked out as if monthly wages were at most this, or the minimum wage where that is higher.</summary>
    [JsonPropertyName("bonusCalculationCeiling")]
    public decimal BonusCalculationCeiling { get; set; }

    /// <summary>Days of work in the accounting year before someone can get a bonus.</summary>
    [JsonPropertyName("bonusMinimumDays")]
    public int BonusMinimumDays { get; set; }

    /// <summary>The lowest bonus, as a percentage of the year's bonus wages, such as 8.333333 for the Code's 8⅓%.</summary>
    [JsonPropertyName("bonusMinimumPercent")]
    public decimal BonusMinimumPercent { get; set; }

    /// <summary>The highest bonus, as a percentage of the year's bonus wages, such as 20.</summary>
    [JsonPropertyName("bonusMaximumPercent")]
    public decimal BonusMaximumPercent { get; set; }

    /// <summary>Bonus is paid within this many months of the accounting year's end.</summary>
    [JsonPropertyName("bonusPayWithinMonths")]
    public int BonusPayWithinMonths { get; set; }

    /// <summary>The headcount at which bonus is required rather than paid by choice.</summary>
    [JsonPropertyName("bonusRequiredAtStaff")]
    public int BonusRequiredAtStaff { get; set; }

    #endregion

    #region Gratuity (Code on Social Security, Chapter V)

    /// <summary>Days' wages paid for each year of service, such as 15.</summary>
    [JsonPropertyName("gratuityDaysPerYear")]
    public decimal GratuityDaysPerYear { get; set; }

    /// <summary>The days a monthly wage is divided by for one day's wages, such as 26.</summary>
    [JsonPropertyName("gratuityDaysPerMonth")]
    public decimal GratuityDaysPerMonth { get; set; }

    /// <summary>Years of continuous service before gratuity is due, except on death or disablement.</summary>
    [JsonPropertyName("gratuityMinimumYears")]
    public int GratuityMinimumYears { get; set; }

    /// <summary>Years a fixed-term employee serves before gratuity is due.</summary>
    [JsonPropertyName("gratuityFixedTermYears")]
    public int GratuityFixedTermYears { get; set; }

    /// <summary>The most gratuity one employee can be paid.</summary>
    [JsonPropertyName("gratuityCeiling")]
    public decimal GratuityCeiling { get; set; }

    /// <summary>Gratuity is paid within this many days of becoming payable.</summary>
    [JsonPropertyName("gratuityPayWithinDays")]
    public int GratuityPayWithinDays { get; set; }

    /// <summary>The headcount on any day of the past twelve months at which gratuity is required.</summary>
    [JsonPropertyName("gratuityRequiredAtStaff")]
    public int GratuityRequiredAtStaff { get; set; }

    #endregion

    #region Final pay

    /// <summary>Working days after the last one within which someone who resigns, is dismissed or is retrenched is paid.</summary>
    [JsonPropertyName("finalPayWorkingDays")]
    public int FinalPayWorkingDays { get; set; }

    /// <summary>The day of the next month by which a monthly wage is paid, which also covers retiring and a contract ending.</summary>
    [JsonPropertyName("monthlyPayByDay")]
    public int MonthlyPayByDay { get; set; }

    /// <summary>The days Code wages are divided by for one day of leave not taken.</summary>
    [JsonPropertyName("leaveDaysPerMonth")]
    public decimal LeaveDaysPerMonth { get; set; }

    /// <summary>The days monthly pay is divided by for one day of notice paid or recovered.</summary>
    [JsonPropertyName("noticeDaysPerMonth")]
    public decimal NoticeDaysPerMonth { get; set; }

    #endregion

    #region Retrenchment (Industrial Relations Code, sections 70 and 83)

    /// <summary>Days' average pay for each year of service, such as 15.</summary>
    [JsonPropertyName("retrenchmentDaysPerYear")]
    public decimal RetrenchmentDaysPerYear { get; set; }

    /// <summary>The days a month's average pay is divided by for one day's, such as 30.</summary>
    [JsonPropertyName("retrenchmentDaysPerMonth")]
    public decimal RetrenchmentDaysPerMonth { get; set; }

    /// <summary>Years of continuous service before retrenchment compensation is due.</summary>
    [JsonPropertyName("retrenchmentMinimumYears")]
    public int RetrenchmentMinimumYears { get; set; }

    /// <summary>The complete calendar months before the month of leaving that average pay is taken over.</summary>
    [JsonPropertyName("retrenchmentAverageMonths")]
    public int RetrenchmentAverageMonths { get; set; }

    /// <summary>Days' wages last drawn the employer pays into the worker re-skilling fund for each worker retrenched.</summary>
    [JsonPropertyName("reskillingFundDays")]
    public decimal ReskillingFundDays { get; set; }

    #endregion

    #region Income tax on leaving (Income-tax Act 2025, section 19)

    /// <summary>The most gratuity that is free of income tax over a working life.</summary>
    [JsonPropertyName("gratuityTaxFreeLimit")]
    public decimal GratuityTaxFreeLimit { get; set; }

    /// <summary>The most pay for leave not taken that is free of income tax over a working life.</summary>
    [JsonPropertyName("leaveTaxFreeLimit")]
    public decimal LeaveTaxFreeLimit { get; set; }

    /// <summary>Days of leave a year of service can earn towards the tax-free part.</summary>
    [JsonPropertyName("leaveTaxFreeDaysPerYear")]
    public decimal LeaveTaxFreeDaysPerYear { get; set; }

    /// <summary>Months of average salary the tax-free part of leave pay is limited to.</summary>
    [JsonPropertyName("leaveTaxFreeMonths")]
    public int LeaveTaxFreeMonths { get; set; }

    /// <summary>The most retrenchment compensation that is free of income tax.</summary>
    [JsonPropertyName("retrenchmentTaxFreeLimit")]
    public decimal RetrenchmentTaxFreeLimit { get; set; }

    #endregion

    [JsonPropertyName("sources")]
    public List<IndiaLeavingSource> Sources { get; set; } = [];

    /// <summary>The sources for the figure groups given that nobody has read on an official page yet.</summary>
    public List<IndiaLeavingSource> Unchecked(params string[] figures) =>
        [.. Sources.Where(s => !s.Checked && figures.Contains(s.Figure, StringComparer.OrdinalIgnoreCase))];
}

/// <summary>Where one group of leaving figures comes from.</summary>
public class IndiaLeavingSource
{
    /// <summary>Which figures, from <see cref="IndiaLeavingFigures"/>.</summary>
    [JsonPropertyName("figure")]
    public string Figure { get; set; } = string.Empty;

    /// <summary>The figures the source settles, in words, which the "confirm before you pay" line names.</summary>
    [JsonPropertyName("covers")]
    public string Covers { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>False until the figures are read on a government page, so the windows ask the user to confirm them before paying.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }
}

/// <summary>The names <see cref="IndiaLeavingSource.Figure"/> gives each group of leaving figures.</summary>
public static class IndiaLeavingFigures
{
    public const string Bonus = "bonus";

    public const string Gratuity = "gratuity";

    public const string FinalPay = "finalPay";

    public const string LeaveRate = "leaveRate";

    public const string NoticeRate = "noticeRate";

    public const string TaxFree = "taxFree";

    public const string Retrenchment = "retrenchment";

    public static readonly IReadOnlyList<string> All = [Bonus, Gratuity, FinalPay, LeaveRate, NoticeRate, TaxFree, Retrenchment];
}
