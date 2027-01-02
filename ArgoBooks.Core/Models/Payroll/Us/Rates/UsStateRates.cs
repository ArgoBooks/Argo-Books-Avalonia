using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

/// <summary>One state's figures, valid from its effective date until a later version replaces it.</summary>
public class UsStateRates
{
    // The rate tool's check turns this on while it tries each formula, so a misspelt formula field is refused before the file ships.
    private static readonly AsyncLocal<bool> StrictFormulas = new();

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

    /// <summary>True when state income tax is not withheld on cash tips.</summary>
    [JsonPropertyName("cashTipsNotWithheld")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CashTipsNotWithheld { get; set; }

    /// <summary>True when the state's quarterly return asks for tip totals.</summary>
    [JsonPropertyName("quarterlyTipTotals")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool QuarterlyTipTotals { get; set; }

    /// <summary>True when this entry repeats the previous half-year's rules because the state hasn't published new ones yet.</summary>
    [JsonPropertyName("carriedForward")]
    public bool CarriedForward { get; set; }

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

    /// <summary>States where this state's residents work without that state's withholding once they file its exemption certificate; this state withholds instead.</summary>
    [JsonPropertyName("reciprocity")]
    public List<string> Reciprocity { get; set; } = [];

    /// <summary>True when this state wants its residents who work in another state withheld for the part of its tax above the work state's.</summary>
    [JsonPropertyName("residentCredit")]
    public bool ResidentCredit { get; set; }

    /// <summary>This state's changes to which of its taxes each deduction kind lowers, keyed by the kind's name, such as "Traditional401k".</summary>
    [JsonPropertyName("deductionTaxability")]
    public Dictionary<string, UsTaxabilityOverride> DeductionTaxability { get; set; } = [];

    // The state's own withholding formula, whose shape differs per state and is read by that state's calculator through Formula.
    [JsonPropertyName("withholding")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public JsonElement Withholding { get; set; }

    /// <summary>The state's resident income tax on its return for a single filer; null when the state has none or the edition doesn't carry it.</summary>
    [JsonPropertyName("incomeTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public UsStateIncomeTax? IncomeTax { get; set; }

    [JsonPropertyName("sources")]
    public List<UsSource> Sources { get; set; } = [];

    /// <summary>The withholding formula read as the state's own type.</summary>
    public T Formula<T>() =>
        JsonSerializer.Deserialize<T>(Withholding.GetRawText(), StrictFormulas.Value ? UsRateJson.StrictOptions : UsRateJson.Options)
        ?? throw new InvalidOperationException($"{State} has no withholding formula.");

    /// <summary>Runs the work with every formula read strictly, so a field a state's formula type doesn't have throws.</summary>
    public static T ReadingFormulasStrictly<T>(Func<T> work)
    {
        bool before = StrictFormulas.Value;
        StrictFormulas.Value = true;
        try
        {
            return work();
        }
        finally
        {
            StrictFormulas.Value = before;
        }
    }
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

    /// <summary>Tax builds up across a quarter's pay dates until it reaches this amount, and what is still under it at the quarter's end goes with the quarterly return, as New York's $700 rule has it.</summary>
    [JsonPropertyName("minimumDeposit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? MinimumDeposit { get; set; }
}

/// <summary>When a deposit falls due. Rule is one of the names in <see cref="Known"/>.</summary>
public class UsDueRule
{
    public static readonly string[] Known =
    [
        "dayOfNextMonth", "lastDayOfMonthAfterQuarter", "dayOfMonthAfterQuarter",
        "semiweeklyFederal", "daysAfterPayDate", "businessDaysAfterPayDate", "annual", "semiMonthly",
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

    /// <summary>The employee share's wage base: zero charges it on every wage, otherwise it is at most WageBase, since the year's wages under it are read from the unemployment line.</summary>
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

    // True when the program leaves tips out of the wages it charges on.
    [JsonPropertyName("excludesTips")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExcludesTips { get; set; }

    [JsonPropertyName("wageBase")]
    public decimal? WageBase { get; set; }

    [JsonPropertyName("weeklyWageCap")]
    public decimal? WeeklyWageCap { get; set; }

    [JsonPropertyName("employeeMaxPerYear")]
    public decimal? EmployeeMaxPerYear { get; set; }

    [JsonPropertyName("employerExemptUnder")]
    public int? EmployerExemptUnder { get; set; }

    // A company with fewer employees than this owes ReducedRate instead of EmployerRate, as Delaware's 10 to 24 owe parental leave only; null when every size owes the same.
    [JsonPropertyName("reducedRateUnder")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReducedRateUnder { get; set; }

    [JsonPropertyName("reducedRate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? ReducedRate { get; set; }

    // The largest part of the cost, as a fraction, the employer may take from employees' wages when the owner chooses the split in the setup row's ProgramEmployeeShares; null when the split is fixed.
    [JsonPropertyName("employeeMaxShare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? EmployeeMaxShare { get; set; }

    // The part employees pay until the owner chooses one, such as Minnesota's half; null means the employer pays it all.
    [JsonPropertyName("employeeDefaultShare")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? EmployeeDefaultShare { get; set; }

    // True when a private plan sets the employee's share, so the owner types it per pay in the setup row's ProgramAmounts.
    [JsonPropertyName("ownerTyped")]
    public bool OwnerTyped { get; set; }

    // True when the state assigns each employer its own rate, which the owner types into the setup row's ProgramEmployerRates; EmployerRate is used until they do.
    [JsonPropertyName("employerRateByCompany")]
    public bool EmployerRateByCompany { get; set; }

    // True when an employee can be exempt on paper the employer keeps, such as an approved WA Cares exemption, so the employee window offers a box for it.
    [JsonPropertyName("employeeExemption")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EmployeeExemption { get; set; }
}
