namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>What an Indian company has done about its payroll returns: the salary TDS challans, the receipts for paying EPFO, ESIC and the states, and each return marked as filed.</summary>
public sealed record IndiaPayrollFilingRecords
{
    [JsonPropertyName("salaryTdsChallans")]
    public List<IndiaSalaryTdsChallan> SalaryTdsChallans { get; set; } = [];

    [JsonPropertyName("returns")]
    public List<IndiaFiledPayrollReturn> Returns { get; set; } = [];

    [JsonPropertyName("payments")]
    public List<IndiaStatutoryPayment> Payments { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => SalaryTdsChallans.Count == 0 && Returns.Count == 0 && Payments.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IndiaPayrollFilingRecords Copy() => new()
    {
        SalaryTdsChallans = SalaryTdsChallans.Select(c => c with { }).ToList(),
        Returns = Returns.Select(r => r with { }).ToList(),
        Payments = Payments.Select(p => p with { }).ToList(),
    };
}

/// <summary>One payment to EPFO, ESIC or a state, with its receipt's reference; salary TDS challans go in <see cref="IndiaSalaryTdsChallan"/>.</summary>
public sealed record IndiaStatutoryPayment
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Who was paid, as the pay run's statutory lines key it, such as "epfo" or "pt:MH"; "pt-own:MH" is the business's own Professional Tax.</summary>
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    /// <summary>The first day of the period paid for: the wage month for PF and ESI, the state's period for its levies, the tax year for the business's own tax.</summary>
    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    [JsonPropertyName("paidOn")]
    public DateTime PaidOn { get; set; }

    /// <summary>What was paid, in whole rupees.</summary>
    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The receipt's number: the TRRN for PF, the challan number for ESI, or the state's receipt or challan number.</summary>
    [JsonPropertyName("reference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; set; }

    /// <summary>The expense that took the payment out of the books.</summary>
    [JsonPropertyName("expenseId")]
    public string ExpenseId { get; set; } = string.Empty;
}

/// <summary>A challan 281N that paid TDS on salaries for a month, which Form 138 names by its BSR code, date and serial number; a month paid twice has two.</summary>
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

    /// <summary>The expense that recorded paying it, whose pay runs' tax it carries; null for one entered on its own, which carries the tax no other challan does.</summary>
    [JsonPropertyName("expenseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpenseId { get; set; }

    /// <summary>The tax it paid, in whole rupees, for one recorded with its payment.</summary>
    [JsonPropertyName("amount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Amount { get; set; }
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

    /// <summary>The month's PF return, the ECR uploaded to EPFO.</summary>
    Ecr,

    /// <summary>The month's ESI contributions uploaded to ESIC.</summary>
    EsiContributions,
}

/// <summary>A payroll return marked as filed, with the acknowledgement the portal or office gave for it.</summary>
public sealed record IndiaFiledPayrollReturn
{
    [JsonPropertyName("kind")]
    public IndiaPayrollReturnKind Kind { get; set; }

    /// <summary>Which return of its kind: "2026-Q3" for a Form 138, the wage month such as "2026-12" for the ECR and ESI, or the state, form and period's last month for a state return, such as "MH|Form A-1|2026-12".</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    /// <summary>The token number of a Form 138, the TRRN of an ECR, the challan number of an ESI upload, or the receipt or acknowledgement number of a state return.</summary>
    [JsonPropertyName("reference")]
    public string Reference { get; set; } = string.Empty;
}
