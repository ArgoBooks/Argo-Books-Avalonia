using ArgoBooks.Core.Models.Payroll.India.Rates;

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

/// <summary>What payroll setup records about the business for each state's Professional Tax and Labour Welfare Fund, keyed by the state's code.</summary>
public class IndiaStateLevySetup
{
    /// <summary>The business's registration number for each levy, keyed by the levy's code, such as its PTRC under "pt:MH".</summary>
    [JsonPropertyName("registrations")]
    public Dictionary<string, string> Registrations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>States whose Professional Tax the business doesn't take, as payroll setup's switch for the state records.</summary>
    [JsonPropertyName("ptOff")]
    public List<string> ProfessionalTaxOff { get; set; } = [];

    /// <summary>States whose Labour Welfare Fund the business isn't in, such as one below the fund's headcount.</summary>
    [JsonPropertyName("lwfOff")]
    public List<string> WelfareFundOff { get; set; } = [];

    /// <summary>States whose Professional Tax the business chose to pay as the yearly lump sum, such as Punjab's 2,200.</summary>
    [JsonPropertyName("ptLumpSumStates")]
    public List<string> ProfessionalTaxLumpSumStates { get; set; } = [];

    /// <summary>The business's own Professional Tax bands by state, typed in from its local body's assessment order.</summary>
    [JsonPropertyName("ptCustomBands")]
    public Dictionary<string, List<IndiaPtBand>> ProfessionalTaxCustomBands { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The local body or collecting authority by state, for employees without one of their own, such as a Meghalaya district council.</summary>
    [JsonPropertyName("ptLocalBodies")]
    public Dictionary<string, string> ProfessionalTaxLocalBodies { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The welfare fund the business is in by state, for a state with more than one, such as Kerala's shops fund.</summary>
    [JsonPropertyName("lwfFunds")]
    public Dictionary<string, string> WelfareFunds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the business runs, since some welfare funds cover factories, motor transport and the like at any size.</summary>
    [JsonPropertyName("establishmentKind")]
    public IndiaEstablishmentKind EstablishmentKind { get; set; }

    /// <summary>Reads a company file's factory tick as the Factory kind; it always reads false, so nothing writes it back.</summary>
    [JsonPropertyName("factory")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool FactoryTick
    {
        get => false;
        set
        {
            if (value)
            {
                EstablishmentKind = IndiaEstablishmentKind.Factory;
            }
        }
    }

    /// <summary>A micro enterprise, which some welfare funds leave out.</summary>
    [JsonPropertyName("microEnterprise")]
    public bool MicroEnterprise { get; set; }

    /// <summary>What kind of business it is, which decides its own yearly Professional Tax in most states; null until payroll setup asks.</summary>
    [JsonPropertyName("businessKind")]
    public IndiaBusinessKind? BusinessKind { get; set; }

    /// <summary>The business's yearly turnover, or a professional's gross income, which bands its own Professional Tax in some states; null until payroll setup asks.</summary>
    [JsonPropertyName("turnover")]
    public decimal? Turnover { get; set; }
}

/// <summary>What a business runs, for the welfare funds that cover some kinds at any size or from a different headcount.</summary>
public enum IndiaEstablishmentKind
{
    /// <summary>A shop, office or other commercial establishment, which the fund's usual headcount applies to.</summary>
    Shop,

    Factory,
    MotorTransport,
    Tramway,
    Plantation,
    Workshop,

    /// <summary>A registered society or a charitable or other trust carrying on a business.</summary>
    SocietyOrTrust,
}

/// <summary>The kinds of business a state's Schedule charges its own Professional Tax by.</summary>
public enum IndiaBusinessKind
{
    Company,

    /// <summary>A partnership firm or limited liability partnership.</summary>
    Firm,

    /// <summary>A trader registered, or liable to register, for GST or the state's older sales tax.</summary>
    Dealer,

    /// <summary>An employer under the state's Shops and Establishments Act.</summary>
    ShopOrEstablishment,

    Factory,

    /// <summary>Any other person in a profession, trade or calling, charged on gross income.</summary>
    Other,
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

    /// <summary>A member of a central armed police force serving in the state: the Border Security Force, the CRPF or the CISF, as the state names them.</summary>
    CentralArmedPolice,
}
