namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>The India-only details of an employee. Null for a Canadian or US employee; an Indian employee's work state is in <see cref="Employee.Province"/>.</summary>
public class IndiaEmployee
{
    /// <summary>The employee's Permanent Account Number, which salary TDS and the quarterly TDS statement need.</summary>
    [JsonPropertyName("pan")]
    public string Pan { get; set; } = string.Empty;

    /// <summary>Some states' Professional Tax and the PF and ESI returns depend on it.</summary>
    [JsonPropertyName("gender")]
    public IndiaGender Gender { get; set; }

    [JsonPropertyName("taxRegime")]
    public IndiaTaxRegime TaxRegime { get; set; } = IndiaTaxRegime.New;
}

/// <summary>Gender as the EPFO and ESIC returns record it.</summary>
public enum IndiaGender
{
    Male,
    Female,
    Transgender,
}

/// <summary>The income tax regime an employee chose for the year. The new regime is the default.</summary>
public enum IndiaTaxRegime
{
    New,
    Old,
}
