namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>The Indian figures stored on a pay run line. Null for a Canadian or US line.</summary>
public class IndiaPayLine
{
    /// <summary>PF, pension, EDLI, ESI, Professional Tax, Labour Welfare Fund and TDS, each with the body it is paid to.</summary>
    [JsonPropertyName("statutory")]
    public List<IndiaStatutoryLine> Statutory { get; set; } = [];

    /// <summary>The year's income tax as it stood on the pay date, which the payslip prints.</summary>
    [JsonPropertyName("incomeTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndiaTaxWorking? IncomeTax { get; set; }

    /// <summary>The leaving details when the line is someone's final settlement; null on every other line.</summary>
    [JsonPropertyName("settlement")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndiaSettlement? Settlement { get; set; }

    /// <summary>Amounts taken from pay that stay with the business, such as an advance repaid or notice not served.</summary>
    [JsonPropertyName("recoveries")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IndiaRecovery>? Recoveries { get; set; }

    /// <summary>The accounting year, such as 2026-27, when the line's bonus is the statutory bonus for it.</summary>
    [JsonPropertyName("bonusYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BonusYear { get; set; }

    [JsonIgnore]
    public decimal TotalRecovered => Recoveries?.Sum(r => r.Amount) ?? 0m;

    /// <summary>Everything owed to government for the line, the employee's and the employer's.</summary>
    [JsonIgnore]
    public decimal TotalStatutory => Statutory.Sum(s => s.Employee + s.Employer);

    /// <summary>What comes out of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployeeShare => Statutory.Sum(s => s.Employee);

    /// <summary>What the employer pays on top of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployerShare => Statutory.Sum(s => s.Employer);

    #region Inputs

    /// <summary>Days of the month not paid for, such as leave without pay; the EPFO return calls them NCP days.</summary>
    [JsonPropertyName("daysWithoutPay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal DaysWithoutPay { get; set; }

    [JsonPropertyName("overtimeHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal OvertimeHours { get; set; }

    /// <summary>One-off amounts this month under the setup's components, such as commission or arrears; a bonus goes in the line's own bonus.</summary>
    [JsonPropertyName("oneOffs")]
    public List<IndiaComponentAmount> OneOffs { get; set; } = [];

    #endregion

    #region Worked out

    /// <summary>The first day of the month the wages are for, which decides the PF and ESI month and the ESI contribution period.</summary>
    [JsonPropertyName("wageMonth")]
    public DateTime WageMonth { get; set; }

    /// <summary>Days in the month the wages are for, which a monthly amount is divided by for each day.</summary>
    [JsonPropertyName("daysInMonth")]
    public int DaysInMonth { get; set; }

    /// <summary>Days employed in the period less days without pay.</summary>
    [JsonPropertyName("daysPaid")]
    public decimal DaysPaid { get; set; }

    /// <summary>Each component of the month's pay, with its monthly rate.</summary>
    [JsonPropertyName("earnings")]
    public List<IndiaEarning> Earnings { get; set; } = [];

    /// <summary>The Labour Codes' wages for the month, which PF and ESI are worked out on.</summary>
    [JsonPropertyName("codeWages")]
    public decimal CodeWages { get; set; }

    /// <summary>The month's pay left out of Code wages, such as HRA and overtime, that the half-of-pay test counts.</summary>
    [JsonPropertyName("leftOut")]
    public decimal LeftOut { get; set; }

    /// <summary>The part of the left-out pay above half of all pay, which counts as wages anyway.</summary>
    [JsonPropertyName("addedBack")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal AddedBack { get; set; }

    /// <summary>Covered by ESI this month; once covered, an employee stays covered to the end of the six-month contribution period.</summary>
    [JsonPropertyName("esiCovered")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EsiCovered { get; set; }

    #endregion
}

/// <summary>One component of a month's pay.</summary>
public class IndiaEarning
{
    [JsonPropertyName("componentId")]
    public string ComponentId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("codeWages")]
    public IndiaCodeWagesTreatment CodeWages { get; set; }

    [JsonPropertyName("taxable")]
    public IndiaTaxTreatment Taxable { get; set; }

    [JsonPropertyName("paidAs")]
    public IndiaComponentPaidAs PaidAs { get; set; }

    /// <summary>The full monthly amount on the salary in force at the end of the period; zero for overtime and one-off pay.</summary>
    [JsonPropertyName("monthlyRate")]
    public decimal MonthlyRate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The part of the amount that is free of income tax, such as gratuity within the tax-free limit.</summary>
    [JsonPropertyName("taxExempt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TaxExempt { get; set; }
}

/// <summary>One statutory amount on a pay run line, with the body it is paid to.</summary>
public class IndiaStatutoryLine
{
    /// <summary>What the amount is, from <c>IndiaStatutoryCodes</c>, such as "pf" or "pt:MH".</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Who it is paid to, such as "epfo" or "pt:MH", which groups the line with others paid together.</summary>
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("agencyName")]
    public string AgencyName { get; set; } = string.Empty;

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    /// <summary>The wages the amount was worked out on, which the PF and ESI returns report.</summary>
    [JsonPropertyName("wages")]
    public decimal Wages { get; set; }

    /// <summary>The part of <see cref="Employee"/> that makes good earlier months, as when Haryana publishes a higher cap after months were paid; kept so no later run takes it again.</summary>
    [JsonPropertyName("catchUpEmployee")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CatchUpEmployee { get; set; }

    /// <summary>The part of <see cref="Employer"/> that makes good earlier months.</summary>
    [JsonPropertyName("catchUpEmployer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CatchUpEmployer { get; set; }

    /// <summary>The part of <see cref="Employer"/> the business adds so the welfare fund receives the state's least amount for the establishment, shared over the run's members.</summary>
    [JsonPropertyName("topUp")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal TopUp { get; set; }
}
