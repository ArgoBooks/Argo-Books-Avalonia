namespace ArgoBooks.Core.Models.Payroll.India.Rates;

/// <summary>One tax year's edition of Indian payroll rates, 1 April to 31 March: income tax, PF, ESI and each state's Professional Tax and Labour Welfare Fund.</summary>
public class IndiaPayrollRateTable
{
    /// <summary>The newest file layout this app reads. The rate tool writes it into every edition, and a downloaded or cached edition with a higher number is refused.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>Such as IN-2026-27.</summary>
    [JsonPropertyName("editionId")]
    public string EditionId { get; set; } = string.Empty;

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; }

    [JsonPropertyName("effectiveFrom")]
    public DateTime EffectiveFrom { get; set; }

    [JsonPropertyName("effectiveTo")]
    public DateTime EffectiveTo { get; set; }

    [JsonPropertyName("incomeTax")]
    public IndiaIncomeTaxRates IncomeTax { get; set; } = new();

    [JsonPropertyName("providentFund")]
    public IndiaProvidentFundRates ProvidentFund { get; set; } = new();

    [JsonPropertyName("esi")]
    public IndiaEsiRates Esi { get; set; } = new();

    /// <summary>The Labour Codes' half-of-pay limit and overtime rate.</summary>
    [JsonPropertyName("wages")]
    public IndiaWageRules Wages { get; set; } = new();

    /// <summary>Statutory bonus, gratuity and the final pay of someone who leaves.</summary>
    [JsonPropertyName("leaving")]
    public IndiaLeavingRules Leaving { get; set; } = new();

    /// <summary>Each state's Professional Tax as dated versions, keyed by the state's code; a state missing here has none.</summary>
    [JsonPropertyName("professionalTax")]
    public Dictionary<string, List<IndiaProfessionalTaxRates>> ProfessionalTax { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each state's Labour Welfare Fund as dated versions, keyed by the state's code; a state missing here has none.</summary>
    [JsonPropertyName("labourWelfareFund")]
    public Dictionary<string, List<IndiaLabourWelfareFundRates>> LabourWelfareFund { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the pay date falls on or between the edition's first and last day.</summary>
    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;

    /// <summary>The state's Professional Tax in force for a wage period ending on the date, or null when the edition has none for the state.</summary>
    public IndiaProfessionalTaxRates? ProfessionalTaxFor(string state, DateTime wageDate) => InForce(ProfessionalTax, state, wageDate);

    /// <summary>
    /// The state's Labour Welfare Fund in force for a wage period ending on the date, from the business's fund where the state has more than one,
    /// or null when the edition has none for the state.
    /// </summary>
    /// <param name="fund">The fund payroll setup chose for the state; blank or unknown gives the first in the file.</param>
    public IndiaLabourWelfareFundRates? LabourWelfareFundFor(string state, DateTime wageDate, string? fund = null)
    {
        List<string> funds = LabourWelfareFundsOf(state);
        string chosen = funds.FirstOrDefault(f => string.Equals(f, fund, StringComparison.OrdinalIgnoreCase)) ?? funds.FirstOrDefault() ?? string.Empty;
        return InForce(LabourWelfareFund, state, wageDate, v => string.Equals(v.Fund, chosen, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The ids of the state's welfare funds in file order, a single blank one for a state with one fund.</summary>
    public List<string> LabourWelfareFundsOf(string state) =>
        !string.IsNullOrWhiteSpace(state) && LabourWelfareFund.TryGetValue(state.Trim(), out List<IndiaLabourWelfareFundRates>? versions)
            ? versions.Select(v => v.Fund).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    private static T? InForce<T>(Dictionary<string, List<T>> levy, string state, DateTime wageDate, Func<T, bool>? matches = null) where T : IndiaStateRates
    {
        if (string.IsNullOrWhiteSpace(state) || !levy.TryGetValue(state.Trim(), out List<T>? versions))
        {
            return null;
        }

        return versions
            .Where(v => (matches == null || matches(v)) && !v.Pending && (v.EffectiveFrom == null || v.EffectiveFrom.Value.Date <= wageDate.Date))
            .OrderBy(v => v.EffectiveFrom ?? DateTime.MinValue)
            .LastOrDefault();
    }
}
