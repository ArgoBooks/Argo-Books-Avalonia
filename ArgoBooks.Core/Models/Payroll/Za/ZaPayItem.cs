namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>One amount on a pay line, with the certificate code it is reported under.</summary>
public class ZaPayItem
{
    /// <summary>The IRP5 source code, such as "3601" for salary.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public ZaPayItemKind Kind { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("hours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Hours { get; set; }

    /// <summary>The rate an hour the amount was worked out at, which the payslip prints.</summary>
    [JsonPropertyName("rate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Rate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The part of the amount that counts as remuneration for PAYE, such as 80% of a travel allowance.</summary>
    [JsonPropertyName("taxable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Taxable { get; set; }

    /// <summary>Paid in cash with the pay; fringe benefits and kilometre pay are reported on the certificate but are not part of gross pay.</summary>
    [JsonPropertyName("inGross")]
    public bool InGross { get; set; } = true;

    /// <summary>The number of periods the amount is for; more than one spreads its tax over them, and 0 or 1 means this period alone.</summary>
    [JsonPropertyName("coversPeriods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CoversPeriods { get; set; }
}

/// <summary>An amount taken from pay that stays with the business, such as a staff loan repayment; it lowers net pay and makes no record of its own.</summary>
public class ZaRecovery
{
    public const string LoanCode = "loan";

    public const string AdvanceCode = "advance";

    public const string OtherCode = "other";

    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>The <see cref="ZaStaffLoan.Id"/> a loan repayment goes against.</summary>
    [JsonPropertyName("loanId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LoanId { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>Severance pay on retrenchment, taxed as SARS's directive says, because Argo Books never works out severance tax itself.</summary>
public class ZaSeverance
{
    [JsonPropertyName("directiveNumber")]
    public string DirectiveNumber { get; set; } = string.Empty;

    /// <summary>The date SARS issued the directive, certificate code 3231.</summary>
    [JsonPropertyName("directiveIssuedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DirectiveIssuedOn { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The tax the directive sets, reported under code 4115.</summary>
    [JsonPropertyName("tax")]
    public decimal Tax { get; set; }
}

/// <summary>What was typed for an employee on step 2 of a pay run, kept on a draft line so a reopened draft still has it.</summary>
public class ZaPayEntries
{
    [JsonPropertyName("daysWithoutPay")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal DaysWithoutPay { get; set; }

    /// <summary>Hours an hourly employee worked; a salaried employee's come from their usual week.</summary>
    [JsonPropertyName("ordinaryHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal OrdinaryHours { get; set; }

    [JsonPropertyName("overtimeHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal OvertimeHours { get; set; }

    [JsonPropertyName("sundayHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal SundayHours { get; set; }

    /// <summary>Hours worked on public holidays.</summary>
    [JsonPropertyName("holidayHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal HolidayHours { get; set; }

    /// <summary>Days of annual leave taken in the period.</summary>
    [JsonPropertyName("leaveDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeaveDays { get; set; }

    [JsonPropertyName("oneOffs")]
    public List<ZaOneOff> OneOffs { get; set; } = [];

    /// <summary>A casual worker who worked at least 5 hours a day for under the casual daily limit, which takes their tax to nothing.</summary>
    [JsonPropertyName("casualExempt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CasualExempt { get; set; }

    /// <summary>Days of unused annual leave paid out on a final pay.</summary>
    [JsonPropertyName("leavePayoutDays")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeavePayoutDays { get; set; }

    /// <summary>A final pay takes the rest of every staff loan, never more than the net pay.</summary>
    [JsonPropertyName("recoverLoan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RecoverLoan { get; set; }

    [JsonPropertyName("severance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaSeverance? Severance { get; set; }

    /// <summary>Nothing was typed, so the pay line leaves the entries out of the file.</summary>
    [JsonIgnore]
    public bool IsEmpty =>
        DaysWithoutPay == 0 && OrdinaryHours == 0 && OvertimeHours == 0 && SundayHours == 0 && HolidayHours == 0 && LeaveDays == 0
        && OneOffs.Count == 0 && !CasualExempt && LeavePayoutDays == 0 && !RecoverLoan && Severance == null;
}

/// <summary>A one-off amount typed on a pay run, such as a bonus or commission.</summary>
public class ZaOneOff
{
    [JsonPropertyName("kind")]
    public ZaOneOffKind Kind { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The number of periods the amount is for; more than one spreads its tax over them, and 0 or 1 means this period alone.</summary>
    [JsonPropertyName("coversPeriods")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CoversPeriods { get; set; }
}
