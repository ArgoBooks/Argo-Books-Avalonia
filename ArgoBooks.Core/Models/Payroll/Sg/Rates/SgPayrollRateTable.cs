namespace ArgoBooks.Core.Models.Payroll.Sg.Rates;

/// <summary>One calendar year's edition of Singapore payroll rates: CPF, the funds, SDL, the Employment Act's limits, the holidays and the IR8A and IR21 rules.</summary>
public sealed class SgPayrollRateTable : IPayrollEdition
{
    /// <summary>The newest file layout this app reads. The rate tool writes it into every edition, and a downloaded or cached edition with a higher number is refused.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>Such as SG-2026.</summary>
    [JsonPropertyName("editionId")]
    public string EditionId { get; set; } = string.Empty;

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; } = 1;

    [JsonPropertyName("effectiveFrom")]
    public DateTime EffectiveFrom { get; set; }

    [JsonPropertyName("effectiveTo")]
    public DateTime EffectiveTo { get; set; }

    /// <summary>Where the edition's figures come from.</summary>
    [JsonPropertyName("sources")]
    public List<string> Sources { get; set; } = [];

    /// <summary>The day the figures were last checked against their sources.</summary>
    [JsonPropertyName("checkedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CheckedOn { get; set; }

    [JsonPropertyName("cpf")]
    public SgCpfRates Cpf { get; set; } = new();

    [JsonPropertyName("funds")]
    public SgFundRates Funds { get; set; } = new();

    [JsonPropertyName("sdl")]
    public SgSdlRates Sdl { get; set; } = new();

    [JsonPropertyName("employmentAct")]
    public SgEmploymentActRates EmploymentAct { get; set; } = new();

    /// <summary>The year's public holidays as MOM dates them.</summary>
    [JsonPropertyName("holidays")]
    public List<SgPublicHoliday> Holidays { get; set; } = [];

    [JsonPropertyName("ir8a")]
    public SgIr8aRules Ir8a { get; set; } = new();

    [JsonPropertyName("ir21")]
    public SgIr21Rules Ir21 { get; set; } = new();

    /// <summary>True when the date falls on or between the edition's first and last day.</summary>
    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;
}
