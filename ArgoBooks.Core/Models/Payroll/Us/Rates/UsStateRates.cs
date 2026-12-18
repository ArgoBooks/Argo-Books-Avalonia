using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

/// <summary>One state's figures, valid from its effective date until a later version replaces it.</summary>
public class UsStateRates
{
    [JsonPropertyName("state")]
    public string State { get; set; } = string.Empty;

    [JsonPropertyName("effectiveFrom")]
    public DateTime? EffectiveFrom { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("hasIncomeTax")]
    public bool HasIncomeTax { get; set; }

    [JsonPropertyName("usesFederalW4")]
    public bool UsesFederalW4 { get; set; }

    [JsonPropertyName("withholdingAgency")]
    public UsAgencyRef WithholdingAgency { get; set; } = new();

    [JsonPropertyName("unemploymentAgency")]
    public UsAgencyRef UnemploymentAgency { get; set; } = new();

    [JsonPropertyName("newHire")]
    public UsNewHire NewHire { get; set; } = new();

    [JsonPropertyName("deposits")]
    public List<UsDepositOption> Deposits { get; set; } = [];

    [JsonPropertyName("unemployment")]
    public UsUnemploymentRates Unemployment { get; set; } = new();

    [JsonPropertyName("programs")]
    public List<UsProgramRates> Programs { get; set; } = [];

    [JsonPropertyName("reciprocity")]
    public List<string> Reciprocity { get; set; } = [];

    [JsonPropertyName("residentCredit")]
    public bool ResidentCredit { get; set; }

    [JsonPropertyName("deductionTaxability")]
    public Dictionary<string, UsTaxability> DeductionTaxability { get; set; } = [];

    // The state's own withholding formula, whose shape differs per state and is read by that state's calculator through Formula.
    [JsonPropertyName("withholding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Withholding { get; set; }

    [JsonPropertyName("sources")]
    public List<UsSource> Sources { get; set; } = [];

    /// <summary>The withholding formula read as the state's own type.</summary>
    public T Formula<T>() =>
        JsonSerializer.Deserialize<T>(Withholding.GetRawText(), UsRateJson.Options)
        ?? throw new InvalidOperationException($"{State} has no withholding formula.");
}

public class UsAgencyRef
{
    public UsAgencyRef() { }

    public UsAgencyRef(string id, string name)
    {
        Id = id;
        Name = name;
    }

    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

public class UsNewHire
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("days")]
    public int Days { get; set; } = 20;
}

public class UsDepositOption
{
    [JsonPropertyName("frequency")]
    public UsDepositFrequency Frequency { get; set; }

    [JsonPropertyName("due")]
    public UsDueRule Due { get; set; } = new();
}

/// <summary>When a deposit falls due. Rule is one of the names in <see cref="Known"/>.</summary>
public class UsDueRule
{
    public static readonly string[] Known =
    [
        "dayOfNextMonth", "lastDayOfMonthAfterQuarter", "dayOfMonthAfterQuarter",
        "semiweeklyFederal", "daysAfterPayDate", "annual", "semiMonthly",
    ];

    [JsonPropertyName("rule")]
    public string Rule { get; set; } = string.Empty;

    [JsonPropertyName("day")]
    public int? Day { get; set; }

    [JsonPropertyName("month")]
    public int? Month { get; set; }

    [JsonPropertyName("days")]
    public int? Days { get; set; }

    [JsonPropertyName("quarterEndWithReturn")]
    public bool QuarterEndWithReturn { get; set; }
}

public class UsUnemploymentRates
{
    [JsonPropertyName("wageBase")]
    public decimal WageBase { get; set; }

    [JsonPropertyName("newEmployerRate")]
    public decimal NewEmployerRate { get; set; }

    [JsonPropertyName("employeeRate")]
    public decimal EmployeeRate { get; set; }

    [JsonPropertyName("employeeWageBase")]
    public decimal EmployeeWageBase { get; set; }

    [JsonPropertyName("due")]
    public UsDueRule Due { get; set; } = new();
}

/// <summary>A state payroll program such as disability or family leave insurance.</summary>
public class UsProgramRates
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("agency")]
    public UsAgencyRef Agency { get; set; } = new();

    [JsonPropertyName("employeeRate")]
    public decimal EmployeeRate { get; set; }

    [JsonPropertyName("employerRate")]
    public decimal EmployerRate { get; set; }

    [JsonPropertyName("wageBase")]
    public decimal? WageBase { get; set; }

    [JsonPropertyName("weeklyWageCap")]
    public decimal? WeeklyWageCap { get; set; }

    [JsonPropertyName("employeeMaxPerYear")]
    public decimal? EmployeeMaxPerYear { get; set; }

    [JsonPropertyName("employerExemptUnder")]
    public int? EmployerExemptUnder { get; set; }

    // True when the owner enters the employer rate because the state assigns it per employer.
    [JsonPropertyName("ownerTyped")]
    public bool OwnerTyped { get; set; }
}
