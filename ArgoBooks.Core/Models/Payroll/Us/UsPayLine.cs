namespace ArgoBooks.Core.Models.Payroll.Us;

/// <summary>The US figures stored on a pay run line. Null for a Canadian line.</summary>
public class UsPayLine
{
    [JsonPropertyName("overtimeHours")]
    public decimal OvertimeHours { get; set; }

    [JsonPropertyName("overtimePay")]
    public decimal OvertimePay { get; set; }

    [JsonPropertyName("sickHours")]
    public decimal SickHours { get; set; }

    [JsonPropertyName("sickPay")]
    public decimal SickPay { get; set; }

    [JsonPropertyName("sickHoursEarned")]
    public decimal SickHoursEarned { get; set; }

    [JsonPropertyName("sickBalanceAfter")]
    public decimal SickBalanceAfter { get; set; }

    [JsonPropertyName("employerHsa")]
    public decimal EmployerHsa { get; set; }

    /// <summary>The part of the federal tax line withheld on regular wages, which decides whether a later bonus may use the flat rate.</summary>
    [JsonPropertyName("federalRegularWithholding")]
    public decimal FederalRegularWithholding { get; set; }

    /// <summary>Tips customers paid by card, paid out on this check.</summary>
    [JsonPropertyName("cardTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CardTips { get; set; }

    /// <summary>Tips the employee already holds and reported, taxed but not paid.</summary>
    [JsonPropertyName("cashTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CashTips { get; set; }

    /// <summary>The card tips this pay taxed, including the month's earlier untaxed ones.</summary>
    [JsonPropertyName("taxedCardTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TaxedCardTips { get; set; }

    /// <summary>The cash tips this pay taxed, including the month's earlier untaxed ones.</summary>
    [JsonPropertyName("taxedCashTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TaxedCashTips { get; set; }

    [JsonPropertyName("taxes")]
    public List<UsTaxLine> Taxes { get; set; } = [];

    [JsonPropertyName("deductions")]
    public List<UsDeductionLine> Deductions { get; set; } = [];

    /// <summary>Every tax on the line, the employee's and the employer's: what the agencies are paid, without the deductions.</summary>
    [JsonIgnore]
    public decimal TotalTaxes => Taxes.Sum(t => t.Employee + t.Employer);

    /// <summary>The employer's own taxes, paid on top of wages.</summary>
    [JsonIgnore]
    public decimal EmployerShare => Taxes.Sum(t => t.Employer);
}

/// <summary>One tax on a pay run line, with the agency it is paid to.</summary>
public class UsTaxLine
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("agencyName")]
    public string AgencyName { get; set; } = string.Empty;

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    [JsonPropertyName("taxableWages")]
    public decimal TaxableWages { get; set; }

    /// <summary>How much of the employee's extra withholding or flat fee was left off so take-home pay doesn't go below zero.</summary>
    [JsonPropertyName("reducedBy")]
    public decimal ReducedBy { get; set; }

    /// <summary>The part of the taxable wages that is tips.</summary>
    [JsonPropertyName("tipWages")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TipWages { get; set; }

    /// <summary>Social Security or Medicare on this pay's tips not collected, carried forward.</summary>
    [JsonPropertyName("tipShortfall")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TipShortfall { get; set; }

    /// <summary>The part of the employee's amount that paid earlier shortfalls.</summary>
    [JsonPropertyName("collectedForEarlier")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CollectedForEarlier { get; set; }

    /// <summary>The earlier shortfall this pay gave up collecting.</summary>
    [JsonPropertyName("writtenOff")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal WrittenOff { get; set; }

    /// <summary>Tax on tips that is dropped for good, such as income tax.</summary>
    [JsonPropertyName("uncollected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Uncollected { get; set; }
}

/// <summary>One deduction taken on a pay run line.</summary>
public class UsDeductionLine
{
    [JsonPropertyName("kind")]
    public UsDeductionKind Kind { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>How much less than the employee's usual deduction was taken so take-home pay doesn't go below zero.</summary>
    [JsonPropertyName("reducedBy")]
    public decimal ReducedBy { get; set; }
}
