using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

public class UsFederalRates
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("socialSecurity")]
    public UsSocialSecurityRates SocialSecurity { get; set; } = new();

    [JsonPropertyName("medicare")]
    public UsMedicareRates Medicare { get; set; } = new();

    [JsonPropertyName("futa")]
    public UsFutaRates Futa { get; set; } = new();

    [JsonPropertyName("withholding")]
    public UsFederalWithholdingRates Withholding { get; set; } = new();

    [JsonPropertyName("supplemental")]
    public UsSupplementalRates Supplemental { get; set; } = new();

    [JsonPropertyName("deposits")]
    public UsDepositRules Deposits { get; set; } = new();

    [JsonPropertyName("holidays")]
    public List<DateTime> Holidays { get; set; } = [];

    // Legal holidays only the IRS deposit rules observe, such as DC Emancipation Day, kept apart so state due dates don't roll past them.
    [JsonPropertyName("irsHolidays")]
    public List<DateTime> IrsHolidays { get; set; } = [];

    [JsonPropertyName("rothCatchUpWageThreshold")]
    public decimal RothCatchUpWageThreshold { get; set; }

    /// <summary>The figures for a single filer's own return; null in an edition that doesn't carry them.</summary>
    [JsonPropertyName("individual")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsIndividualRates? Individual { get; set; }

    [JsonPropertyName("sources")]
    public List<UsSource> Sources { get; set; } = [];
}

public class UsSocialSecurityRates
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("wageBase")]
    public decimal WageBase { get; set; }
}

public class UsMedicareRates
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("additionalRate")]
    public decimal AdditionalRate { get; set; }

    [JsonPropertyName("additionalThreshold")]
    public decimal AdditionalThreshold { get; set; }
}

public class UsFutaRates
{
    [JsonPropertyName("grossRate")]
    public decimal GrossRate { get; set; }

    [JsonPropertyName("maxCredit")]
    public decimal MaxCredit { get; set; }

    [JsonPropertyName("wageBase")]
    public decimal WageBase { get; set; }

    [JsonPropertyName("depositThreshold")]
    public decimal DepositThreshold { get; set; }

    // Credit reduction states by state code, as a rate.
    [JsonPropertyName("creditReductions")]
    public Dictionary<string, decimal> CreditReductions { get; set; } = [];
}

public class UsSupplementalRates
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("highRate")]
    public decimal HighRate { get; set; }

    [JsonPropertyName("highThreshold")]
    public decimal HighThreshold { get; set; }
}

public class UsDepositRules
{
    [JsonPropertyName("nextDayThreshold")]
    public decimal NextDayThreshold { get; set; }

    [JsonPropertyName("quarterlyDeMinimis")]
    public decimal QuarterlyDeMinimis { get; set; }
}

/// <summary>Publication 15-T's annual percentage-method tables.</summary>
public class UsFederalWithholdingRates
{
    [JsonPropertyName("form2020")]
    public UsForm2020Tables Form2020 { get; set; } = new();

    [JsonPropertyName("pre2020")]
    public UsPre2020Tables Pre2020 { get; set; } = new();

    [JsonPropertyName("nonresidentAlienAdded")]
    public UsNonresidentAlienAmounts NonresidentAlienAdded { get; set; } = new();
}

/// <summary>Tables for the W-4 from 2020 on, with and without the Step 2 box checked.</summary>
public class UsForm2020Tables
{
    // Worksheet 1A line 1g: the amount taken off annual wages when the Step 2 box is not checked.
    [JsonPropertyName("step1gMarriedJointly")]
    public decimal Step1gMarriedJointly { get; set; }

    [JsonPropertyName("step1gOther")]
    public decimal Step1gOther { get; set; }

    [JsonPropertyName("standard")]
    public Dictionary<UsFilingStatus, List<UsWithholdingBracket>> Standard { get; set; } = [];

    [JsonPropertyName("step2Checkbox")]
    public Dictionary<UsFilingStatus, List<UsWithholdingBracket>> Step2Checkbox { get; set; } = [];
}

public class UsPre2020Tables
{
    [JsonPropertyName("allowanceAmount")]
    public decimal AllowanceAmount { get; set; }

    [JsonPropertyName("single")]
    public List<UsWithholdingBracket> Single { get; set; } = [];

    [JsonPropertyName("married")]
    public List<UsWithholdingBracket> Married { get; set; } = [];
}

public class UsNonresidentAlienAmounts
{
    [JsonPropertyName("form2020")]
    public decimal Form2020 { get; set; }

    [JsonPropertyName("pre2020")]
    public decimal Pre2020 { get; set; }

    // The publication's per-period amounts by pay periods per year; they differ by cents from the annual amount divided by the periods.
    [JsonPropertyName("form2020PerPeriod")]
    public Dictionary<int, decimal> Form2020PerPeriod { get; set; } = [];

    [JsonPropertyName("pre2020PerPeriod")]
    public Dictionary<int, decimal> Pre2020PerPeriod { get; set; } = [];
}

/// <summary>One row of a withholding table: wages over this amount owe the base tax plus the rate on the excess.</summary>
public class UsWithholdingBracket
{
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("taxBase")]
    public decimal TaxBase { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}
