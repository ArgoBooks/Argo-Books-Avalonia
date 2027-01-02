namespace ArgoBooks.Core.Models.Payroll.Co;

/// <summary>A Colombian company's payroll setup. Null on the company means every default.</summary>
public class CoPayrollSetup
{
    /// <summary>A company that declares income tax, so ET 114-1 spares it health, SENA and ICBF for staff up to three minimum wages.</summary>
    [JsonPropertyName("exempt1141")]
    public bool Exempt1141 { get; set; } = true;

    /// <summary>The caja de compensación familiar the company is affiliated to.</summary>
    [JsonPropertyName("caja")]
    public string Caja { get; set; } = string.Empty;

    /// <summary>The ARL that insures the company's work risks.</summary>
    [JsonPropertyName("arl")]
    public string Arl { get; set; } = string.Empty;

    /// <summary>The PILA operator the company pays social security through.</summary>
    [JsonPropertyName("pilaOperator")]
    public string PilaOperator { get; set; } = string.Empty;

    /// <summary>Monthly or fortnightly (quincenal) pay.</summary>
    [JsonPropertyName("frequency")]
    public PayFrequency Frequency { get; set; } = PayFrequency.Monthly;

    /// <summary>The day of the month salaries are paid; 0 means the last working day.</summary>
    [JsonPropertyName("payDay")]
    public int PayDay { get; set; }

    /// <summary>The prefix of the company's nómina electrónica numbers, which the company picks itself.</summary>
    [JsonPropertyName("nominaPrefix")]
    public string NominaPrefix { get; set; } = "NE";

    [JsonPropertyName("nextNominaNumber")]
    public int NextNominaNumber { get; set; } = 1;

    [JsonPropertyName("adjustmentPrefix")]
    public string AdjustmentPrefix { get; set; } = "NA";

    [JsonPropertyName("nextAdjustmentNumber")]
    public int NextAdjustmentNumber { get; set; } = 1;

    /// <summary>The day the nómina electrónica is sent each month, at most the tenth.</summary>
    [JsonPropertyName("sendDay")]
    public int SendDay { get; set; } = 3;
}
