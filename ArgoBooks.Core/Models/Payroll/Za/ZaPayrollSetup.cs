namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>The employer's South African payroll setup, kept on the company information.</summary>
public class ZaPayrollSetup
{
    /// <summary>The PAYE reference number starting with 7, which the EMP201 and EMP501 carry.</summary>
    [JsonPropertyName("payeReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PayeReference { get; set; }

    /// <summary>The Skills Development Levy reference number starting with L.</summary>
    [JsonPropertyName("sdlReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SdlReference { get; set; }

    /// <summary>The UIF reference number starting with U.</summary>
    [JsonPropertyName("uifReference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UifReference { get; set; }
}
