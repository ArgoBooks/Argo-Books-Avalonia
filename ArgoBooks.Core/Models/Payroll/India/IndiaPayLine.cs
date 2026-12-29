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

    /// <summary>Everything owed to government for the line, the employee's and the employer's.</summary>
    [JsonIgnore]
    public decimal TotalStatutory => Statutory.Sum(s => s.Employee + s.Employer);

    /// <summary>What comes out of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployeeShare => Statutory.Sum(s => s.Employee);

    /// <summary>What the employer pays on top of the employee's pay.</summary>
    [JsonIgnore]
    public decimal EmployerShare => Statutory.Sum(s => s.Employer);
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
}
