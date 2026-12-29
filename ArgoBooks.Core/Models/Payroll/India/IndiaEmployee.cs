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

    /// <summary>Each salary the employee has had, by the date it starts.</summary>
    [JsonPropertyName("salaries")]
    public List<IndiaSalary> Salaries { get; set; } = [];

    [JsonPropertyName("pfMember")]
    public bool PfMember { get; set; }

    /// <summary>The Universal Account Number the EPFO knows the member by.</summary>
    [JsonPropertyName("uan")]
    public string Uan { get; set; } = string.Empty;

    /// <summary>Pension contributions stop when the employee turns 58, so the engine needs it; null when not entered.</summary>
    [JsonPropertyName("dateOfBirth")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DateOfBirth { get; set; }

    /// <summary>In the Employees' Pension Scheme. Someone whose wages were over the ceiling when they joined is not.</summary>
    [JsonPropertyName("inPensionScheme")]
    public bool InPensionScheme { get; set; }

    [JsonPropertyName("pfWageBasis")]
    public IndiaPfWageBasis PfWageBasis { get; set; } = IndiaPfWageBasis.CodeWagesUpToCeiling;

    /// <summary>Extra PF the employee chooses to pay, as a percentage of PF wages, which the employer does not match.</summary>
    [JsonPropertyName("voluntaryPfPercent")]
    public decimal VoluntaryPfPercent { get; set; }

    /// <summary>The ESI insurance number, 10 digits.</summary>
    [JsonPropertyName("esiNumber")]
    public string EsiNumber { get; set; } = string.Empty;

    /// <summary>A person with a disability, whose ESI wage limit is higher.</summary>
    [JsonPropertyName("hasDisability")]
    public bool HasDisability { get; set; }

    /// <summary>The salary in force on the day, or the first salary for a day before any starts; null when there is none.</summary>
    public IndiaSalary? SalaryOn(DateTime day) =>
        Salaries.Where(s => s.From.Date <= day.Date).MaxBy(s => s.From) ?? Salaries.MinBy(s => s.From);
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
