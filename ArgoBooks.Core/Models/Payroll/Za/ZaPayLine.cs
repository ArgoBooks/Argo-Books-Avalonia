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
}
