namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>How an employee's income tax for the year was worked out, and the share taken in one month.</summary>
public class IndiaTaxWorking
{
    /// <summary>The tax year, such as 2026-27.</summary>
    [JsonPropertyName("taxYear")]
    public string TaxYear { get; set; } = string.Empty;

    [JsonPropertyName("regime")]
    public IndiaTaxRegime Regime { get; set; }

    /// <summary>Taxable salary for the whole year: paid so far, this month, the months still to come, and earlier employers'.</summary>
    [JsonPropertyName("salary")]
    public decimal Salary { get; set; }

    [JsonPropertyName("hraExempt")]
    public decimal HraExempt { get; set; }

    [JsonPropertyName("standardDeduction")]
    public decimal StandardDeduction { get; set; }

    /// <summary>Professional Tax for the year, which only the old regime takes off salary.</summary>
    [JsonPropertyName("professionalTax")]
    public decimal ProfessionalTax { get; set; }

    [JsonPropertyName("otherIncome")]
    public decimal OtherIncome { get; set; }

    /// <summary>Home-loan interest set against income, up to its limit.</summary>
    [JsonPropertyName("homeLoanInterest")]
    public decimal HomeLoanInterest { get; set; }

    /// <summary>PF and declared savings under section 123, up to the limit.</summary>
    [JsonPropertyName("savings")]
    public decimal Savings { get; set; }

    [JsonPropertyName("ownPension")]
    public decimal OwnPension { get; set; }

    [JsonPropertyName("healthInsurance")]
    public decimal HealthInsurance { get; set; }

    /// <summary>The income tax is worked out on, rounded to ₹10.</summary>
    [JsonPropertyName("taxableIncome")]
    public decimal TaxableIncome { get; set; }

    /// <summary>Tax from the slabs, before the rebate.</summary>
    [JsonPropertyName("tax")]
    public decimal Tax { get; set; }

    [JsonPropertyName("rebate")]
    public decimal Rebate { get; set; }

    [JsonPropertyName("surcharge")]
    public decimal Surcharge { get; set; }

    [JsonPropertyName("cess")]
    public decimal Cess { get; set; }

    /// <summary>Tax, less the rebate, plus surcharge and cess, rounded to ₹10.</summary>
    [JsonPropertyName("taxForYear")]
    public decimal TaxForYear { get; set; }

    /// <summary>Taken before this month: by this employer, before Argo Books and by earlier employers.</summary>
    [JsonPropertyName("takenBefore")]
    public decimal TakenBefore { get; set; }

    [JsonPropertyName("thisMonth")]
    public decimal ThisMonth { get; set; }

    [JsonPropertyName("monthsAfter")]
    public int MonthsAfter { get; set; }

    /// <summary>What each month after this one is expected to take, if nothing changes.</summary>
    [JsonPropertyName("eachMonthAfter")]
    public decimal EachMonthAfter { get; set; }

    /// <summary>The employee has no valid PAN, so the month's tax is at least the no-PAN share of their pay.</summary>
    [JsonPropertyName("noPan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NoPan { get; set; }

    /// <summary>Declared deductions left out because their proof hadn't come in by the month proofs are needed.</summary>
    [JsonPropertyName("unprovenIgnored")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UnprovenIgnored { get; set; }

    /// <summary>The figure groups used here that Argo Books hasn't confirmed on an official page, so the screens ask the owner to check them.</summary>
    [JsonPropertyName("unchecked")]
    public List<string> Unchecked { get; set; } = [];

    [JsonIgnore]
    public decimal TakenSoFar => TakenBefore + ThisMonth;
}
