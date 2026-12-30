namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>What a South African company has done about its payroll returns: its payments to government, and each return marked as filed.</summary>
public sealed record ZaPayrollFilingRecords
{
    [JsonPropertyName("payments")]
    public List<PayrollPayment> Payments { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<PayrollFiledReturn> Returns { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Payments.Count == 0 && Returns.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public ZaPayrollFilingRecords Copy() => new()
    {
        Payments = Payments.Select(p => p with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
    };
}
