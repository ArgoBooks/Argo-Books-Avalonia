namespace ArgoBooks.Core.Models.Payroll.Sg;

/// <summary>What a Singapore company has done about its payroll returns: its payments to government, and each return marked as filed.</summary>
public sealed record SgPayrollFilingRecords
{
    [JsonPropertyName("payments")]
    public List<PayrollPayment> Payments { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<PayrollFiledReturn> Returns { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Payments.Count == 0 && Returns.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public SgPayrollFilingRecords Copy() => new()
    {
        Payments = Payments.Select(p => p with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
    };
}
