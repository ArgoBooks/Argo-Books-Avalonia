namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

/// <summary>The federal figures for a single filer's own Form 1040 that the withholding tables don't carry, for the dashboard's set-aside card.</summary>
public class UsIndividualRates
{
    /// <summary>The tax year the figures are for.</summary>
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("standardDeductionSingle")]
    public decimal StandardDeductionSingle { get; set; }

    /// <summary>The share of qualified business income the deduction allows, 20%.</summary>
    [JsonPropertyName("qbiRate")]
    public decimal QbiRate { get; set; }

    /// <summary>The taxable income above which the deduction's wage and service-business limits phase in, for returns other than joint ones.</summary>
    [JsonPropertyName("qbiThresholdSingle")]
    public decimal QbiThresholdSingle { get; set; }

    [JsonPropertyName("qbiPhaseInRangeSingle")]
    public decimal QbiPhaseInRangeSingle { get; set; }

    /// <summary>Net earnings from self-employment below this owe no self-employment tax.</summary>
    [JsonPropertyName("selfEmploymentMinimum")]
    public decimal SelfEmploymentMinimum { get; set; }

    [JsonPropertyName("sources")]
    public List<UsSource> Sources { get; set; } = [];
}

/// <summary>A state's resident income tax for a single filer, from its return rather than its withholding tables, for the dashboard's set-aside card.</summary>
public class UsStateIncomeTax
{
    public const string FederalAgiBase = "federalAgi";
    public const string FederalTaxableIncomeBase = "federalTaxableIncome";
    public const string FederalTaxableIncomeBeforeQbiBase = "federalTaxableIncomeBeforeQbi";
    public const string NetProfitBase = "netProfit";

    [JsonPropertyName("year")]
    public int Year { get; set; }

    /// <summary>What the state's income starts from: one of the base constants, federal AGI when blank.</summary>
    [JsonPropertyName("base")]
    public string? Base { get; set; }

    /// <summary>Business income taken off first, up to this amount, as Ohio does.</summary>
    [JsonPropertyName("businessIncomeDeduction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal BusinessIncomeDeduction { get; set; }

    /// <summary>A number, or the word "federal" for a state that uses the federal standard deduction.</summary>
    [JsonPropertyName("standardDeduction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement StandardDeduction { get; set; }

    [JsonPropertyName("standardDeductionPhaseout")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsPhaseout? StandardDeductionPhaseout { get; set; }

    [JsonPropertyName("personalExemption")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PersonalExemption { get; set; }

    [JsonPropertyName("personalExemptionPhaseout")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsPhaseout? PersonalExemptionPhaseout { get; set; }

    [JsonPropertyName("personalCredit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PersonalCredit { get; set; }

    [JsonPropertyName("personalCreditPhaseout")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsPhaseout? PersonalCreditPhaseout { get; set; }

    /// <summary>A credit worked out as a share of the bracket tax, set by federal AGI, such as Connecticut's personal tax credit.</summary>
    [JsonPropertyName("personalCreditRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<UsRateOver>? PersonalCreditRate { get; set; }

    /// <summary>Marginal rates on the state's taxable income, from zero up.</summary>
    [JsonPropertyName("brackets")]
    public List<UsRateOver> Brackets { get; set; } = [];

    /// <summary>New York's recapture of its lower brackets, applied straight after the bracket tax.</summary>
    [JsonPropertyName("recapture")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<UsRecapture>? Recapture { get; set; }

    /// <summary>No tax is owed when federal AGI is at most this.</summary>
    [JsonPropertyName("zeroTaxIfIncomeAtMost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ZeroTaxIfIncomeAtMost { get; set; }

    [JsonPropertyName("federalTaxDeduction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsFederalTaxDeduction? FederalTaxDeduction { get; set; }

    [JsonPropertyName("sources")]
    public List<UsSource> Sources { get; set; } = [];

    /// <summary>The standard deduction for a single filer, given the federal one for a state that follows it.</summary>
    public decimal StandardDeductionFor(decimal federalStandardDeduction) => StandardDeduction.ValueKind switch
    {
        JsonValueKind.Number => StandardDeduction.GetDecimal(),
        JsonValueKind.String when string.Equals(StandardDeduction.GetString(), "federal", StringComparison.OrdinalIgnoreCase) => federalStandardDeduction,
        _ => 0m
    };
}

/// <summary>An amount reduced in a straight line by federal AGI: whole at or below From, Minimum at or above To.</summary>
public class UsPhaseout
{
    [JsonPropertyName("from")]
    public decimal From { get; set; }

    [JsonPropertyName("to")]
    public decimal To { get; set; }

    [JsonPropertyName("minimum")]
    public decimal Minimum { get; set; }

    public decimal Apply(decimal amount, decimal agi)
    {
        if (To <= From || agi <= From)
        {
            return amount;
        }

        if (agi >= To)
        {
            return Math.Min(amount, Minimum);
        }

        return amount - ((amount - Minimum) * (agi - From) / (To - From));
    }
}

/// <summary>A rate that applies above an amount.</summary>
public class UsRateOver
{
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

/// <summary>A share that applies once federal AGI is above an amount.</summary>
public class UsRateByAgi
{
    [JsonPropertyName("agiOver")]
    public decimal AgiOver { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

/// <summary>Federal income tax the state lets its residents deduct.</summary>
public class UsFederalTaxDeduction
{
    /// <summary>The most that can be deducted, or null for no limit.</summary>
    [JsonPropertyName("cap")]
    public decimal? Cap { get; set; }

    [JsonPropertyName("phaseout")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsPhaseout? Phaseout { get; set; }

    /// <summary>The share of federal tax that may be deducted, set by federal AGI, as Missouri does; all of it when absent.</summary>
    [JsonPropertyName("percentOfTaxByAgi")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<UsRateByAgi>? PercentOfTaxByAgi { get; set; }
}

/// <summary>
/// One row of New York's recapture: once federal AGI passes AgiOver, the tax moves towards either a flat rate on all taxable income or the schedule tax plus a fixed amount, by the share of PhaseInWidth that AGI is past it.
/// </summary>
public class UsRecapture
{
    [JsonPropertyName("agiOver")]
    public decimal AgiOver { get; set; }

    [JsonPropertyName("taxableIncomeOver")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TaxableIncomeOver { get; set; }

    [JsonPropertyName("taxableIncomeAtMost")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? TaxableIncomeAtMost { get; set; }

    [JsonPropertyName("phaseInWidth")]
    public decimal PhaseInWidth { get; set; }

    [JsonPropertyName("flatRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? FlatRate { get; set; }

    [JsonPropertyName("recaptureBase")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? RecaptureBase { get; set; }

    [JsonPropertyName("incrementalBenefit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? IncrementalBenefit { get; set; }
}

/// <summary>A local resident income tax's own return figures where its withholding tables differ, such as New York City's rate schedule.</summary>
public class UsLocalResidentTax
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("brackets")]
    public List<UsRateOver> Brackets { get; set; } = [];

    [JsonPropertyName("sources")]
    public List<UsSource> Sources { get; set; } = [];
}
