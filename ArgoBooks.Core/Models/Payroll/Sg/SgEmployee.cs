namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>The Singapore-only details of an employee. Null for every other country.</summary>
public class SgEmployee
{
    /// <summary>The NRIC, FIN, Malaysian IC or passport number, which the CPF submission and the IR8A identify the employee by.</summary>
    [JsonPropertyName("idNumber")]
    public string IdNumber { get; set; } = string.Empty;

    [JsonPropertyName("idType")]
    public SgIdType IdType { get; set; }

    /// <summary>The account the employee is paid into.</summary>
    [JsonPropertyName("bankAccountNumber")]
    public string BankAccountNumber { get; set; } = string.Empty;

    /// <summary>A bank name from the edition's IR8A bank list, which the IR8A's bank box takes.</summary>
    [JsonPropertyName("bankName")]
    public string BankName { get; set; } = string.Empty;

    [JsonPropertyName("citizenship")]
    public SgCitizenship Citizenship { get; set; }

    /// <summary>The day permanent residence was granted, which decides a permanent resident's CPF table; null for anyone else.</summary>
    [JsonPropertyName("prSince")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PrSince { get; set; }

    [JsonPropertyName("prRates")]
    public SgPrRates PrRates { get; set; }

    [JsonPropertyName("pass")]
    public SgPass Pass { get; set; }

    /// <summary>The CPF age band goes by it; null when not entered, which blocks Approve for someone with CPF.</summary>
    [JsonPropertyName("dateOfBirth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DateOfBirth { get; set; }

    [JsonPropertyName("sex")]
    public SgSex Sex { get; set; }

    [JsonPropertyName("race")]
    public SgRace Race { get; set; }

    /// <summary>A Muslim pays MBMF, a foreigner too, besides the race's own fund.</summary>
    [JsonPropertyName("muslim")]
    public bool Muslim { get; set; }

    /// <summary>The employee's choice for each fund that isn't taken from the table; a fund with no entry here is.</summary>
    [JsonPropertyName("funds")]
    public List<SgFundChoice> Funds { get; set; } = [];

    [JsonPropertyName("jobTitle")]
    public string JobTitle { get; set; } = string.Empty;

    /// <summary>Mainly manual work, which raises the Employment Act's Part 4 salary limit.</summary>
    [JsonPropertyName("workman")]
    public bool Workman { get; set; }

    /// <summary>Part 4 of the Employment Act never covers a manager or executive.</summary>
    [JsonPropertyName("managerOrExecutive")]
    public bool ManagerOrExecutive { get; set; }

    [JsonPropertyName("workWeek")]
    public SgWorkWeek WorkWeek { get; set; }

    [JsonPropertyName("restDay")]
    public DayOfWeek RestDay { get; set; } = DayOfWeek.Sunday;

    /// <summary>Each salary the employee has had, by the date it starts.</summary>
    [JsonPropertyName("salaries")]
    public List<SgSalary> Salaries { get; set; } = [];

    [JsonPropertyName("email")]
    public string Email { get; set; } = string.Empty;

    [JsonPropertyName("mobile")]
    public string Mobile { get; set; } = string.Empty;

    [JsonPropertyName("unusedLeaveDays")]
    public decimal UnusedLeaveDays { get; set; }

    /// <summary>Months paid before Argo Books this year, which the AW ceiling, year-to-date figures and the IR8A count.</summary>
    [JsonPropertyName("earlierMonths")]
    public List<SgEarlierMonth> EarlierMonths { get; set; } = [];

    /// <summary>The IR8A amounts of the months paid before Argo Books, one entry per year.</summary>
    [JsonPropertyName("earlierIr8a")]
    public List<SgEarlierIr8a> EarlierIr8a { get; set; } = [];

    /// <summary>Benefits in kind for Appendix 8A, one entry per year.</summary>
    [JsonPropertyName("benefits")]
    public List<SgYearBenefits> Benefits { get; set; } = [];

    /// <summary>The notice, last day and tax clearance of someone leaving; null for anyone staying.</summary>
    [JsonPropertyName("leaving")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SgLeaving? Leaving { get; set; }
}
