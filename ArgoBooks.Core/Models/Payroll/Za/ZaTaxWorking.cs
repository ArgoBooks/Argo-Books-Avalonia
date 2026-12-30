namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>Every figure a line's PAYE came from, kept so the payslip, the tax card and a later rework of the year use the same numbers.</summary>
public sealed record ZaTaxWorking
{
    [JsonPropertyName("method")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaTaxMethod Method { get; set; }

    /// <summary>The pay periods in the tax year at the line's frequency, which the balance is annualised with.</summary>
    [JsonPropertyName("periodsInYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PeriodsInYear { get; set; }

    /// <summary>The share of the pay period the employee was employed for, to four decimals, when they joined or left partway through it; null for a whole period.</summary>
    [JsonPropertyName("periodPortion")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PeriodPortion { get; set; }

    /// <summary>Pay and taxable benefits that count for tax, irregular pay included.</summary>
    [JsonPropertyName("remuneration")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Remuneration { get; set; }

    /// <summary>The part of the remuneration that is a bonus, an annual payment or spread over periods.</summary>
    [JsonPropertyName("irregular")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Irregular { get; set; }

    /// <summary>The employee's and the business's retirement fund contributions.</summary>
    [JsonPropertyName("retirementContributions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal RetirementContributions { get; set; }

    [JsonPropertyName("retirementDeduction")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal RetirementDeduction { get; set; }

    /// <summary>Regular remuneration less the retirement deduction, which the period's tax is worked on.</summary>
    [JsonPropertyName("balance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Balance { get; set; }

    [JsonPropertyName("annualEquivalent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AnnualEquivalent { get; set; }

    /// <summary>Tax on the annual equivalent less the rebates.</summary>
    [JsonPropertyName("annualTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AnnualTax { get; set; }

    [JsonPropertyName("periodTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal PeriodTax { get; set; }

    /// <summary>The tax the irregular pay adds on top of the regular pay's.</summary>
    [JsonPropertyName("irregularTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal IrregularTax { get; set; }

    [JsonPropertyName("taxBeforeCredits")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TaxBeforeCredits { get; set; }

    /// <summary>The medical tax credit due for the period.</summary>
    [JsonPropertyName("medicalCredit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal MedicalCredit { get; set; }

    [JsonPropertyName("additionalMedicalCredit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AdditionalMedicalCredit { get; set; }

    /// <summary>The part of the medical credit the tax left room for, reported under code 4116.</summary>
    [JsonPropertyName("medicalCreditUsed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal MedicalCreditUsed { get; set; }

    /// <summary>The part of the additional medical credit the tax left room for, reported under code 4120.</summary>
    [JsonPropertyName("additionalMedicalCreditUsed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AdditionalMedicalCreditUsed { get; set; }

    /// <summary>What the final tax-period calculation or newer tables changed this pay's PAYE by.</summary>
    [JsonPropertyName("adjustment")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Adjustment { get; set; }

    [JsonPropertyName("paye")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Paye { get; set; }

    [JsonPropertyName("directiveNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DirectiveNumber { get; set; }

    /// <summary>The PAYE is the whole tax period's, worked on the last pay of the tax year or a final pay.</summary>
    [JsonPropertyName("finalPeriod")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FinalPeriod { get; set; }

    /// <summary>The revision of the rates edition the tax was worked with.</summary>
    [JsonPropertyName("editionRevision")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int EditionRevision { get; set; }

    /// <summary>The edition held last year's tables carried forward, so a later pay reworks this one once SARS's new tables arrive.</summary>
    [JsonPropertyName("editionCarriedForward")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EditionCarriedForward { get; set; }
}
