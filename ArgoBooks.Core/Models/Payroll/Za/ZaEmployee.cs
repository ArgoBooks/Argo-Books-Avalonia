namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>The South Africa-only details of an employee. Null for every other country.</summary>
public class ZaEmployee
{
    /// <summary>The 13-digit South African identity number, which the IRP5 and the UIF declaration carry.</summary>
    [JsonPropertyName("idNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdNumber { get; set; }

    /// <summary>The passport number of an employee who has no South African identity number.</summary>
    [JsonPropertyName("passportNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PassportNumber { get; set; }

    /// <summary>The employee's SARS income tax reference number.</summary>
    [JsonPropertyName("incomeTaxNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IncomeTaxNumber { get; set; }

    /// <summary>The account the employee is paid into.</summary>
    [JsonPropertyName("bankAccountNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankAccountNumber { get; set; }
}
