namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>The employer's Indian payroll setup, kept on the company information.</summary>
public class IndiaPayrollSetup
{
    /// <summary>Whether the business is registered with the EPFO; each employee's own PF membership is on their record.</summary>
    [JsonPropertyName("providentFund")]
    public bool ProvidentFund { get; set; } = true;

    /// <summary>Whether the business is registered with ESIC; who is covered is worked out from each employee's wages.</summary>
    [JsonPropertyName("esi")]
    public bool Esi { get; set; } = true;

    [JsonPropertyName("unpaidDayBasis")]
    public IndiaUnpaidDayBasis UnpaidDayBasis { get; set; } = IndiaUnpaidDayBasis.DaysInMonth;

    /// <summary>The parts pay is made of, which say how the Labour Codes and income tax treat each one.</summary>
    [JsonPropertyName("components")]
    public List<IndiaSalaryComponent> Components { get; set; } = IndiaSalaryComponent.Defaults();

    /// <summary>The business's choices for each state's Professional Tax and Labour Welfare Fund.</summary>
    [JsonPropertyName("stateLevies")]
    public IndiaStateLevySetup StateLevies { get; set; } = new();

    /// <summary>The EPFO's establishment code, such as MHPUN0123456000, which the PF return carries.</summary>
    [JsonPropertyName("pfEstablishmentCode")]
    public string PfEstablishmentCode { get; set; } = string.Empty;

    /// <summary>The 17-digit ESIC employer code, which the ESI return carries.</summary>
    [JsonPropertyName("esiEmployerCode")]
    public string EsiEmployerCode { get; set; } = string.Empty;

    /// <summary>New PF members contribute on all of their Code wages rather than on wages up to the ceiling.</summary>
    [JsonPropertyName("pfAboveCeiling")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PfAboveCeiling { get; set; }

    [JsonPropertyName("workingDays")]
    public IndiaWorkingDays WorkingDays { get; set; } = IndiaWorkingDays.MondayToSaturday;

    [JsonPropertyName("payDay")]
    public IndiaPayDay PayDay { get; set; }

    /// <summary>The lowest monthly minimum wage for the business's staff, from the state's notice, which a pay run checks pay against; null when not entered.</summary>
    [JsonPropertyName("minimumWage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MinimumWage { get; set; }

    [JsonPropertyName("gratuity")]
    public bool Gratuity { get; set; } = true;

    [JsonPropertyName("bonus")]
    public bool Bonus { get; set; } = true;

    /// <summary>The statutory bonus as a percentage of the year's bonus wages, from the Code's 8⅓%, a twelfth, to 20.</summary>
    [JsonPropertyName("bonusPercent")]
    public decimal BonusPercent { get; set; } = 100m / 12m;

    /// <summary>The component with the id, or null when the setup no longer has it.</summary>
    public IndiaSalaryComponent? Component(string id) =>
        Components.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The days of the week the business works.</summary>
public enum IndiaWorkingDays
{
    MondayToFriday,
    MondayToSaturday,
    EveryDay,
}

/// <summary>When salaries are paid.</summary>
public enum IndiaPayDay
{
    LastWorkingDay,
    LastDay,
    SeventhOfNextMonth,
}

/// <summary>What one day without pay takes off a monthly amount.</summary>
public enum IndiaUnpaidDayBasis
{
    /// <summary>1 ÷ the days in the month, so 1/31 in December.</summary>
    DaysInMonth,

    Thirty,

    /// <summary>1 ÷ 26 working days.</summary>
    TwentySix,
}

/// <summary>One part of pay, such as Basic or House rent allowance, and how the law treats it.</summary>
public class IndiaSalaryComponent
{
    /// <summary>Basic pay, which every salary has and which "Basic only" PF is worked out on.</summary>
    public const string BasicId = "basic";

    public const string OvertimeId = "overtime";

    /// <summary>The component a pay run's bonus is paid under.</summary>
    public const string BonusId = "bonus";

    // The names are saved in English and translated where they are shown, so they are constants for the translation tool to find.
    public const string BasicName = "Basic";
    public const string DearnessAllowanceName = "Dearness allowance";
    public const string HouseRentAllowanceName = "House rent allowance";
    public const string ConveyanceAllowanceName = "Conveyance allowance";
    public const string SpecialAllowanceName = "Special allowance";
    public const string OvertimeName = "Overtime";
    public const string BonusName = "Bonus";
    public const string CommissionName = "Commission";
    public const string LeaveNotTakenName = "Leave not taken";
    public const string NoticePayName = "Pay in place of notice";
    public const string GratuityName = "Gratuity";
    public const string RetrenchmentName = "Retrenchment compensation";

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("paidAs")]
    public IndiaComponentPaidAs PaidAs { get; set; }

    [JsonPropertyName("codeWages")]
    public IndiaCodeWagesTreatment CodeWages { get; set; }

    [JsonPropertyName("taxable")]
    public IndiaTaxTreatment Taxable { get; set; }

    /// <summary>The components a new Indian payroll starts with, as the salary components window lists them.</summary>
    public static List<IndiaSalaryComponent> Defaults() =>
    [
        new() { Id = BasicId, Name = BasicName, CodeWages = IndiaCodeWagesTreatment.Basic },
        new() { Id = "da", Name = DearnessAllowanceName, CodeWages = IndiaCodeWagesTreatment.DearnessAllowance },
        new() { Id = "hra", Name = HouseRentAllowanceName, CodeWages = IndiaCodeWagesTreatment.HouseRentAllowance, Taxable = IndiaTaxTreatment.HraOldRegime },
        new() { Id = "conveyance", Name = ConveyanceAllowanceName, CodeWages = IndiaCodeWagesTreatment.Conveyance },
        new() { Id = "special", Name = SpecialAllowanceName, CodeWages = IndiaCodeWagesTreatment.Wages },
        new() { Id = OvertimeId, Name = OvertimeName, PaidAs = IndiaComponentPaidAs.OvertimeHours, CodeWages = IndiaCodeWagesTreatment.Overtime },
        new() { Id = BonusId, Name = BonusName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.Bonus },
        new() { Id = "commission", Name = CommissionName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.Commission },
    ];

    public const string LeaveNotTakenId = "leave-not-taken";

    public const string NoticePayId = "notice-pay";

    /// <summary>The year's bonus paid in a final settlement, kept apart from a pay run's bonus because it is not pay for the last month.</summary>
    public const string SettlementBonusId = "settlement-bonus";

    /// <summary>The year before's bonus paid in a final settlement, when the employee leaves before it was paid.</summary>
    public const string SettlementPreviousBonusId = "settlement-bonus-previous";

    public const string GratuityId = "gratuity";

    /// <summary>Compensation for a worker retrenched after a year's service, which the Industrial Relations Code leaves out of wages.</summary>
    public const string RetrenchmentId = "retrenchment";

    /// <summary>The components a final settlement pays under, which never appear in the salary components window.</summary>
    public static List<IndiaSalaryComponent> Leaving() =>
    [
        new() { Id = LeaveNotTakenId, Name = LeaveNotTakenName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.PaidOnLeaving },
        new() { Id = NoticePayId, Name = NoticePayName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.PaidOnLeaving },
        new() { Id = SettlementBonusId, Name = BonusName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.PaidOnLeaving },
        new() { Id = SettlementPreviousBonusId, Name = BonusName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.PaidOnLeaving },
        new() { Id = GratuityId, Name = GratuityName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.Gratuity },
        new() { Id = RetrenchmentId, Name = RetrenchmentName, PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.PaidOnLeaving },
    ];
}

public enum IndiaComponentPaidAs
{
    /// <summary>A monthly amount on the employee's salary, cut down for days not paid.</summary>
    Monthly,

    /// <summary>Overtime hours entered on the pay run, at the overtime rate.</summary>
    OvertimeHours,

    /// <summary>An amount entered on one pay run.</summary>
    OneOff,
}

/// <summary>
/// Whether a component counts as wages under the Labour Codes, which PF, ESI, gratuity and bonus are worked out on.
/// Basic, dearness allowance and retaining allowance always count; the excluded kinds are the law's list.
/// </summary>
public enum IndiaCodeWagesTreatment
{
    /// <summary>Counts as wages, like a special allowance.</summary>
    Wages,

    Basic,

    DearnessAllowance,

    RetainingAllowance,

    HouseRentAllowance,

    Conveyance,

    Overtime,

    Bonus,

    Commission,

    EmployerPfOrPension,

    /// <summary>Gratuity on leaving, which is left out of wages and out of the half-of-pay test as well.</summary>
    Gratuity,

    /// <summary>Another item the law leaves out, such as an amenity or a sum for special expenses.</summary>
    OtherExcluded,

    /// <summary>A medical allowance, which counts as wages but which some states leave out of the Professional Tax wage.</summary>
    MedicalAllowance,

    /// <summary>A travelling allowance, which the Code on Wages leaves out with conveyance.</summary>
    TravellingAllowance,

    /// <summary>Paid because employment ends, such as leave not taken, notice pay or the year's bonus in a final settlement, which is not pay for the last month and so stays out of its half-of-pay test.</summary>
    PaidOnLeaving,
}

/// <summary>How income tax treats a component.</summary>
public enum IndiaTaxTreatment
{
    Taxable,

    /// <summary>House rent allowance, partly exempt under the old regime depending on rent paid.</summary>
    HraOldRegime,

    Exempt,
}

public static class IndiaCodeWagesTreatmentExtensions
{
    /// <summary>True for the kinds that always count as wages.</summary>
    public static bool IsIncluded(this IndiaCodeWagesTreatment treatment) => treatment is
        IndiaCodeWagesTreatment.Wages or IndiaCodeWagesTreatment.Basic
        or IndiaCodeWagesTreatment.DearnessAllowance or IndiaCodeWagesTreatment.RetainingAllowance
        or IndiaCodeWagesTreatment.MedicalAllowance;

    /// <summary>True for basic pay, dearness allowance and retaining allowance, which a "Basic only" PF basis is worked out on.</summary>
    public static bool IsBasicPay(this IndiaCodeWagesTreatment treatment) => treatment is
        IndiaCodeWagesTreatment.Basic or IndiaCodeWagesTreatment.DearnessAllowance or IndiaCodeWagesTreatment.RetainingAllowance;

    /// <summary>True for the left-out items whose total above half of pay is added back to wages; gratuity and pay on leaving are outside that test.</summary>
    public static bool CountsTowardsHalf(this IndiaCodeWagesTreatment treatment) =>
        !treatment.IsIncluded() && treatment is not (IndiaCodeWagesTreatment.Gratuity or IndiaCodeWagesTreatment.PaidOnLeaving);
}
