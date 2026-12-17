using ArgoBooks.Core.Models.Common;

namespace ArgoBooks.Core.Models.Payroll.Us;

/// <summary>The US-only details of an employee. Null for a Canadian employee.</summary>
public class UsEmployee
{
    [JsonPropertyName("ssn")]
    public string Ssn { get; set; } = string.Empty;

    [JsonPropertyName("workAddress")]
    public Address WorkAddress { get; set; } = new();

    [JsonPropertyName("homeLocalAreaIds")]
    public List<string> HomeLocalAreaIds { get; set; } = [];

    [JsonPropertyName("workLocalAreaIds")]
    public List<string> WorkLocalAreaIds { get; set; } = [];

    [JsonPropertyName("homeStateCertificateFiled")]
    public bool HomeStateCertificateFiled { get; set; }

    [JsonPropertyName("w4")]
    public UsW4 W4 { get; set; } = new();

    [JsonPropertyName("stateForm")]
    public UsStateForm StateForm { get; set; } = new();

    [JsonPropertyName("exemptFromSocialSecurityAndMedicare")]
    public bool ExemptFromSocialSecurityAndMedicare { get; set; }

    [JsonPropertyName("exemptFromFuta")]
    public bool ExemptFromFuta { get; set; }

    [JsonPropertyName("nonresidentAlien")]
    public bool NonresidentAlien { get; set; }

    [JsonPropertyName("statutoryEmployee")]
    public bool StatutoryEmployee { get; set; }

    [JsonPropertyName("age50OrOlder")]
    public bool Age50OrOlder { get; set; }

    [JsonPropertyName("retirementPlan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RetirementPlan { get; set; }

    [JsonPropertyName("deductions")]
    public List<UsDeduction> Deductions { get; set; } = [];

    [JsonPropertyName("employerHsaPerPeriod")]
    public decimal EmployerHsaPerPeriod { get; set; }

    [JsonPropertyName("sickLeave")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsSickLeave? SickLeave { get; set; }
}

public enum UsW4Version
{
    Form2020OrLater,
    Before2020,
}

public enum UsFilingStatus
{
    SingleOrMarriedSeparately,
    MarriedJointly,
    HeadOfHousehold,
}

/// <summary>The federal W-4 an employee filed.</summary>
public class UsW4
{
    [JsonPropertyName("version")]
    public UsW4Version Version { get; set; } = UsW4Version.Form2020OrLater;

    [JsonPropertyName("filingStatus")]
    public UsFilingStatus FilingStatus { get; set; } = UsFilingStatus.SingleOrMarriedSeparately;

    [JsonPropertyName("multipleJobs")]
    public bool MultipleJobs { get; set; }

    [JsonPropertyName("dependentsAmount")]
    public decimal DependentsAmount { get; set; }

    [JsonPropertyName("otherIncome")]
    public decimal OtherIncome { get; set; }

    [JsonPropertyName("deductions")]
    public decimal Deductions { get; set; }

    [JsonPropertyName("extraWithholding")]
    public decimal ExtraWithholding { get; set; }

    [JsonPropertyName("exempt")]
    public bool Exempt { get; set; }

    [JsonPropertyName("allowances")]
    public int Allowances { get; set; }
}

/// <summary>The state withholding form an employee filed.</summary>
public class UsStateForm
{
    [JsonPropertyName("filingStatus")]
    public string FilingStatus { get; set; } = string.Empty;

    [JsonPropertyName("allowances")]
    public int Allowances { get; set; }

    [JsonPropertyName("additionalWithholding")]
    public decimal AdditionalWithholding { get; set; }

    [JsonPropertyName("exempt")]
    public bool Exempt { get; set; }
}

public enum UsDeductionKind
{
    Traditional401k,
    SimpleIra,
    Section125Health,
    Hsa,
}

/// <summary>A pre-tax deduction taken from each paycheck.</summary>
public class UsDeduction
{
    [JsonPropertyName("kind")]
    public UsDeductionKind Kind { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("isPercentOfGross")]
    public bool IsPercentOfGross { get; set; }
}

public enum UsSickAccrual
{
    PerHoursWorked,
    PerPayPeriod,
}

/// <summary>How an employee earns paid sick leave.</summary>
public class UsSickLeave
{
    [JsonPropertyName("mode")]
    public UsSickAccrual Mode { get; set; } = UsSickAccrual.PerHoursWorked;

    [JsonPropertyName("hoursEarned")]
    public decimal HoursEarned { get; set; }

    [JsonPropertyName("perHoursWorked")]
    public decimal PerHoursWorked { get; set; }

    [JsonPropertyName("cap")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Cap { get; set; }

    [JsonPropertyName("openingBalance")]
    public decimal OpeningBalance { get; set; }
}
