using ArgoBooks.Core.Services.Payroll.Za;

namespace ArgoBooks.Core.Models.Payroll.Za.Rates;

/// <summary>One South African tax year's payroll rates, 1 March to the end of February, named by the year it ends, such as ZA-2027.</summary>
public sealed class ZaPayrollRateTable : IPayrollEdition
{
    public string EditionId { get; set; } = string.Empty;

    public int Revision { get; set; }

    public int FormatVersion { get; set; }

    public DateTime EffectiveFrom { get; set; }

    public DateTime EffectiveTo { get; set; }

    /// <summary>True while SARS hasn't published this year's tables and the edition repeats last year's, so pay runs on it are corrected once the real tables arrive.</summary>
    public bool CarriedForward { get; set; }

    public ZaIncomeTaxRates IncomeTax { get; set; } = new();

    public ZaAllowanceRates Allowances { get; set; } = new();

    public ZaFringeBenefitRates FringeBenefits { get; set; } = new();

    public ZaUifRates Uif { get; set; } = new();

    public ZaSdlRates Sdl { get; set; } = new();

    public ZaEtiRates Eti { get; set; } = new();

    public ZaMinimumWageRates MinimumWage { get; set; } = new();

    public ZaBceaRates Bcea { get; set; } = new();

    public ZaCoidaRates Coida { get; set; } = new();

    /// <summary>Every public holiday in the tax year; a holiday on a Sunday is listed with the Monday after it, which is also a holiday.</summary>
    public List<ZaHoliday> Holidays { get; set; } = [];

    public ZaDueRules Due { get; set; } = new();

    /// <summary>Where each source file's figures were read, keyed by the file's name, such as income-tax.</summary>
    public Dictionary<string, List<ZaRateSource>> Sources { get; set; } = new();

    /// <summary>The holiday dates alone, for working out pay days.</summary>
    [JsonIgnore]
    public IReadOnlyCollection<DateTime> HolidayDates => Holidays.Select(h => h.Date.Date).ToList();

    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;
}

public sealed class ZaIncomeTaxRates
{
    /// <summary>In ascending order from 0: tax on income in a bracket is its base plus its rate times the income above its start.</summary>
    public List<ZaBracket> Brackets { get; set; } = [];

    public ZaRebates Rebates { get; set; } = new();

    /// <summary>The yearly income below which no tax is due, for each age group.</summary>
    public ZaThresholds Thresholds { get; set; } = new();

    /// <summary>The medical scheme fees tax credit a month.</summary>
    public ZaMedicalCreditRates MedicalCredit { get; set; } = new();

    /// <summary>The share of medical scheme fees above three times the credit that counts for someone 65 or older.</summary>
    public decimal AdditionalMedicalRate { get; set; }

    /// <summary>The share of remuneration up to which retirement fund contributions come off before tax.</summary>
    public decimal RetirementRate { get; set; }

    /// <summary>The yearly limit on retirement fund contributions that come off before tax.</summary>
    public decimal RetirementCap { get; set; }

    public decimal CasualRate { get; set; }

    /// <summary>A casual worker on at least the set hours a day and paid less than this a day has no tax taken.</summary>
    public decimal CasualDailyLimit { get; set; }

    public decimal CasualHoursPerDay { get; set; }

    public decimal NonResidentDirectorRate { get; set; }
}

public sealed class ZaBracket
{
    public decimal From { get; set; }

    public decimal Base { get; set; }

    public decimal Rate { get; set; }
}

public sealed class ZaRebates
{
    public decimal Primary { get; set; }

    /// <summary>Added for someone 65 or older on the last day of the tax year.</summary>
    public decimal Secondary { get; set; }

    /// <summary>Added for someone 75 or older on the last day of the tax year.</summary>
    public decimal Tertiary { get; set; }
}

public sealed class ZaThresholds
{
    public decimal Under65 { get; set; }

    public decimal From65 { get; set; }

    public decimal From75 { get; set; }
}

public sealed class ZaMedicalCreditRates
{
    public decimal Main { get; set; }

    public decimal FirstDependant { get; set; }

    /// <summary>For each dependant after the first.</summary>
    public decimal Additional { get; set; }
}

public sealed class ZaAllowanceRates
{
    /// <summary>The share of a travel allowance taxed through payroll.</summary>
    public decimal TravelInclusion { get; set; }

    /// <summary>The share taxed when at least 80% of the vehicle's use is for business.</summary>
    public decimal TravelInclusionMostlyBusiness { get; set; }

    /// <summary>The prescribed rate a kilometre that may be paid back without tax.</summary>
    public decimal KilometreRate { get; set; }

    public decimal SubsistenceMealsAndIncidentals { get; set; }

    public decimal SubsistenceIncidentals { get; set; }
}

public sealed class ZaFringeBenefitRates
{
    /// <summary>A company car's taxable value a month, as a share of its determined value.</summary>
    public decimal CarRate { get; set; }

    public decimal CarRateWithPlan { get; set; }

    public decimal CarInclusion { get; set; }

    public decimal CarInclusionMostlyBusiness { get; set; }

    /// <summary>The official rate of interest for staff loans, which follows the repo rate during the year.</summary>
    public List<ZaDatedValue> OfficialRates { get; set; } = [];

    /// <summary>A staff loan that never goes above this carries no benefit.</summary>
    public decimal CasualLoanLimit { get; set; }
}

public sealed class ZaUifRates
{
    public decimal EmployeeRate { get; set; }

    public decimal EmployerRate { get; set; }

    /// <summary>The monthly remuneration above which no UIF is due.</summary>
    public List<ZaDatedValue> MonthlyCeiling { get; set; } = [];

    /// <summary>Someone working fewer hours than this in a month pays no UIF.</summary>
    public decimal MinimumMonthlyHours { get; set; }
}

public sealed class ZaSdlRates
{
    public decimal Rate { get; set; }

    /// <summary>A business expecting to pay less than this in the next 12 months need not register for SDL.</summary>
    public decimal PayBillThreshold { get; set; }
}

public sealed class ZaEtiRates
{
    /// <summary>The last day of the incentive.</summary>
    public DateTime EndsOn { get; set; }

    public int MinimumAge { get; set; }

    public int MaximumAge { get; set; }

    public int MaximumMonths { get; set; }

    /// <summary>A month of fewer hours is grossed up to this many before the table is read.</summary>
    public decimal FullHours { get; set; }

    /// <summary>Only employees taken on from this day count.</summary>
    public DateTime EmployedOnOrAfter { get; set; }

    /// <summary>The least a full month may pay where no minimum wage applies.</summary>
    public List<ZaDatedValue> Floor { get; set; } = [];

    public List<ZaEtiTable> Tables { get; set; } = [];

    /// <summary>The table in force on the date.</summary>
    public ZaEtiTable TableAt(DateTime date) =>
        Tables.Where(t => t.From.Date <= date.Date).OrderBy(t => t.From).LastOrDefault()
        ?? throw new ZaPayrollNotSupportedException($"No Employment Tax Incentive table is in force on {date:yyyy-MM-dd}.");
}

public sealed class ZaEtiTable
{
    public DateTime From { get; set; }

    /// <summary>Contiguous from 0; the last band has no upper end.</summary>
    public List<ZaEtiBand> Bands { get; set; } = [];

    /// <summary>The band a month's remuneration falls in.</summary>
    public ZaEtiBand BandFor(decimal monthlyRemuneration) =>
        Bands.LastOrDefault(b => b.From <= monthlyRemuneration) ?? Bands[0];
}

public sealed class ZaEtiBand
{
    public decimal From { get; set; }

    /// <summary>The first amount above the band; empty on the last band.</summary>
    public decimal? To { get; set; }

    /// <summary>For the employee's first 12 qualifying months.</summary>
    public ZaEtiAmount FirstYear { get; set; } = new();

    /// <summary>For the next 12.</summary>
    public ZaEtiAmount SecondYear { get; set; } = new();
}

/// <summary>A share of the month's remuneration when Rate is set, otherwise Amount less Taper times the remuneration above TaperFrom.</summary>
public sealed class ZaEtiAmount
{
    public decimal? Rate { get; set; }

    public decimal Amount { get; set; }

    public decimal Taper { get; set; }

    public decimal TaperFrom { get; set; }

    /// <summary>The month's incentive before rounding.</summary>
    public decimal Of(decimal monthlyRemuneration) =>
        Rate is { } rate ? rate * monthlyRemuneration : Amount - Taper * Math.Max(0, monthlyRemuneration - TaperFrom);
}

public sealed class ZaMinimumWageRates
{
    /// <summary>The national minimum wage an ordinary hour.</summary>
    public List<ZaDatedValue> National { get; set; } = [];

    /// <summary>The minimum an hour on an expanded public works programme.</summary>
    public List<ZaDatedValue> PublicWorks { get; set; } = [];
}

public sealed class ZaBceaRates
{
    public decimal Overtime { get; set; }

    /// <summary>For someone who doesn't usually work on Sundays.</summary>
    public decimal Sunday { get; set; }

    /// <summary>For someone who usually works on Sundays.</summary>
    public decimal SundayOrdinary { get; set; }

    public decimal PublicHoliday { get; set; }

    /// <summary>Annual leave days a year for each working day in the employee's week.</summary>
    public decimal LeaveDaysPerWorkingDay { get; set; }

    /// <summary>Yearly earnings above which the overtime, Sunday and public holiday premiums don't apply.</summary>
    public List<ZaDatedValue> EarningsThreshold { get; set; } = [];
}

public sealed class ZaCoidaRates
{
    /// <summary>The most of one person's yearly earnings that counts on the Return of Earnings.</summary>
    public decimal MaximumEarnings { get; set; }

    /// <summary>Empty when the Compensation Fund's figure for the year isn't confirmed.</summary>
    public decimal? MinimumAssessment { get; set; }

    public decimal? DomesticMinimum { get; set; }
}

public sealed class ZaHoliday
{
    public DateTime Date { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>Due days for the tax year's returns; a window SARS or the Compensation Fund hasn't announced is empty.</summary>
public sealed class ZaDueRules
{
    /// <summary>The day of the next month by which the EMP201, the payment and the UIF declaration are due.</summary>
    public int MonthlyDay { get; set; }

    public DateTime? InterimOpens { get; set; }

    public DateTime? InterimCloses { get; set; }

    public DateTime? AnnualOpens { get; set; }

    public DateTime? AnnualCloses { get; set; }

    /// <summary>Days after the last day of work by which a leaver's certificate is due.</summary>
    public int LeaverDays { get; set; }

    /// <summary>Days after the tax year ends by which employees get their certificates.</summary>
    public int YearEndCertificateDays { get; set; }

    public DateTime? CoidaCloses { get; set; }
}

public sealed class ZaRateSource
{
    /// <summary>The figures the page gives.</summary>
    public string Covers { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;
}

public sealed class ZaDatedValue
{
    public DateTime From { get; set; }

    public decimal Value { get; set; }
}

public static class ZaDatedValues
{
    /// <summary>The value of the last entry starting on or before the date.</summary>
    public static decimal At(this IReadOnlyList<ZaDatedValue> values, DateTime date) =>
        values.Where(v => v.From.Date <= date.Date).OrderBy(v => v.From).LastOrDefault()?.Value
        ?? throw new ZaPayrollNotSupportedException($"Argo Books doesn't have SARS's figure for {date:yyyy-MM-dd}.");
}
