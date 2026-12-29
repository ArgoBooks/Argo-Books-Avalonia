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

    // Each state holds dated versions, so a Professional Tax or welfare fund change mid-year keeps the earlier pay dates on the old figures.
    [JsonPropertyName("states")]
    public Dictionary<string, List<IndiaStateRates>> States { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the pay date falls on or between the edition's first and last day.</summary>
    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;

    /// <summary>The state's figures in force on the pay date, or null when the edition lacks the state or has nothing dated that early.</summary>
    public IndiaStateRates? StateFor(string state, DateTime payDate)
    {
        if (string.IsNullOrWhiteSpace(state) || !States.TryGetValue(state.Trim(), out List<IndiaStateRates>? versions))
        {
            return null;
        }

        return versions
            .Where(v => v.EffectiveFrom == null || v.EffectiveFrom.Value.Date <= payDate.Date)
            .OrderBy(v => v.EffectiveFrom ?? DateTime.MinValue)
            .LastOrDefault();
    }
}
