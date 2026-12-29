namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>What the employee window records about one employee for their work state's Professional Tax and Labour Welfare Fund.</summary>
public class IndiaStateLevyChoices
{
    /// <summary>True when the employee doesn't pay Professional Tax, for the reason in <see cref="ProfessionalTaxExemptReason"/>.</summary>
    [JsonPropertyName("ptExempt")]
    public bool ProfessionalTaxExempt { get; set; }

    [JsonPropertyName("ptExemptReason")]
    public IndiaPtExemptReason? ProfessionalTaxExemptReason { get; set; }

    /// <summary>The id of the local body whose Professional Tax bands apply, in states where each sets its own; null for the state's default.</summary>
    [JsonPropertyName("ptLocalBody")]
    public string? ProfessionalTaxLocalBody { get; set; }

    /// <summary>True when the employee is outside the Labour Welfare Fund for a reason the rates can't see, such as an apprentice or a part-timer in Tamil Nadu.</summary>
    [JsonPropertyName("lwfExempt")]
    public bool LabourWelfareFundExempt { get; set; }

    /// <summary>Whether the employee manages or supervises, since some states leave managers, or supervisors over a wage, out of the Labour Welfare Fund.</summary>
    [JsonPropertyName("lwfRole")]
    public IndiaLwfRole Role { get; set; }

    /// <summary>The numbers a state's portal needs for the employee, keyed by the levy's code, such as the Samagra ID under "lwf:MP".</summary>
    [JsonPropertyName("stateIds")]
    public Dictionary<string, string> StateIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>An employee's place in the Labour Welfare Fund's manager and supervisor exclusions.</summary>
public enum IndiaLwfRole
{
    Worker,
    Supervisor,
    Manager,
}

/// <summary>Why an employee doesn't pay Professional Tax.</summary>
public enum IndiaPtExemptReason
{
    /// <summary>A disability of 40% or more, with the certificate.</summary>
    Disability,

    ParentOfChildWithDisability,
    ArmedForces,

    /// <summary>Old enough for the state's age exemption, for a state that needs it ticked rather than worked out from the date of birth.</summary>
    SeniorCitizen,

    /// <summary>The employee gave the employer the state's form saying they pay the tax themselves, such as Assam's Form IIB or Sikkim's Form 21.</summary>
    PaysTheTaxThemselves,

    /// <summary>Taken on casually, such as Andhra Pradesh's casual workers, where the state exempts them without a count of days.</summary>
    CasualWorker,

    Other,
}
