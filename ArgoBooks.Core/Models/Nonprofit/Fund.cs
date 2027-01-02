namespace ArgoBooks.Core.Models.Nonprofit;

/// <summary>How a fund's money may be used.</summary>
public enum FundKind
{
    /// <summary>The general fund: money the board may spend on anything the organization does.</summary>
    Unrestricted,

    /// <summary>Money a donor or funder gave for one purpose or one period, spent only on that.</summary>
    Restricted,

    /// <summary>Capital the organization keeps for good; only what it earns is spent.</summary>
    Endowment
}

/// <summary>A pot of money the organization keeps apart: its general fund, money given for one purpose, or an endowment.</summary>
public sealed class Fund
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public FundKind Kind { get; set; }

    /// <summary>What the money may be spent on, in the donor's or funder's words.</summary>
    [JsonPropertyName("purpose")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Purpose { get; set; }

    /// <summary>The last day of a time restriction, or null when the restriction is only about purpose.</summary>
    [JsonPropertyName("restrictedUntil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? RestrictedUntil { get; set; }

    /// <summary>The fund an endowment's investment income goes to, or null when the income stays in the endowment.</summary>
    [JsonPropertyName("incomeFundId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? IncomeFundId { get; set; }

    /// <summary>How much the organization means to raise for the fund, or null when it has no goal.</summary>
    [JsonPropertyName("goal")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Goal { get; set; }

    /// <summary>The fund's balance on <see cref="OpeningDate"/>, carried over from the books kept before Argo Books.</summary>
    [JsonPropertyName("openingBalance")]
    public decimal OpeningBalance { get; set; }

    [JsonPropertyName("openingDate")]
    public DateTime OpeningDate { get; set; }

    [JsonPropertyName("isClosed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsClosed { get; set; }

    [JsonPropertyName("notes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notes { get; set; }
}

/// <summary>Money moved from one fund to another on the books, such as a restriction that has ended or a board decision; no money leaves the bank.</summary>
public sealed class FundTransfer
{
    [JsonPropertyName("date")]
    public DateTime Date { get; set; }

    [JsonPropertyName("fromFundId")]
    public string FromFundId { get; set; } = string.Empty;

    [JsonPropertyName("toFundId")]
    public string ToFundId { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }
}
