namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>A pay rate from a date, which applies from the first pay period starting on or after it.</summary>
public class ZaPayChange
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    /// <summary>An annual salary or an hourly rate, as <see cref="Employee.PayRate"/> means it.</summary>
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

/// <summary>An allowance paid every month in the same amount.</summary>
public class ZaFixedAllowance
{
    [JsonPropertyName("kind")]
    public ZaAllowanceKind Kind { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("monthlyAmount")]
    public decimal MonthlyAmount { get; set; }

    /// <summary>At least 80% of the travel is for work, so 20% of a travel allowance is taxed instead of 80%.</summary>
    [JsonPropertyName("mostlyBusiness")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MostlyBusiness { get; set; }
}

/// <summary>A car the business gives the employee to use, a taxable benefit worked out from its determined value.</summary>
public class ZaCompanyCar
{
    /// <summary>The car's cost price including VAT, without finance charges.</summary>
    [JsonPropertyName("determinedValue")]
    public decimal DeterminedValue { get; set; }

    [JsonPropertyName("maintenancePlan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MaintenancePlan { get; set; }

    /// <summary>At least 80% of the driving is for work, so 20% of the benefit is taxed instead of 80%.</summary>
    [JsonPropertyName("mostlyBusiness")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MostlyBusiness { get; set; }

    /// <summary>What the employee pays towards the car each month, which comes off the benefit.</summary>
    [JsonPropertyName("employeePaysMonthly")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal EmployeePaysMonthly { get; set; }
}

/// <summary>Money the business lent the employee, repaid from their pay; the balance is the amount less every loan recovery on recorded lines.</summary>
public class ZaStaffLoan
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("lentOn")]
    public DateTime LentOn { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The yearly interest the employee pays, as a fraction such as 0.05; interest below the official rate is a taxable benefit.</summary>
    [JsonPropertyName("interestRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal InterestRate { get; set; }

    [JsonPropertyName("repaymentPerPay")]
    public decimal RepaymentPerPay { get; set; }
}

/// <summary>An employee's membership of a retirement fund or union in the payroll setup.</summary>
public class ZaFundMembership
{
    /// <summary>The <see cref="ZaFund.Id"/> of the fund in the payroll setup.</summary>
    [JsonPropertyName("fundId")]
    public string FundId { get; set; } = string.Empty;

    [JsonPropertyName("basis")]
    public ZaFundBasis Basis { get; set; }

    /// <summary>The employee's contribution: a percentage of salary such as 7.5, or an amount a month, as <see cref="Basis"/> says.</summary>
    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    /// <summary>The business's contribution, on the same basis.</summary>
    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }
}

/// <summary>The medical scheme the employee belongs to through payroll; the business's share is a taxable benefit and counts as paid by the employee.</summary>
public class ZaMedicalAid
{
    /// <summary>The <see cref="ZaFund.Id"/> of the medical scheme in the payroll setup.</summary>
    [JsonPropertyName("fundId")]
    public string FundId { get; set; } = string.Empty;

    /// <summary>The main member and their dependants, which the medical tax credit is worked out from.</summary>
    [JsonPropertyName("members")]
    public int Members { get; set; }

    /// <summary>The whole contribution a month, the business's share included.</summary>
    [JsonPropertyName("monthlyContribution")]
    public decimal MonthlyContribution { get; set; }

    [JsonPropertyName("employerMonthly")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal EmployerMonthly { get; set; }
}

/// <summary>How the employee's PAYE is worked out.</summary>
public sealed record ZaTaxSettings
{
    [JsonPropertyName("method")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaTaxMethod Method { get; set; }

    [JsonPropertyName("directiveNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DirectiveNumber { get; set; }

    /// <summary>The directive's percentage of pay, such as 18 for 18%.</summary>
    [JsonPropertyName("directivePercent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal DirectivePercent { get; set; }

    /// <summary>The directive's amount of tax a pay.</summary>
    [JsonPropertyName("directiveAmount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal DirectiveAmount { get; set; }

    /// <summary>The tax year the directive is for, named by the year it ends, such as 2027.</summary>
    [JsonPropertyName("directiveTaxYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DirectiveTaxYear { get; set; }

    /// <summary>Extra PAYE the employee asked for, taken from every pay.</summary>
    [JsonPropertyName("extraPerPay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal ExtraPerPay { get; set; }
}

/// <summary>Whether the employee pays UIF, and the UIF declaration's reason when not.</summary>
public sealed record ZaUifSettings
{
    [JsonPropertyName("contributes")]
    public bool Contributes { get; set; } = true;

    /// <summary>The declaration's non-contribution code: 01 under 24 hours a month, 03 government, 04 repatriated at the end of a contract, 05 commission only.</summary>
    [JsonPropertyName("notContributingReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NotContributingReason { get; set; }
}

/// <summary>What the Employment Tax Incentive needs to know about the employee beyond their pay.</summary>
public sealed record ZaEtiSettings
{
    /// <summary>The ETI employment date the certificate carries in code 3190; null uses the employee's start date.</summary>
    [JsonPropertyName("employedFrom")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EmployedFrom { get; set; }

    /// <summary>Qualifying months claimed before payroll moved to Argo Books, which count toward the 24.</summary>
    [JsonPropertyName("monthsBeforeArgo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int MonthsBeforeArgo { get; set; }

    /// <summary>Related to the owner, which rules out ETI.</summary>
    [JsonPropertyName("connected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Connected { get; set; }

    [JsonPropertyName("domesticWorker")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DomesticWorker { get; set; }
}

/// <summary>The minimum wage an employee's ordinary hourly pay is checked against.</summary>
public sealed record ZaWageMeasure
{
    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ZaWageMeasureKind Kind { get; set; }

    /// <summary>The hourly minimum the employer typed, for <see cref="ZaWageMeasureKind.Own"/>.</summary>
    [JsonPropertyName("ownHourly")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal OwnHourly { get; set; }

    /// <summary>A learner on a registered learnership, whose pay is left out of SDL.</summary>
    [JsonPropertyName("learnership")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Learnership { get; set; }
}

/// <summary>Pay and tax for the current tax year from before payroll started in Argo Books, which the year's totals, the final tax-period calculation and the certificates count.</summary>
public class ZaBeforeArgo
{
    /// <summary>The tax year the figures are for, named by the year it ends, such as 2027.</summary>
    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    [JsonPropertyName("periodsPaid")]
    public int PeriodsPaid { get; set; }

    /// <summary>The amounts by IRP5 code, such as "3601" for salary.</summary>
    [JsonPropertyName("byCode")]
    public Dictionary<string, decimal> ByCode { get; set; } = [];

    [JsonPropertyName("paye")]
    public decimal Paye { get; set; }

    /// <summary>UIF taken from the employee; the business paid the same again.</summary>
    [JsonPropertyName("uifEmployee")]
    public decimal UifEmployee { get; set; }

    [JsonPropertyName("sdl")]
    public decimal Sdl { get; set; }

    /// <summary>The medical tax credit used.</summary>
    [JsonPropertyName("medicalCredit")]
    public decimal MedicalCredit { get; set; }

    [JsonPropertyName("additionalMedicalCredit")]
    public decimal AdditionalMedicalCredit { get; set; }
}

/// <summary>How the employee left, set by the final pay together with <see cref="Employee.EndDate"/>.</summary>
public class ZaLeaving
{
    [JsonPropertyName("lastDay")]
    public DateTime LastDay { get; set; }

    /// <summary>The UIF declaration's employment status code, such as 06 for resigned.</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("notes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notes { get; set; }
}
