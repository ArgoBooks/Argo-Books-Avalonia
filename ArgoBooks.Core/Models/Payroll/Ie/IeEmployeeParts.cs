namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>A salary or hourly rate from a date: the yearly salary for salaried staff, the hourly rate for hourly staff.</summary>
public class IeSalary
{
    [JsonPropertyName("from")]
    public DateTime From { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    public IeSalary Copy() => new() { From = From, Amount = Amount };
}

/// <summary>A pension the employee pays into through payroll, with the employer's part if any.</summary>
public class IePension
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public IePensionType Type { get; set; }

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    /// <summary>The scheme's Pensions Authority tracing number, which Enhanced Reporting and payslips carry.</summary>
    [JsonPropertyName("tracingNumber")]
    public string TracingNumber { get; set; } = string.Empty;

    [JsonPropertyName("employeeKind")]
    public IeAmountKind EmployeeKind { get; set; }

    /// <summary>A percent of pay or a fixed amount each pay, as <see cref="EmployeeKind"/> says.</summary>
    [JsonPropertyName("employeeAmount")]
    public decimal EmployeeAmount { get; set; }

    [JsonPropertyName("employerKind")]
    public IeAmountKind EmployerKind { get; set; }

    /// <summary>A percent of pay or a fixed amount each pay, as <see cref="EmployerKind"/> says.</summary>
    [JsonPropertyName("employerAmount")]
    public decimal EmployerAmount { get; set; }

    [JsonPropertyName("from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? From { get; set; }

    [JsonPropertyName("to")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? To { get; set; }

    public IePension Copy() => (IePension)MemberwiseClone();
}

/// <summary>A company car the employee may use privately, valued by Revenue's CO2 and business kilometres table.</summary>
public class IeCompanyCar
{
    [JsonPropertyName("fuel")]
    public IeCarFuel Fuel { get; set; }

    /// <summary>The car's CO2 emissions; the category is read from it when it is given.</summary>
    [JsonPropertyName("co2GramsPerKm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Co2GramsPerKm { get; set; }

    [JsonPropertyName("co2Category")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeCo2Category? Co2Category { get; set; }

    /// <summary>The car's list price new, including VAT and VRT, less any discount.</summary>
    [JsonPropertyName("originalMarketValue")]
    public decimal OriginalMarketValue { get; set; }

    [JsonPropertyName("availableFrom")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AvailableFrom { get; set; }

    [JsonPropertyName("availableTo")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AvailableTo { get; set; }

    [JsonPropertyName("businessKm")]
    public IeBusinessKm BusinessKm { get; set; }

    /// <summary>The employee meets Revenue's conditions for the 20% reduction for low business kilometres.</summary>
    [JsonPropertyName("lowKmRelief")]
    public bool LowKmRelief { get; set; }

    /// <summary>What the employee pays the employer for the car in a year, which comes off the benefit.</summary>
    [JsonPropertyName("employeePaysYearly")]
    public decimal EmployeePaysYearly { get; set; }

    public IeCompanyCar Copy() => (IeCompanyCar)MemberwiseClone();
}

/// <summary>Medical insurance the employer pays for the employee.</summary>
public class IeMedicalInsurance
{
    /// <summary>The gross premium a year, before the insurer's relief at source.</summary>
    [JsonPropertyName("yearlyPremium")]
    public decimal YearlyPremium { get; set; }

    [JsonPropertyName("policyStart")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PolicyStart { get; set; }

    public IeMedicalInsurance Copy() => (IeMedicalInsurance)MemberwiseClone();
}

/// <summary>A benefit in kind other than a company car or medical insurance.</summary>
public class IeOtherBenefit
{
    [JsonPropertyName("kind")]
    public IeOtherBenefitKind Kind { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("yearlyValue")]
    public decimal YearlyValue { get; set; }

    /// <summary>The value is taxed in equal parts each pay through the year rather than all at once.</summary>
    [JsonPropertyName("spreadOverYear")]
    public bool SpreadOverYear { get; set; }

    [JsonPropertyName("from")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? From { get; set; }

    [JsonPropertyName("to")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? To { get; set; }

    [JsonPropertyName("loanKind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeLoanKind? LoanKind { get; set; }

    [JsonPropertyName("loanBalance")]
    public decimal LoanBalance { get; set; }

    /// <summary>The interest the employee pays on a preferential loan in a year.</summary>
    [JsonPropertyName("interestPaid")]
    public decimal InterestPaid { get; set; }

    public IeOtherBenefit Copy() => (IeOtherBenefit)MemberwiseClone();
}

/// <summary>A small benefit given under Revenue's small benefit exemption.</summary>
public class IeSmallBenefit
{
    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>Paid in cash, which the exemption never covers.</summary>
    [JsonPropertyName("isCash")]
    public bool IsCash { get; set; }

    public IeSmallBenefit Copy() => (IeSmallBenefit)MemberwiseClone();
}

/// <summary>The employee's entry from NAERSA's Auto Enrolment Payroll Notification, kept as NAERSA sent it.</summary>
public class IeAepnEntry
{
    /// <summary>The AEPN number, kept as text because NAERSA sends it as a number in some files and text in others.</summary>
    [JsonPropertyName("aepnNumber")]
    public string AepnNumber { get; set; } = string.Empty;

    [JsonPropertyName("ppsn")]
    public string Ppsn { get; set; } = string.Empty;

    [JsonPropertyName("employmentId")]
    public string EmploymentId { get; set; } = string.Empty;

    [JsonPropertyName("enrolmentDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? EnrolmentDate { get; set; }

    /// <summary>The enrolment status as NAERSA writes it, such as "Active" or "Opted Out".</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("changeEvent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChangeEvent { get; set; }

    [JsonPropertyName("issueDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? IssueDate { get; set; }

    /// <summary>The employee's contribution rate as a percent of gross pay.</summary>
    [JsonPropertyName("employeeRate")]
    public decimal EmployeeRate { get; set; }

    /// <summary>The employer's contribution rate as a percent of gross pay.</summary>
    [JsonPropertyName("employerRate")]
    public decimal EmployerRate { get; set; }

    /// <summary>NAERSA's download time for the AEPN, which each contribution line quotes back.</summary>
    [JsonPropertyName("downloadedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DownloadedAt { get; set; }

    [JsonPropertyName("exitDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ExitDate { get; set; }

    public IeAepnEntry Copy() => (IeAepnEntry)MemberwiseClone();
}

/// <summary>Pay and deductions from this employment earlier in the tax year, before the company used Argo Books.</summary>
public class IeEarlierThisYear
{
    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    [JsonPropertyName("payForIncomeTax")]
    public decimal PayForIncomeTax { get; set; }

    [JsonPropertyName("incomeTax")]
    public decimal IncomeTax { get; set; }

    [JsonPropertyName("payForUsc")]
    public decimal PayForUsc { get; set; }

    [JsonPropertyName("usc")]
    public decimal Usc { get; set; }

    [JsonPropertyName("lpt")]
    public decimal Lpt { get; set; }

    [JsonPropertyName("myFutureFundGross")]
    public decimal MyFutureFundGross { get; set; }

    public IeEarlierThisYear Copy() => (IeEarlierThisYear)MemberwiseClone();
}

/// <summary>How and when the employee left.</summary>
public class IeLeaving
{
    [JsonPropertyName("lastDay")]
    public DateTime LastDay { get; set; }

    [JsonPropertyName("reason")]
    public IeLeavingReason Reason { get; set; }

    [JsonPropertyName("dateOfDeath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DateOfDeath { get; set; }

    [JsonPropertyName("untakenLeaveDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UntakenLeaveDays { get; set; }

    /// <summary>The day's pay the untaken leave is paid at; null means the engine works it out from the salary.</summary>
    [JsonPropertyName("dailyRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DailyRate { get; set; }

    public IeLeaving Copy() => (IeLeaving)MemberwiseClone();
}
