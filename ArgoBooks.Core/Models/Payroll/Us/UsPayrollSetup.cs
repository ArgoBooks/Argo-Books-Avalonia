namespace ArgoBooks.Core.Models.Payroll.Us;

public enum UsIrsDepositSchedule
{
    Monthly,
    Semiweekly,
}

public enum UsDepositFrequency
{
    Semiweekly,
    Monthly,
    Quarterly,
    Annually,
    Weekly,
    SemiMonthly,

    /// <summary>A second monthly schedule due earlier in the next month for larger depositors, such as Indiana's 20th above $1,000 a month.</summary>
    MonthlyEarly,
}

/// <summary>The kind of employer the W-3 and the SSA's files report, with the letter Publication 42-007 gives each.</summary>
public enum UsKindOfEmployer
{
    /// <summary>N: none of the others apply, as for an ordinary business.</summary>
    None,

    /// <summary>T: a tax-exempt 501(c) organization that is not a government.</summary>
    TaxExempt,

    /// <summary>S: a state or local government or one of its agencies.</summary>
    StateOrLocalGovernment,

    /// <summary>Y: a state or local government the IRS has also found tax-exempt under 501(c)(3).</summary>
    TaxExemptStateOrLocalGovernment,

    /// <summary>F: the federal government or one of its agencies.</summary>
    FederalGovernment,
}

/// <summary>The employer's US payroll accounts, kept on the company information.</summary>
public class UsPayrollSetup
{
    [JsonPropertyName("irsDepositSchedule")]
    public UsIrsDepositSchedule IrsDepositSchedule { get; set; } = UsIrsDepositSchedule.Monthly;

    [JsonPropertyName("filesForm944")]
    public bool FilesForm944 { get; set; }

    [JsonPropertyName("kindOfEmployer")]
    public UsKindOfEmployer KindOfEmployer { get; set; } = UsKindOfEmployer.None;

    [JsonPropertyName("states")]
    public List<UsStateAccount> States { get; set; } = [];

    [JsonPropertyName("localAccounts")]
    public List<UsLocalAccount> LocalAccounts { get; set; } = [];

    /// <summary>The eight-character Business Services Online user ID of whoever uploads the W-2 file to the SSA.</summary>
    [JsonPropertyName("bsoUserId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BsoUserId { get; set; }
}

/// <summary>The employer's withholding and unemployment accounts in one state.</summary>
public class UsStateAccount
{
    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    [JsonPropertyName("withholdingAccountNumber")]
    public string WithholdingAccountNumber { get; set; } = string.Empty;

    [JsonPropertyName("unemploymentAccountNumber")]
    public string UnemploymentAccountNumber { get; set; } = string.Empty;

    [JsonPropertyName("unemploymentRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UnemploymentRate { get; set; }

    [JsonPropertyName("depositFrequency")]
    public UsDepositFrequency DepositFrequency { get; set; } = UsDepositFrequency.Monthly;

    /// <summary>The employee's amount each pay for a program whose share a private plan sets, by program code.</summary>
    [JsonPropertyName("programAmounts")]
    public Dictionary<string, decimal> ProgramAmounts { get; set; } = [];

    /// <summary>The employer rate the state assigned this company, as a fraction, for each program whose rate varies by employer, by program code.</summary>
    [JsonPropertyName("programEmployerRates")]
    public Dictionary<string, decimal> ProgramEmployerRates { get; set; } = [];

    /// <summary>The part of a program's cost the employer takes from each employee's wages, as a fraction of that cost, for programs where the owner chooses the split, by program code.</summary>
    [JsonPropertyName("programEmployeeShares")]
    public Dictionary<string, decimal> ProgramEmployeeShares { get; set; } = [];
}

/// <summary>The employer's account with a local tax collector.</summary>
public class UsLocalAccount
{
    [JsonPropertyName("collectorId")]
    public string CollectorId { get; set; } = string.Empty;

    [JsonPropertyName("collectorName")]
    public string CollectorName { get; set; } = string.Empty;

    [JsonPropertyName("accountNumber")]
    public string AccountNumber { get; set; } = string.Empty;
}
