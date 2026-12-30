namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>The employer's Singapore payroll setup, kept on the company information.</summary>
public class SgPayrollSetup
{
    /// <summary>The business's Unique Entity Number, which the IR8A carries.</summary>
    [JsonPropertyName("uen")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Uen { get; set; }

    /// <summary>The CPF Submission Number, the UEN followed by the payment type and a serial, which the CPF submission carries.</summary>
    [JsonPropertyName("cpfSubmissionNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CpfSubmissionNumber { get; set; }
}
