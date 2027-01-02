namespace ArgoBooks.Core.Models.Payroll.Ie.Rates;

/// <summary>One calendar year's edition of Irish payroll rates: income tax, USC, PRSI, MyFutureFund, benefits, pensions, wages, holidays and deadlines.</summary>
public sealed class IePayrollRateTable : IPayrollEdition
{
    /// <summary>The newest file layout this app reads. The rate tool writes it into every edition, and a downloaded or cached edition with a higher number is refused.</summary>
    public const int CurrentFormatVersion = 1;

    /// <summary>Such as IE-2027.</summary>
    [JsonPropertyName("editionId")]
    public string EditionId { get; set; } = string.Empty;

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; } = CurrentFormatVersion;

    [JsonPropertyName("effectiveFrom")]
    public DateTime EffectiveFrom { get; set; }

    [JsonPropertyName("effectiveTo")]
    public DateTime EffectiveTo { get; set; }

    /// <summary>The sources behind the edition as a whole, such as the year's Finance Act; each section lists its own.</summary>
    [JsonPropertyName("sources")]
    public List<IeSource> Sources { get; set; } = [];

    /// <summary>The day the figures were last checked against their sources.</summary>
    [JsonPropertyName("checkedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? CheckedOn { get; set; }

    [JsonPropertyName("incomeTax")]
    public IeIncomeTaxRates IncomeTax { get; set; } = new();

    [JsonPropertyName("usc")]
    public IeUscRates Usc { get; set; } = new();

    [JsonPropertyName("prsi")]
    public IePrsiRates Prsi { get; set; } = new();

    [JsonPropertyName("myFutureFund")]
    public IeMyFutureFundRates MyFutureFund { get; set; } = new();

    [JsonPropertyName("benefits")]
    public IeBenefitRates Benefits { get; set; } = new();

    [JsonPropertyName("pensions")]
    public IePensionRates Pensions { get; set; } = new();

    [JsonPropertyName("wages")]
    public IeWageRates Wages { get; set; } = new();

    /// <summary>The year's public holidays in date order.</summary>
    [JsonPropertyName("holidays")]
    public List<IePublicHoliday> Holidays { get; set; } = [];

    [JsonPropertyName("holidaySources")]
    public List<IeSource> HolidaySources { get; set; } = [];

    [JsonPropertyName("deadlines")]
    public IeDeadlines Deadlines { get; set; } = new();

    /// <summary>True when the date falls on or between the edition's first and last day.</summary>
    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;

    public bool IsPublicHoliday(DateTime date) => Holidays.Any(h => h.Date.Date == date.Date);
}
