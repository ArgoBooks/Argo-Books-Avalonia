namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>The South African figures stored on a pay run line. Null for every other country.</summary>
public class ZaPayLine
{
    /// <summary>PAYE, UIF and SDL, the retirement fund and medical aid amounts, and the negative Employment Tax Incentive line, each with the body or fund it is paid to.</summary>
    [JsonPropertyName("statutory")]
    public List<PayrollStatutoryLine> Statutory { get; set; } = [];

    /// <summary>Everything the line owes SARS and the funds, the employee's and the employer's, less the Employment Tax Incentive.</summary>
    [JsonIgnore]
    public decimal TotalStatutory => Statutory.Sum(s => s.Employee + s.Employer);

    /// <summary>What comes out of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployeeShare => Statutory.Sum(s => s.Employee);

    /// <summary>What the employer pays on top of the employee's pay, less the Employment Tax Incentive.</summary>
    [JsonIgnore]
    public decimal EmployerShare => Statutory.Sum(s => s.Employer);

    /// <summary>What was kept from pay for the business, such as staff loan repayments.</summary>
    [JsonIgnore]
    public decimal TotalRecovered => Recoveries.Sum(r => r.Amount);

    #region Period

    [JsonPropertyName("frequency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PayFrequency Frequency { get; set; }

    /// <summary>12, 26 or 52.</summary>
    [JsonPropertyName("periodsInYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int PeriodsInYear { get; set; }

    /// <summary>The tax year of the pay date, named by the year it ends, such as 2027.</summary>
    [JsonPropertyName("taxYear")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int TaxYear { get; set; }

    /// <summary>Which of this employee's pays in the tax year this is, counting those before Argo Books.</summary>
    [JsonPropertyName("period")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Period { get; set; }

    #endregion

    #region Worked out

    [JsonIgnore]
    public List<ZaPayItem> Items { get; set; } = [];

    [JsonIgnore]
    public List<ZaRecovery> Recoveries { get; set; } = [];

    [JsonIgnore]
    public ZaTaxWorking Tax { get; set; } = new();

    /// <summary>Remuneration for UIF before the month's ceiling.</summary>
    [JsonPropertyName("uifBase")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UifBase { get; set; }

    /// <summary>Remuneration for UIF after the month's ceiling, less what earlier lines in the month already used.</summary>
    [JsonPropertyName("uifCapped")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal UifCapped { get; set; }

    [JsonPropertyName("sdlBase")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal SdlBase { get; set; }

    /// <summary>Ordinary hours paid this period, which the Employment Tax Incentive and the UIF declaration count.</summary>
    [JsonPropertyName("ordinaryHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal OrdinaryHours { get; set; }

    [JsonPropertyName("overtimeHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal OvertimeHours { get; set; }

    [JsonPropertyName("sundayHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal SundayHours { get; set; }

    [JsonPropertyName("holidayHours")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal HolidayHours { get; set; }

    /// <summary>Days of annual leave taken.</summary>
    [JsonPropertyName("leaveTaken")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeaveTaken { get; set; }

    /// <summary>Days of annual leave this pay builds.</summary>
    [JsonPropertyName("leaveBuilt")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeaveBuilt { get; set; }

    /// <summary>Days of unused annual leave paid out on leaving.</summary>
    [JsonPropertyName("leavePaidOut")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal LeavePaidOut { get; set; }

    /// <summary>What this pay adds to the earnings on the COIDA Return of Earnings.</summary>
    [JsonPropertyName("coidaEarnings")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal CoidaEarnings { get; set; }

    [JsonPropertyName("severance")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZaSeverance? Severance { get; set; }

    /// <summary>The ordinary hourly pay was under the employee's minimum wage, which cancels their Employment Tax Incentive for the month.</summary>
    [JsonPropertyName("belowMinimumWage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BelowMinimumWage { get; set; }

    #endregion

    /// <summary>What was typed on step 2 of the pay run, which the line is worked out again from.</summary>
    [JsonIgnore]
    public ZaPayEntries Entries { get; set; } = new();

    #region File

    // Each part left as a new line starts stays out of the file, so only what a pay actually has is saved.
    [JsonInclude]
    [JsonPropertyName("items")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private List<ZaPayItem>? ItemsJson { get => Items.Count == 0 ? null : Items; set => Items = value ?? []; }

    [JsonInclude]
    [JsonPropertyName("recoveries")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private List<ZaRecovery>? RecoveriesJson { get => Recoveries.Count == 0 ? null : Recoveries; set => Recoveries = value ?? []; }

    [JsonInclude]
    [JsonPropertyName("tax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaTaxWorking? TaxJson { get => Tax == new ZaTaxWorking() ? null : Tax; set => Tax = value ?? new(); }

    [JsonInclude]
    [JsonPropertyName("entries")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private ZaPayEntries? EntriesJson { get => Entries.IsEmpty ? null : Entries; set => Entries = value ?? new(); }

    #endregion
}
