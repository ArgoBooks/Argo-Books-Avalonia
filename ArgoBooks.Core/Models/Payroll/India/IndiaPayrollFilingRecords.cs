namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>What an Indian company has done about its payroll returns: the challans its salary TDS was paid with, and each return marked as filed.</summary>
public sealed record IndiaPayrollFilingRecords
{
    [JsonPropertyName("salaryTdsChallans")]
    public List<IndiaSalaryTdsChallan> SalaryTdsChallans { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<IndiaFiledPayrollReturn> Returns { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => SalaryTdsChallans.Count == 0 && Returns.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IndiaPayrollFilingRecords Copy() => new()
    {
        SalaryTdsChallans = SalaryTdsChallans.Select(c => c with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
    };
}

/// <summary>The challan 281N that paid a month's TDS on salaries, which Form 138 names by its BSR code, date and serial number.</summary>
public sealed record IndiaSalaryTdsChallan
{
    /// <summary>The first day of the month whose salary TDS it pays.</summary>
    [JsonPropertyName("month")]
    public DateTime Month { get; set; }

    /// <summary>The day the bank received it; null takes the day the payment was recorded in the books.</summary>
    [JsonPropertyName("paidOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PaidOn { get; set; }

    /// <summary>The seven-digit BSR code of the bank branch, as the challan receipt shows it.</summary>
    [JsonPropertyName("bsrCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BsrCode { get; set; }

    /// <summary>The challan's serial number of up to five digits.</summary>
    [JsonPropertyName("challanNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChallanNumber { get; set; }

    /// <summary>Interest paid with it for paying late, in whole rupees.</summary>
    [JsonPropertyName("interest")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Interest { get; set; }
}

/// <summary>The payroll returns Argo Books keeps a filed mark for.</summary>
public enum IndiaPayrollReturnKind
{
    /// <summary>The quarterly statement of TDS on salaries.</summary>
    Form138,

    /// <summary>A state's Professional Tax return, such as Maharashtra's Form III.</summary>
    ProfessionalTax,

    /// <summary>A state's Labour Welfare Fund return, such as Maharashtra's Form A-1.</summary>
    LabourWelfareFund,
}

/// <summary>A payroll return marked as filed, with the acknowledgement the portal or office gave for it.</summary>
public sealed record IndiaFiledPayrollReturn
{
    [JsonPropertyName("kind")]
    public IndiaPayrollReturnKind Kind { get; set; }

    /// <summary>Which return of its kind: "2026-Q3" for a Form 138, or the state, form and period's last month for a state return, such as "MH|Form A-1|2026-12".</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    /// <summary>The token number of a Form 138, or the receipt or acknowledgement number of a state return.</summary>
    [JsonPropertyName("reference")]
    public string Reference { get; set; } = string.Empty;
}
