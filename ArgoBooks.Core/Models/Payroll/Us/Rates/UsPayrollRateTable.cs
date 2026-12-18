using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

/// <summary>One half-year edition of US payroll rates: federal, every state, deduction rules and local areas.</summary>
public class UsPayrollRateTable
{
    /// <summary>The newest file layout this app reads. The rate tool writes it into every edition, and a downloaded or cached edition with a higher number is refused.</summary>
    public const int CurrentFormatVersion = 1;

    [JsonPropertyName("editionId")]
    public string EditionId { get; set; } = string.Empty;

    [JsonPropertyName("revision")]
    public int Revision { get; set; }

    /// <summary>The file layout the edition was written in; zero for a file written before layouts were numbered.</summary>
    [JsonPropertyName("formatVersion")]
    public int FormatVersion { get; set; }

    [JsonPropertyName("effectiveFrom")]
    public DateTime EffectiveFrom { get; set; }

    [JsonPropertyName("effectiveTo")]
    public DateTime EffectiveTo { get; set; }

    [JsonPropertyName("federal")]
    public UsFederalRates Federal { get; set; } = new();

    [JsonPropertyName("deductions")]
    public UsDeductionRules Deductions { get; set; } = new();

    // Each state holds dated versions, so a mid-edition rate change keeps the earlier pay dates on the old figures.
    [JsonPropertyName("states")]
    public Dictionary<string, List<UsStateRates>> States { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("localAreas")]
    public List<UsLocalAreaRates> LocalAreas { get; set; } = [];

    [JsonPropertyName("collectors")]
    public List<UsCollector> Collectors { get; set; } = [];

    [JsonPropertyName("zips")]
    public Dictionary<string, List<string>> Zips { get; set; } = [];

    /// <summary>For each ZIP, the areas in its list that hold most of its land, so a screen ticks a lone suggestion only when it is one of these.</summary>
    [JsonPropertyName("zipMajority")]
    public Dictionary<string, List<string>> ZipMajority { get; set; } = [];

    [JsonPropertyName("census")]
    public Dictionary<string, List<string>> Census { get; set; } = [];

    /// <summary>The states whose local file repeats the previous edition's areas and rates because it hasn't been regenerated for this one yet.</summary>
    [JsonPropertyName("localCarriedForward")]
    public List<string> LocalCarriedForward { get; set; } = [];

    /// <summary>True when the pay date falls on or between the edition's first and last day.</summary>
    public bool Covers(DateTime date) => date.Date >= EffectiveFrom.Date && date.Date <= EffectiveTo.Date;

    /// <summary>The state's figures in force on the pay date, or null when the edition lacks the state or has nothing dated that early.</summary>
    public UsStateRates? StateFor(string state, DateTime payDate)
    {
        if (string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        List<UsStateRates>? versions = States.TryGetValue(state, out var exact)
            ? exact
            : States.FirstOrDefault(p => string.Equals(p.Key, state, StringComparison.OrdinalIgnoreCase)).Value;

        return versions?
            .Where(v => v.EffectiveFrom == null || v.EffectiveFrom.Value.Date <= payDate.Date)
            .OrderBy(v => v.EffectiveFrom ?? DateTime.MinValue)
            .LastOrDefault();
    }

    /// <summary>The local area with this id, or null when the edition no longer has it.</summary>
    public UsLocalAreaRates? Area(string id) =>
        LocalAreas.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A published source a figure came from.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class UsSource
{
    public UsSource() { }

    public UsSource(string title, string edition, string url)
    {
        Title = title;
        Edition = edition;
        Url = url;
    }

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("edition")]
    public string Edition { get; set; } = string.Empty;

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}
