namespace ArgoBooks.Core.Models.Payroll.Za;

/// <summary>What a South African company has done about its payroll returns: its payments to government, each return marked as filed, the ETI each submitted EMP201 declared, and every certificate number given out.</summary>
public sealed record ZaPayrollFilingRecords
{
    [JsonPropertyName("payments")]
    public List<PayrollPayment> Payments { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<PayrollFiledReturn> Returns { get; set; } = [];

    [JsonPropertyName("etiMonths")]
    public List<ZaEtiMonth> EtiMonths { get; set; } = [];

    [JsonPropertyName("certificates")]
    public List<ZaIssuedCertificate> Certificates { get; set; } = [];

    /// <summary>The counter the next certificate number ends with.</summary>
    [JsonPropertyName("nextCertificate")]
    public long NextCertificate { get; set; } = 1;

    /// <summary>The number the next UIF declaration file name ends with, such as 10 for 02648757.010.</summary>
    [JsonPropertyName("nextUifFile")]
    public int NextUifFile { get; set; } = 1;

    /// <summary>Nothing recorded and both counters unmoved, so dropping the records loses nothing.</summary>
    [JsonIgnore]
    public bool IsEmpty =>
        Payments.Count == 0 && Returns.Count == 0 && EtiMonths.Count == 0 && Certificates.Count == 0
        && NextCertificate == 1 && NextUifFile == 1;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public ZaPayrollFilingRecords Copy() => new()
    {
        Payments = Payments.Select(p => p with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
        EtiMonths = EtiMonths.Select(m => m with { }).ToList(),
        Certificates = Certificates.Select(c => c with { }).ToList(),
        NextCertificate = NextCertificate,
        NextUifFile = NextUifFile,
    };
}
