namespace ArgoBooks.Core.Models.Payroll;

/// <summary>One amount a South African, Singapore or Irish pay run line owes a government body, a fund or a pension provider, such as PAYE to SARS, CPF to the CPF Board, PRSI to Revenue or a pension contribution.</summary>
public class PayrollStatutoryLine
{
    [JsonPropertyName("code")] public string Code { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("agencyId")] public string AgencyId { get; set; } = string.Empty;
    [JsonPropertyName("agencyName")] public string AgencyName { get; set; } = string.Empty;
    [JsonPropertyName("employee")] public decimal Employee { get; set; }
    [JsonPropertyName("employer")] public decimal Employer { get; set; }
    [JsonPropertyName("wages")] public decimal Wages { get; set; }

    /// <summary>The same line with every amount negated, for a voided run's reversal.</summary>
    public PayrollStatutoryLine Negated() => new() { Code = Code, Name = Name, AgencyId = AgencyId, AgencyName = AgencyName, Employee = -Employee, Employer = -Employer, Wages = -Wages };
}
