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
}
