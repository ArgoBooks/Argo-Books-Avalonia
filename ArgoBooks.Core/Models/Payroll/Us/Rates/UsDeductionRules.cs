using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Payroll.Us.Rates;

public class UsDeductionRules
{
    /// <summary>The calendar year the limits are for, which must be the edition's year so a January edition can't ship last year's limits.</summary>
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("limits")]
    public Dictionary<UsDeductionKind, UsDeductionLimit> Limits { get; set; } = [];

    [JsonPropertyName("taxability")]
    public Dictionary<UsDeductionKind, UsTaxability> Taxability { get; set; } = [];
}

/// <summary>The yearly cap on a deduction. HSA uses SelfOnly or Family by coverage; the others use Annual.</summary>
public class UsDeductionLimit
{
    [JsonPropertyName("annual")]
    public decimal Annual { get; set; }

    [JsonPropertyName("catchUp")]
    public decimal CatchUp { get; set; }

    [JsonPropertyName("selfOnly")]
    public decimal SelfOnly { get; set; }

    [JsonPropertyName("family")]
    public decimal Family { get; set; }

    /// <summary>The higher limit for an employer with at most <see cref="SmallEmployerMaxEmployees"/> employees, such as the SIMPLE IRA's under section 408(p)(2)(E)(iv).</summary>
    [JsonPropertyName("smallEmployerAnnual")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? SmallEmployerAnnual { get; set; }

    [JsonPropertyName("smallEmployerCatchUp")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? SmallEmployerCatchUp { get; set; }

    [JsonPropertyName("smallEmployerMaxEmployees")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? SmallEmployerMaxEmployees { get; set; }
}

/// <summary>For each tax, true when the deduction lowers the wages that tax is worked out on.</summary>
public class UsTaxability
{
    [JsonPropertyName("federal")]
    public bool Federal { get; set; }

    [JsonPropertyName("socialSecurity")]
    public bool SocialSecurity { get; set; }

    [JsonPropertyName("medicare")]
    public bool Medicare { get; set; }

    [JsonPropertyName("futa")]
    public bool Futa { get; set; }

    [JsonPropertyName("state")]
    public bool State { get; set; }

    [JsonPropertyName("local")]
    public bool Local { get; set; }

    [JsonPropertyName("unemployment")]
    public bool Unemployment { get; set; }

    [JsonPropertyName("programs")]
    public bool Programs { get; set; }
}

/// <summary>A state's change to which of its own taxes a deduction lowers; a field left out keeps the edition's default.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class UsTaxabilityOverride
{
    [JsonPropertyName("state")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? State { get; set; }

    [JsonPropertyName("local")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Local { get; set; }

    [JsonPropertyName("unemployment")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Unemployment { get; set; }

    [JsonPropertyName("programs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Programs { get; set; }
}
