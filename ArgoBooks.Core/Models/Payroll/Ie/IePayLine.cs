namespace ArgoBooks.Core.Models.Payroll.Ie;

/// <summary>The Irish figures stored on a pay run line. Null for every other country.</summary>
public class IePayLine
{
    /// <summary>Income tax, USC, LPT, PRSI, MyFutureFund and pensions, each with the body it is paid to.</summary>
    [JsonPropertyName("statutory")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PayrollStatutoryLine> Statutory { get; set; } = [];

    /// <summary>Everything owed to Revenue, NAERSA and the pension providers for the line, the employee's and the employer's.</summary>
    [JsonIgnore]
    public decimal TotalStatutory => Statutory.Sum(s => s.Employee + s.Employer);

    /// <summary>What comes out of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployeeShare => Statutory.Sum(s => s.Employee);

    /// <summary>What the employer pays on top of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployerShare => Statutory.Sum(s => s.Employer);

    /// <summary>Days paid in a period the employee started or left in; null for the whole period.</summary>
    [JsonPropertyName("daysPaid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DaysPaid { get; set; }

    /// <summary>The working days in the period, which a part period's pay is shared over.</summary>
    [JsonPropertyName("workingDays")]
    public decimal WorkingDays { get; set; }

    [JsonPropertyName("hours")]
    public decimal Hours { get; set; }

    [JsonPropertyName("overtimeHours")]
    public decimal OvertimeHours { get; set; }

    /// <summary>The one-off pay and deductions entered for this pay.</summary>
    [JsonPropertyName("otherPay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeOtherPayItem> OtherPay { get; set; } = [];

    [JsonPropertyName("sickDays")]
    public decimal SickDays { get; set; }

    [JsonPropertyName("untakenLeaveDays")]
    public decimal UntakenLeaveDays { get; set; }

    [JsonPropertyName("untakenLeavePay")]
    public decimal UntakenLeavePay { get; set; }

    /// <summary>The employee's last pay, which closes the employment in the payroll submission.</summary>
    [JsonPropertyName("isFinal")]
    public bool IsFinal { get; set; }

    [JsonPropertyName("frequency")]
    public PayFrequency Frequency { get; set; }

    [JsonPropertyName("taxYear")]
    public int TaxYear { get; set; }

    /// <summary>The pay period in the tax year, counted from 1.</summary>
    [JsonPropertyName("periodNumber")]
    public int PeriodNumber { get; set; }

    /// <summary>The periods in the tax year for the frequency: 52 or 53 weekly, 26 or 27 fortnightly, 13 or 14 four-weekly, 12 monthly.</summary>
    [JsonPropertyName("periodsInYear")]
    public int PeriodsInYear { get; set; }

    /// <summary>The tax week the pay date falls in, which cumulative credits and cut-offs go by.</summary>
    [JsonPropertyName("weekNumber")]
    public int WeekNumber { get; set; }

    /// <summary>A pay date in week 53, which takes a week 1 basis for the extra week.</summary>
    [JsonPropertyName("isWeek53")]
    public bool IsWeek53 { get; set; }

    /// <summary>The reference the payroll submission groups the run's pays under.</summary>
    [JsonPropertyName("payrollRunReference")]
    public string PayrollRunReference { get; set; } = string.Empty;

    /// <summary>The run's number among runs with the same pay date and frequency, 2 for a second run.</summary>
    [JsonPropertyName("runSequence")]
    public int RunSequence { get; set; } = 1;

    /// <summary>The payslip's pay lines, cash and notional.</summary>
    [JsonPropertyName("items")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IePayItemLine> Items { get; set; } = [];

    /// <summary>The pay that is paid out, before deductions.</summary>
    [JsonPropertyName("cashPay")]
    public decimal CashPay { get; set; }

    /// <summary>The taxable value of benefits in kind, which is taxed but never paid out.</summary>
    [JsonPropertyName("notionalPay")]
    public decimal NotionalPay { get; set; }

    /// <summary>Cash pay and notional pay together, as the payroll submission's gross pay.</summary>
    [JsonPropertyName("grossPay")]
    public decimal GrossPay { get; set; }

    [JsonPropertyName("payForIncomeTax")]
    public decimal PayForIncomeTax { get; set; }

    [JsonPropertyName("payForUsc")]
    public decimal PayForUsc { get; set; }

    [JsonPropertyName("payForPrsi")]
    public decimal PayForPrsi { get; set; }

    /// <summary>A copy of the RPN the pay was worked out with, stamped at approval; null when there was none.</summary>
    [JsonPropertyName("rpn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeRpn? Rpn { get; set; }

    [JsonPropertyName("basis")]
    public IeTaxBasis Basis { get; set; }

    /// <summary>Why the pay is on emergency tax; null when it isn't.</summary>
    [JsonPropertyName("emergencyReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeEmergencyReason? EmergencyReason { get; set; }

    [JsonPropertyName("tax")]
    public IeTaxWorking Tax { get; set; } = new();

    [JsonPropertyName("usc")]
    public IeUscWorking Usc { get; set; } = new();

    [JsonPropertyName("prsi")]
    public IePrsiWorking Prsi { get; set; } = new();

    /// <summary>The Local Property Tax taken this pay.</summary>
    [JsonPropertyName("lpt")]
    public decimal Lpt { get; set; }

    [JsonPropertyName("pensions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IePensionLine> Pensions { get; set; } = [];

    /// <summary>The auto-enrolment contributions; null when the employee isn't enrolled.</summary>
    [JsonPropertyName("myFutureFund")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeMffLine? MyFutureFund { get; set; }

    /// <summary>The benefits in kind behind the notional pay.</summary>
    [JsonPropertyName("benefits")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeBenefitLine> Benefits { get; set; } = [];

    /// <summary>Deductions after tax other than the statutory ones, such as a union fee or a loan repayment.</summary>
    [JsonPropertyName("deductions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeDeductionLine> Deductions { get; set; } = [];

    /// <summary>Deductions the pay was too small to cover, carried to the next pay.</summary>
    [JsonPropertyName("owedByEmployee")]
    public decimal OwedByEmployee { get; set; }

    /// <summary>What this pay took back of what was owed from earlier pays.</summary>
    [JsonPropertyName("recovered")]
    public decimal Recovered { get; set; }

    [JsonPropertyName("netPay")]
    public decimal NetPay { get; set; }

    /// <summary>The line item id the payroll submission sent the pay under.</summary>
    [JsonPropertyName("lineItemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LineItemId { get; set; }

    /// <summary>How many submissions have carried the pay, counting corrections.</summary>
    [JsonPropertyName("submissionCount")]
    public int SubmissionCount { get; set; }

    /// <summary>The line item id a correction replaced.</summary>
    [JsonPropertyName("previousLineItemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousLineItemId { get; set; }

    /// <summary>The line item id the MyFutureFund contribution file sent the pay under.</summary>
    [JsonPropertyName("mffLineItemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MffLineItemId { get; set; }

    /// <summary>The line negated for a void: amounts paid, hours, days and weeks change sign; the period, ids, RPN and to-date working stay as they were.</summary>
    public IePayLine Negated()
    {
        var negated = (IePayLine)MemberwiseClone();
        negated.Statutory = [.. Statutory.Select(s => s.Negated())];
        negated.DaysPaid = -DaysPaid;
        negated.Hours = -Hours;
        negated.OvertimeHours = -OvertimeHours;
        negated.OtherPay = [.. OtherPay.Select(o => o.Negated())];
        negated.SickDays = -SickDays;
        negated.UntakenLeaveDays = -UntakenLeaveDays;
        negated.UntakenLeavePay = -UntakenLeavePay;
        negated.Items = [.. Items.Select(i => i.Negated())];
        negated.CashPay = -CashPay;
        negated.NotionalPay = -NotionalPay;
        negated.GrossPay = -GrossPay;
        negated.PayForIncomeTax = -PayForIncomeTax;
        negated.PayForUsc = -PayForUsc;
        negated.PayForPrsi = -PayForPrsi;
        negated.Rpn = Rpn?.Copy();
        negated.Tax = Tax.Negated();
        negated.Usc = Usc.Negated();
        negated.Prsi = Prsi.Negated();
        negated.Lpt = -Lpt;
        negated.Pensions = [.. Pensions.Select(p => p.Negated())];
        negated.MyFutureFund = MyFutureFund?.Negated();
        negated.Benefits = [.. Benefits.Select(b => b.Negated())];
        negated.Deductions = [.. Deductions.Select(d => d.Negated())];
        negated.OwedByEmployee = -OwedByEmployee;
        negated.Recovered = -Recovered;
        negated.NetPay = -NetPay;
        return negated;
    }

    /// <summary>Who the payroll submission last reported the pay for, which a correction compares against; null until the file is made.</summary>
    [JsonPropertyName("reported")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeReportedDetails? Reported { get; set; }
}

/// <summary>The employee details a payslip went to Revenue with: what a correction can put right.</summary>
public sealed record IeReportedDetails
{
    /// <summary>The PPSN as sent; empty for a payslip sent without one.</summary>
    [JsonPropertyName("ppsn")]
    public string Ppsn { get; init; } = string.Empty;

    /// <summary>The Employment ID as sent; empty when the payslip had no PPSN.</summary>
    [JsonPropertyName("employmentId")]
    public string EmploymentId { get; init; } = string.Empty;

    [JsonPropertyName("employerReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EmployerReference { get; init; }

    [JsonPropertyName("firstName")]
    public string FirstName { get; init; } = string.Empty;

    [JsonPropertyName("familyName")]
    public string FamilyName { get; init; } = string.Empty;

    /// <summary>The start date the payslip carried; null when it carried none.</summary>
    [JsonPropertyName("startDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? StartDate { get; init; }

    /// <summary>The leave date the payslip carried; null when it carried none.</summary>
    [JsonPropertyName("leaveDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? LeaveDate { get; init; }

    /// <summary>Whether the employee was a director when paid, which the next payslip compares against.</summary>
    [JsonPropertyName("director")]
    public IeDirector Director { get; init; }

    /// <summary>Whether the payslip carried the director marker.</summary>
    [JsonPropertyName("sendsDirector")]
    public bool SendsDirector { get; init; }
}

/// <summary>A one-off pay or deduction entered for one pay.</summary>
public class IeOtherPayItem
{
    [JsonPropertyName("kind")]
    public IeOtherPayKind Kind { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The days an item counts, such as remote working days or sick days paid.</summary>
    [JsonPropertyName("days")]
    public decimal Days { get; set; }

    /// <summary>The weeks holiday pay in advance covers.</summary>
    [JsonPropertyName("weeks")]
    public decimal Weeks { get; set; }

    /// <summary>Enhanced Reporting's category for travel and subsistence; null for every other kind.</summary>
    [JsonPropertyName("category")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeTravelCategory? Category { get; set; }

    /// <summary>What a salary sacrifice buys; null for every other kind.</summary>
    [JsonPropertyName("sacrifice")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IeSacrificeKind? Sacrifice { get; set; }

    public IeOtherPayItem Negated()
    {
        var negated = (IeOtherPayItem)MemberwiseClone();
        negated.Amount = -Amount;
        negated.Days = -Days;
        negated.Weeks = -Weeks;
        return negated;
    }
}

/// <summary>One line of the payslip's pay.</summary>
public class IePayItemLine
{
    [JsonPropertyName("kind")]
    public IePayItemKind Kind { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>A benefit's value, which is taxed but not paid out.</summary>
    [JsonPropertyName("isNotional")]
    public bool IsNotional { get; set; }

    public IePayItemLine Negated() => new() { Kind = Kind, Name = Name, Amount = -Amount, IsNotional = IsNotional };
}

/// <summary>How the pay's income tax was worked out, kept for the payslip and the tax working window.</summary>
public class IeTaxWorking
{
    [JsonPropertyName("periodCredits")]
    public decimal PeriodCredits { get; set; }

    [JsonPropertyName("periodCutOff")]
    public decimal PeriodCutOff { get; set; }

    [JsonPropertyName("cumulativeCredits")]
    public decimal CumulativeCredits { get; set; }

    [JsonPropertyName("cumulativeCutOff")]
    public decimal CumulativeCutOff { get; set; }

    /// <summary>Pay for income tax this year to date, this pay included.</summary>
    [JsonPropertyName("payToDate")]
    public decimal PayToDate { get; set; }

    [JsonPropertyName("taxToDateBeforeCredits")]
    public decimal TaxToDateBeforeCredits { get; set; }

    /// <summary>Income tax already deducted this year before this pay.</summary>
    [JsonPropertyName("taxAlreadyDeducted")]
    public decimal TaxAlreadyDeducted { get; set; }

    [JsonPropertyName("taxAtStandardRate")]
    public decimal TaxAtStandardRate { get; set; }

    [JsonPropertyName("taxAtHigherRate")]
    public decimal TaxAtHigherRate { get; set; }

    /// <summary>This pay's income tax, negative for a refund.</summary>
    [JsonPropertyName("tax")]
    public decimal Tax { get; set; }

    [JsonPropertyName("isRefund")]
    public bool IsRefund { get; set; }

    /// <summary>A void's copy: this pay's tax changes sign, the to-date working stays as it was.</summary>
    public IeTaxWorking Negated()
    {
        var negated = (IeTaxWorking)MemberwiseClone();
        negated.TaxAtStandardRate = -TaxAtStandardRate;
        negated.TaxAtHigherRate = -TaxAtHigherRate;
        negated.Tax = -Tax;
        return negated;
    }
}

/// <summary>How the pay's USC was worked out.</summary>
public class IeUscWorking
{
    [JsonPropertyName("status")]
    public IeUscStatus Status { get; set; }

    [JsonPropertyName("bands")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IeUscBandLine> Bands { get; set; } = [];

    [JsonPropertyName("payToDate")]
    public decimal PayToDate { get; set; }

    [JsonPropertyName("uscToDate")]
    public decimal UscToDate { get; set; }

    [JsonPropertyName("alreadyDeducted")]
    public decimal AlreadyDeducted { get; set; }

    /// <summary>This pay's USC, negative for a refund.</summary>
    [JsonPropertyName("usc")]
    public decimal Usc { get; set; }

    /// <summary>A void's copy: this pay's USC changes sign, the bands and to-date working stay as they were.</summary>
    public IeUscWorking Negated()
    {
        var negated = (IeUscWorking)MemberwiseClone();
        negated.Bands = [.. Bands.Select(b => b.Copy())];
        negated.Usc = -Usc;
        return negated;
    }
}

/// <summary>One USC band: its rate, its cut-off to date and the pay and USC that fell in it.</summary>
public class IeUscBandLine
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("cutOff")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CutOff { get; set; }

    [JsonPropertyName("pay")]
    public decimal Pay { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    public IeUscBandLine Copy() => (IeUscBandLine)MemberwiseClone();
}

/// <summary>How the pay's PRSI was worked out, week by week where the subclass changes.</summary>
public class IePrsiWorking
{
    [JsonPropertyName("class")]
    public IePrsiClass Class { get; set; }

    [JsonPropertyName("weeks")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<IePrsiWeekLine> Weeks { get; set; } = [];

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    [JsonPropertyName("exempt")]
    public bool Exempt { get; set; }

    [JsonPropertyName("exemptReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IePrsiExemptReason? ExemptReason { get; set; }

    /// <summary>The edition's PRSI rate period the pay date fell in.</summary>
    [JsonPropertyName("ratePeriodId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RatePeriodId { get; set; }

    public IePrsiWorking Negated()
    {
        var negated = (IePrsiWorking)MemberwiseClone();
        negated.Weeks = [.. Weeks.Select(w => w.Negated())];
        negated.Employee = -Employee;
        negated.Employer = -Employer;
        return negated;
    }
}

/// <summary>The PRSI weeks at one subclass, as the payroll submission reports them.</summary>
public class IePrsiWeekLine
{
    /// <summary>The PRSI class and subclass, such as "AX" or "A1".</summary>
    [JsonPropertyName("subclass")]
    public string Subclass { get; set; } = string.Empty;

    [JsonPropertyName("weeks")]
    public int Weeks { get; set; }

    [JsonPropertyName("pay")]
    public decimal Pay { get; set; }

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    /// <summary>The PRSI credit that came off the employee's PRSI.</summary>
    [JsonPropertyName("credit")]
    public decimal Credit { get; set; }

    public IePrsiWeekLine Negated() => new() { Subclass = Subclass, Weeks = -Weeks, Pay = -Pay, Employee = -Employee, Employer = -Employer, Credit = -Credit };
}

/// <summary>One pension's contributions this pay.</summary>
public class IePensionLine
{
    [JsonPropertyName("pensionId")]
    public string PensionId { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public IePensionType Type { get; set; }

    [JsonPropertyName("provider")]
    public string Provider { get; set; } = string.Empty;

    [JsonPropertyName("tracingNumber")]
    public string TracingNumber { get; set; } = string.Empty;

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    /// <summary>The part of the employee's contribution that comes off pay for income tax.</summary>
    [JsonPropertyName("reliefAllowed")]
    public decimal ReliefAllowed { get; set; }

    public IePensionLine Negated()
    {
        var negated = (IePensionLine)MemberwiseClone();
        negated.Employee = -Employee;
        negated.Employer = -Employer;
        negated.ReliefAllowed = -ReliefAllowed;
        return negated;
    }
}

/// <summary>The pay's MyFutureFund contributions, with the fields NAERSA's contribution file takes.</summary>
public class IeMffLine
{
    [JsonPropertyName("aepnNumber")]
    public string AepnNumber { get; set; } = string.Empty;

    [JsonPropertyName("aepnDownloadedAt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? AepnDownloadedAt { get; set; }

    [JsonPropertyName("employeeRate")]
    public decimal EmployeeRate { get; set; }

    [JsonPropertyName("employerRate")]
    public decimal EmployerRate { get; set; }

    /// <summary>The gross pay contributions are taken on, capped at the yearly limit.</summary>
    [JsonPropertyName("gross")]
    public decimal Gross { get; set; }

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }

    [JsonPropertyName("employer")]
    public decimal Employer { get; set; }

    /// <summary>The employee's contribution the pay was too small to cover.</summary>
    [JsonPropertyName("shortfall")]
    public decimal Shortfall { get; set; }

    [JsonPropertyName("exitDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ExitDate { get; set; }

    /// <summary>NAERSA's pay reason, such as INPA for a pay or PAADJ for an adjustment.</summary>
    [JsonPropertyName("reasonCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasonCode { get; set; }

    /// <summary>The tax year of the pay an adjustment corrects.</summary>
    [JsonPropertyName("linkTaxYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LinkTaxYear { get; set; }

    [JsonPropertyName("linkPayrollRunReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LinkPayrollRunReference { get; set; }

    [JsonPropertyName("linkLineItemId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LinkLineItemId { get; set; }

    public IeMffLine Negated()
    {
        var negated = (IeMffLine)MemberwiseClone();
        negated.Gross = -Gross;
        negated.Employee = -Employee;
        negated.Employer = -Employer;
        negated.Shortfall = -Shortfall;
        return negated;
    }
}

/// <summary>One benefit in kind's taxable value this pay.</summary>
public class IeBenefitLine
{
    [JsonPropertyName("kind")]
    public IeBenefitKind Kind { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    public IeBenefitLine Negated() => new() { Kind = Kind, Name = Name, Amount = -Amount };
}

/// <summary>A deduction after tax other than the statutory ones.</summary>
public class IeDeductionLine
{
    [JsonPropertyName("kind")]
    public IeOtherPayKind Kind { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    public IeDeductionLine Negated() => new() { Kind = Kind, Name = Name, Amount = -Amount };
}
