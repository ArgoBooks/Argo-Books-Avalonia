using System.Globalization;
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

    /// <summary>The home state's form, used when the home state withholds instead of or beside the work state.</summary>
    [JsonPropertyName("homeStateForm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsStateForm? HomeStateForm { get; set; }

    /// <summary>Local tax certificates, such as Detroit's DW-4, keyed by the two-letter code of the state whose local tax class reads them.</summary>
    [JsonPropertyName("localForms")]
    public Dictionary<string, UsStateForm> LocalForms { get; set; } = [];

    [JsonPropertyName("exemptFromSocialSecurityAndMedicare")]
    public bool ExemptFromSocialSecurityAndMedicare { get; set; }

    [JsonPropertyName("exemptFromFuta")]
    public bool ExemptFromFuta { get; set; }

    [JsonPropertyName("nonresidentAlien")]
    public bool NonresidentAlien { get; set; }

    [JsonPropertyName("statutoryEmployee")]
    public bool StatutoryEmployee { get; set; }

    [JsonPropertyName("getsTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GetsTips { get; set; }

    /// <summary>The Treasury occupation code for W-2 box 14b; see <see cref="UsTippedOccupations"/>.</summary>
    [JsonPropertyName("tippedOccupationCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TippedOccupationCode { get; set; }

    [JsonPropertyName("age50OrOlder")]
    public bool Age50OrOlder { get; set; }

    /// <summary>Allows the HSA catch-up, which starts at 55 rather than 50.</summary>
    [JsonPropertyName("age55OrOlder")]
    public bool Age55OrOlder { get; set; }

    /// <summary>Codes of the state programs this employee is exempt from, such as an approved WA Cares exemption.</summary>
    [JsonPropertyName("programExemptions")]
    public List<string> ProgramExemptions { get; set; } = [];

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

/// <summary>The state withholding form an employee filed. Each state's fields are kept by key, as its withholding class names them.</summary>
public class UsStateForm
{
    public const string FilingStatusKey = "filingStatus";
    public const string AllowancesKey = "allowances";

    /// <summary>A choice holds the option's key; a count, amount or percent an invariant number (a percent as written, so 1.5 is 1.5%); a toggle "true" or "false".</summary>
    [JsonPropertyName("fields")]
    public Dictionary<string, string> Fields { get; set; } = [];

    [JsonPropertyName("additionalWithholding")]
    public decimal AdditionalWithholding { get; set; }

    [JsonPropertyName("exempt")]
    public bool Exempt { get; set; }

    /// <summary>The chosen option's key, or the fallback when the field is blank.</summary>
    public string Choice(string key, string fallback) =>
        Fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    /// <summary>The field as an invariant number with no group separators, so "1,5" reads as zero rather than 15; zero when blank or not a number.</summary>
    public decimal Number(string key) =>
        Fields.TryGetValue(key, out var value)
        && decimal.TryParse(value?.Trim(), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0m;

    public bool Toggle(string key) =>
        Fields.TryGetValue(key, out var value) && bool.TryParse(value?.Trim(), out var on) && on;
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

    /// <summary>For an HSA, whose yearly limit depends on the coverage; other kinds ignore it.</summary>
    [JsonPropertyName("hsaCoverage")]
    public UsHsaCoverage HsaCoverage { get; set; } = UsHsaCoverage.SelfOnly;
}

public enum UsHsaCoverage
{
    SelfOnly,
    Family,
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
