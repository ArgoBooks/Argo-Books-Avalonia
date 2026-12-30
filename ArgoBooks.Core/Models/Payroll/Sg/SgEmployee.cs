namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>The Singapore-only details of an employee. Null for every other country.</summary>
public class SgEmployee
{
    /// <summary>The NRIC or FIN, which the CPF submission and the IR8A identify the employee by.</summary>
    [JsonPropertyName("idNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IdNumber { get; set; }

    /// <summary>The account the employee is paid into.</summary>
    [JsonPropertyName("bankAccountNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankAccountNumber { get; set; }
}
