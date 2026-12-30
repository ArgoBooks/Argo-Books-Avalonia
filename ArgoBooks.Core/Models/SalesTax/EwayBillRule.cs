using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>When moving goods needs an e-way bill and how long one stays valid, as India's rule 138 sets them.</summary>
public class EwayBillRule
{
    /// <summary>The consignment value, tax included, above which goods need an e-way bill.</summary>
    [JsonPropertyName("limit")]
    public decimal Limit { get; set; }

    /// <summary>The distance an e-way bill covers for each day it is valid.</summary>
    [JsonPropertyName("kmPerDay")]
    public int KmPerDay { get; set; }

    /// <summary>The distance a day for over-dimensional cargo.</summary>
    [JsonPropertyName("overDimensionalKmPerDay")]
    public int OverDimensionalKmPerDay { get; set; }

    /// <summary>Within this distance inside one state, the vehicle details may be left out.</summary>
    [JsonPropertyName("vehicleOptionalKm")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? VehicleOptionalKm { get; set; }

    /// <summary>True once the national figures are confirmed on an official page.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    /// <summary>States that set their own limit for goods moving inside the state.</summary>
    [JsonPropertyName("withinState")]
    public List<EwayBillStateLimit> WithinState { get; set; } = [];

    /// <summary>The limit for a movement, which inside one state is that state's own when it set one.</summary>
    public EwayBillStateLimit LimitFor(bool withinState, string? region) =>
        (withinState ? WithinState.FirstOrDefault(s => string.Equals(s.Region, region, StringComparison.OrdinalIgnoreCase)) : null)
        ?? new EwayBillStateLimit { Region = region ?? string.Empty, Limit = Limit, Checked = Checked };

    /// <summary>Whether goods worth <paramref name="valueWithTax"/> need an e-way bill.</summary>
    public bool Needed(decimal valueWithTax, bool withinState, string? region) => valueWithTax > LimitFor(withinState, region).Limit;

    /// <summary>The last day an e-way bill made on <paramref name="generated"/> is valid: one day for each stretch of the distance a day, counted from the day after.</summary>
    public DateTime ValidUntil(DateTime generated, int km, bool overDimensional = false)
    {
        int perDay = overDimensional ? OverDimensionalKmPerDay : KmPerDay;
        int days = Math.Max(1, (int)Math.Ceiling(Math.Max(km, 0) / (double)perDay));
        return generated.Date.AddDays(days);
    }
}

/// <summary>A state's own e-way bill limit for goods moving inside it.</summary>
public class EwayBillStateLimit
{
    [JsonPropertyName("region")]
    public string Region { get; set; } = string.Empty;

    [JsonPropertyName("limit")]
    public decimal Limit { get; set; }

    /// <summary>True once the limit is confirmed on the state's own page.</summary>
    [JsonPropertyName("checked")]
    public bool Checked { get; set; }

    /// <summary>Where the limit comes from, so it can be checked.</summary>
    [JsonPropertyName("source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; set; }
}
