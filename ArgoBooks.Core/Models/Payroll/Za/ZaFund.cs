namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>A retirement fund, medical scheme, union or bargaining council the business pays contributions to from payroll.</summary>
public class ZaFund
{
    /// <summary>What employees' memberships name the fund by; pay lines owe its contributions to agency "fund:" plus this id.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public ZaFundKind Kind { get; set; }

    /// <summary>The business's own member or group number with the fund.</summary>
    [JsonPropertyName("number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Number { get; set; }

    /// <summary>The day of the month after the pay date the contributions are due, the 7th under section 13A of the Pension Funds Act.</summary>
    [JsonPropertyName("dueDay")]
    public int DueDay { get; set; } = 7;
}
