namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>An employee's choice for one fund: opted out, or a fixed amount a month instead of the table's.</summary>
public sealed class SgFundChoice
{
    [JsonPropertyName("fund")]
    public SgFund Fund { get; set; }

    [JsonPropertyName("mode")]
    public SgFundMode Mode { get; set; }

    /// <summary>The amount a month when the mode is fixed.</summary>
    [JsonPropertyName("fixedAmount")]
    public decimal FixedAmount { get; set; }

    /// <summary>A fixed MBMF amount's three parts, as on the MUIS certificate; null for every other fund.</summary>
    [JsonPropertyName("mbmfParts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SgMbmfParts? MbmfParts { get; set; }
}

/// <summary>The parts of an MBMF amount, which the IR8A splits between the Mosque Building Fund box and donations.</summary>
public sealed class SgMbmfParts
{
    [JsonPropertyName("mosqueBuilding")]
    public decimal MosqueBuilding { get; set; }

    [JsonPropertyName("religiousEducation")]
    public decimal ReligiousEducation { get; set; }

    [JsonPropertyName("mendaki")]
    public decimal Mendaki { get; set; }

    [JsonIgnore]
    public decimal Total => MosqueBuilding + ReligiousEducation + Mendaki;
}

/// <summary>An employee's monthly salary from a date, by pay item. A raise is a new salary with a later date.</summary>
public sealed class SgSalary
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("items")]
    public List<SgSalaryItem> Items { get; set; } = [];
}

/// <summary>A monthly amount paid under one pay item of the payroll setup.</summary>
public sealed class SgSalaryItem
{
    [JsonPropertyName("itemId")]
    public string ItemId { get; set; } = string.Empty;

    [JsonPropertyName("monthlyAmount")]
    public decimal MonthlyAmount { get; set; }
}

/// <summary>One month paid before Argo Books, as typed into the employee's "Earlier this year" tab.</summary>
public sealed class SgEarlierMonth
{
    /// <summary>The first day of the wage month.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("ow")]
    public decimal Ow { get; set; }

    [JsonPropertyName("aw")]
    public decimal Aw { get; set; }

    [JsonPropertyName("cpfEmployee")]
    public decimal CpfEmployee { get; set; }

    [JsonPropertyName("cpfEmployer")]
    public decimal CpfEmployer { get; set; }

    /// <summary>The month's amount for the employee's fund.</summary>
    [JsonPropertyName("fundAmount")]
    public decimal FundAmount { get; set; }

    /// <summary>The Mendaki part of an MBMF amount, which the IR8A counts as a donation.</summary>
    [JsonPropertyName("mbmfMendaki")]
    public decimal MbmfMendaki { get; set; }
}

/// <summary>The IR8A amounts of the months paid before Argo Books in one year.</summary>
public sealed class SgEarlierIr8a
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("salary")]
    public decimal Salary { get; set; }

    [JsonPropertyName("bonus")]
    public decimal Bonus { get; set; }

    [JsonPropertyName("directorFees")]
    public decimal DirectorFees { get; set; }

    [JsonPropertyName("allowances")]
    public decimal Allowances { get; set; }

    [JsonPropertyName("commission")]
    public decimal Commission { get; set; }

    [JsonPropertyName("lumpSum")]
    public decimal LumpSum { get; set; }
}

/// <summary>An employee's notice and last day, and the tax clearance a foreign employee's leaving needs.</summary>
public sealed class SgLeaving
{
    [JsonPropertyName("noticeGivenOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? NoticeGivenOn { get; set; }

    [JsonPropertyName("lastDay")]
    public DateTime LastDay { get; set; }

    [JsonPropertyName("reason")]
    public SgLeavingReason Reason { get; set; }

    /// <summary>The IR21 tax clearance; null for someone who doesn't need one.</summary>
    [JsonPropertyName("ir21")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SgIr21? Ir21 { get; set; }
}

/// <summary>Where a foreign employee's IR21 tax clearance stands, from filing to IRAS releasing the money held.</summary>
public sealed class SgIr21
{
    /// <summary>The reasons ticked for not needing an IR21, empty when one is needed.</summary>
    [JsonPropertyName("exemptions")]
    public List<string> Exemptions { get; set; } = [];

    [JsonPropertyName("filedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? FiledOn { get; set; }

    [JsonPropertyName("reference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; set; }

    /// <summary>The years whose income the IR21 reports, which leaves the employee out of those years' IR8A file.</summary>
    [JsonPropertyName("includesYears")]
    public List<int> IncludesYears { get; set; } = [];

    /// <summary>The day IRAS's directive came, which starts the days allowed to pay the tax it names.</summary>
    [JsonPropertyName("directiveOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DirectiveOn { get; set; }

    [JsonPropertyName("taxToPay")]
    public decimal TaxToPay { get; set; }

    [JsonPropertyName("taxPaidOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? TaxPaidOn { get; set; }

    /// <summary>The day the money held for tax clearance was paid to the employee.</summary>
    [JsonPropertyName("releasedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ReleasedOn { get; set; }
}

/// <summary>One year's benefits in kind, as Appendix 8A lists them.</summary>
public sealed class SgYearBenefits
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("accommodation")]
    public List<SgAccommodation> Accommodation { get; set; } = [];

    [JsonPropertyName("hotelCost")]
    public decimal HotelCost { get; set; }

    [JsonPropertyName("hotelPaidByEmployee")]
    public decimal HotelPaidByEmployee { get; set; }

    [JsonPropertyName("leavePassages")]
    public decimal LeavePassages { get; set; }

    [JsonPropertyName("interestPaid")]
    public decimal InterestPaid { get; set; }

    [JsonPropertyName("insurancePremiums")]
    public decimal InsurancePremiums { get; set; }

    [JsonPropertyName("holidays")]
    public decimal Holidays { get; set; }

    [JsonPropertyName("education")]
    public decimal Education { get; set; }

    [JsonPropertyName("clubFees")]
    public decimal ClubFees { get; set; }

    [JsonPropertyName("assetGains")]
    public decimal AssetGains { get; set; }

    [JsonPropertyName("motorVehicle")]
    public decimal MotorVehicle { get; set; }

    [JsonPropertyName("carBenefit")]
    public decimal CarBenefit { get; set; }

    [JsonPropertyName("otherBenefits")]
    public decimal OtherBenefits { get; set; }

    /// <summary>Appendix 8A's total of items 2 to 4, which goes in IR8A d8.</summary>
    [JsonIgnore]
    public decimal Total =>
        Accommodation.Sum(a => a.TaxableValue)
        + Math.Max(0m, HotelCost - HotelPaidByEmployee)
        + LeavePassages + InterestPaid + InsurancePremiums + Holidays + Education + ClubFees + AssetGains + MotorVehicle + CarBenefit + OtherBenefits;
}

/// <summary>A place the employer provided to live in, valued by the rent paid as IRAS's import file requires.</summary>
public sealed class SgAccommodation
{
    [JsonPropertyName("address")]
    public string Address { get; set; } = string.Empty;

    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("to")]
    public DateTime To { get; set; }

    [JsonPropertyName("days")]
    public int Days { get; set; }

    [JsonPropertyName("employeesSharing")]
    public int EmployeesSharing { get; set; } = 1;

    /// <summary>The rent for this employee's share of the place, as Appendix 8A item 2c asks for.</summary>
    [JsonPropertyName("rentPaidByEmployer")]
    public decimal RentPaidByEmployer { get; set; }

    [JsonPropertyName("rentPaidByEmployee")]
    public decimal RentPaidByEmployee { get; set; }

    [JsonPropertyName("utilities")]
    public decimal Utilities { get; set; }

    [JsonPropertyName("driver")]
    public decimal Driver { get; set; }

    [JsonPropertyName("servant")]
    public decimal Servant { get; set; }

    /// <summary>Items 2f and 2j: the rent less what the employee paid, never below zero, plus utilities and housekeeping.</summary>
    [JsonIgnore]
    public decimal TaxableValue => Math.Max(0m, RentPaidByEmployer - RentPaidByEmployee) + Utilities + Driver + Servant;
}
