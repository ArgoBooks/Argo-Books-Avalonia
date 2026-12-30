namespace ArgoBooks.Core.Models.Payroll.India;

/// <summary>What an Indian company has paid and filed for its payroll: each payment to EPFO, ESIC, the Income Tax Department and the states, and each return marked as filed.</summary>
public sealed record IndiaPayrollRecords
{
    [JsonPropertyName("payments")]
    public List<IndiaStatutoryPayment> Payments { get; set; } = [];

    [JsonPropertyName("filings")]
    public List<IndiaPayrollFiling> Filings { get; set; } = [];

    [JsonIgnore]
    public bool IsEmpty => Payments.Count == 0 && Filings.Count == 0;

    /// <summary>A copy whose lists and entries are its own.</summary>
    public IndiaPayrollRecords Copy() => new()
    {
        Payments = Payments.Select(p => p with { }).ToList(),
        Filings = Filings.Select(f => f with { }).ToList(),
    };
}

/// <summary>One payment to a payroll body, such as December's PF to EPFO, with the reference its receipt carries.</summary>
public sealed record IndiaStatutoryPayment
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Who was paid, as the pay run's statutory lines key it, such as "epfo", "income-tax" or "pt:MH"; "pt-own:MH" is the business's own Professional Tax.</summary>
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    /// <summary>The first day of the period paid for: the wage month for PF and ESI, the month the tax was taken for TDS, the state's period for its levies.</summary>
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

    /// <summary>For salary TDS, the seven-digit BSR code of the bank branch, which the quarterly return quotes.</summary>
    [JsonPropertyName("bsrCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BsrCode { get; set; }

    /// <summary>For salary TDS, the challan's serial number of up to five digits.</summary>
    [JsonPropertyName("challanSerial")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ChallanSerial { get; set; }

    /// <summary>The expense that took the payment out of the books.</summary>
    [JsonPropertyName("expenseId")]
    public string ExpenseId { get; set; } = string.Empty;
}

/// <summary>A payroll return marked as filed, such as a month's ECR, with the date and the number the portal gave it.</summary>
public sealed record IndiaPayrollFiling
{
    /// <summary>Which return, from <see cref="IndiaPayrollForms"/>.</summary>
    [JsonPropertyName("form")]
    public string Form { get; set; } = string.Empty;

    /// <summary>The first day of the period the return is for, such as the wage month.</summary>
    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    /// <summary>The number the portal gave, such as the ECR's TRRN or the ESIC challan number; null when none was entered.</summary>
    [JsonPropertyName("reference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; set; }
}

/// <summary>The names <see cref="IndiaPayrollFiling.Form"/> takes.</summary>
public static class IndiaPayrollForms
{
    /// <summary>EPFO's monthly Electronic Challan cum Return.</summary>
    public const string Ecr = "ecr";

    /// <summary>ESIC's monthly contribution upload.</summary>
    public const string EsiContributions = "esi-contributions";
}
