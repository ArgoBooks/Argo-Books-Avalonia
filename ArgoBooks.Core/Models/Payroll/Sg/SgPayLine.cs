namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>The Singapore figures stored on a pay run line. Null for every other country.</summary>
public class SgPayLine
{
    /// <summary>CPF, SDL and the self-help group funds, each with the body it is paid to.</summary>
    [JsonPropertyName("statutory")]
    public List<PayrollStatutoryLine> Statutory { get; set; } = [];

    /// <summary>Everything owed to government for the line, the employee's and the employer's.</summary>
    [JsonIgnore]
    public decimal TotalStatutory => Statutory.Sum(s => s.Employee + s.Employer);

    /// <summary>What comes out of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployeeShare => Statutory.Sum(s => s.Employee);

    /// <summary>What the employer pays on top of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployerShare => Statutory.Sum(s => s.Employer);

    /// <summary>Days worked in an incomplete month; null for the whole month.</summary>
    [JsonPropertyName("daysWorked")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? DaysWorked { get; set; }

    /// <summary>Hours worked by an hourly employee.</summary>
    [JsonPropertyName("hours")]
    public decimal Hours { get; set; }

    [JsonPropertyName("overtimeHours")]
    public decimal OvertimeHours { get; set; }

    [JsonPropertyName("restDays")]
    public SgRestDays RestDays { get; set; } = new();

    [JsonPropertyName("holidaysWorked")]
    public decimal HolidaysWorked { get; set; }

    [JsonPropertyName("leaveNotTakenDays")]
    public decimal LeaveNotTakenDays { get; set; }

    /// <summary>One-off amounts entered for the month, such as a bonus or commission.</summary>
    [JsonPropertyName("oneOffs")]
    public List<SgEarning> OneOffs { get; set; } = [];

    [JsonPropertyName("deductions")]
    public List<SgDeduction> Deductions { get; set; } = [];

    /// <summary>The pay is kept back until IRAS gives tax clearance for a foreign employee who is leaving.</summary>
    [JsonPropertyName("heldForTaxClearance")]
    public bool HeldForTaxClearance { get; set; }

    /// <summary>The first day of the month the pay is for, which CPF counts it toward.</summary>
    [JsonPropertyName("wageMonth")]
    public DateTime WageMonth { get; set; }

    [JsonPropertyName("workingDays")]
    public decimal WorkingDays { get; set; }

    /// <summary>The hourly basic rate overtime is worked out on.</summary>
    [JsonPropertyName("hourlyBasic")]
    public decimal HourlyBasic { get; set; }

    /// <summary>The daily basic rate rest day and holiday work is paid at.</summary>
    [JsonPropertyName("dailyBasic")]
    public decimal DailyBasic { get; set; }

    /// <summary>The daily gross rate leave not taken is paid at.</summary>
    [JsonPropertyName("dailyGross")]
    public decimal DailyGross { get; set; }

    /// <summary>Every amount the month pays, one per pay item.</summary>
    [JsonPropertyName("earnings")]
    public List<SgEarning> Earnings { get; set; } = [];

    /// <summary>The month's ordinary wages, before the OW ceiling.</summary>
    [JsonPropertyName("ow")]
    public decimal Ow { get; set; }

    /// <summary>The month's additional wages, before the AW ceiling.</summary>
    [JsonPropertyName("aw")]
    public decimal Aw { get; set; }

    [JsonPropertyName("owSubject")]
    public decimal OwSubject { get; set; }

    [JsonPropertyName("awSubject")]
    public decimal AwSubject { get; set; }

    /// <summary>The CPF table, "1" to "5"; null for someone without CPF.</summary>
    [JsonPropertyName("cpfTable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CpfTable { get; set; }

    /// <summary>The age band's label, such as "Above 60 to 65"; null for someone without CPF.</summary>
    [JsonPropertyName("cpfBand")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CpfBand { get; set; }

    /// <summary>This month's own CPF, both shares, without any AW ceiling top-up.</summary>
    [JsonPropertyName("cpfTotal")]
    public decimal CpfTotal { get; set; }

    [JsonPropertyName("cpfEmployee")]
    public decimal CpfEmployee { get; set; }

    [JsonIgnore]
    public decimal CpfEmployer => CpfTotal - CpfEmployee;

    /// <summary>CPF owed on earlier months once the year's AW ceiling is worked out again, paid with this month's.</summary>
    [JsonPropertyName("awTopUp")]
    public List<SgAwTopUpMonth> AwTopUp { get; set; } = [];

    /// <summary>CPF paid above the year's AW ceiling, for the employer to claim back.</summary>
    [JsonPropertyName("excessCpf")]
    public decimal ExcessCpf { get; set; }

    /// <summary>The Mendaki part of the line's MBMF, which the IR8A counts as a donation.</summary>
    [JsonPropertyName("mbmfMendaki")]
    public decimal MbmfMendaki { get; set; }
}

/// <summary>Rest days worked, split by who asked for the work and whether it was more than half a day, which sets the pay.</summary>
public sealed class SgRestDays
{
    [JsonPropertyName("employerFull")]
    public decimal EmployerFull { get; set; }

    [JsonPropertyName("employerHalf")]
    public decimal EmployerHalf { get; set; }

    [JsonPropertyName("employeeFull")]
    public decimal EmployeeFull { get; set; }

    [JsonPropertyName("employeeHalf")]
    public decimal EmployeeHalf { get; set; }
}

/// <summary>One amount paid on a line under a pay item, with the item's CPF and IR8A treatment kept as they were on the day.</summary>
public sealed class SgEarning
{
    [JsonPropertyName("itemId")]
    public string ItemId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("role")]
    public SgItemRole Role { get; set; }

    [JsonPropertyName("cpf")]
    public SgCpfWage Cpf { get; set; }

    [JsonPropertyName("ir8aBox")]
    public SgIr8aBox Ir8aBox { get; set; }

    /// <summary>The hours or days it is paid for; zero for a monthly or one-off amount.</summary>
    [JsonPropertyName("quantity")]
    public decimal Quantity { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>An amount kept from pay, of a kind the Employment Act allows.</summary>
public sealed class SgDeduction
{
    [JsonPropertyName("kind")]
    public SgDeductionKind Kind { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}

/// <summary>The CPF still owed on an earlier month's additional wages, both shares, once the year's AW ceiling is known.</summary>
public sealed class SgAwTopUpMonth
{
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    [JsonPropertyName("total")]
    public decimal Total { get; set; }

    [JsonPropertyName("employee")]
    public decimal Employee { get; set; }
}
