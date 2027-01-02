namespace ArgoBooks.Core.Models.Payroll;

/// <summary>One South African, Singapore or Irish payment to a government body or pension provider for a period, with its receipt's reference.</summary>
public sealed record PayrollPayment
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Who was paid, as the pay run's statutory lines key it, such as "sars" or "cpf".</summary>
    [JsonPropertyName("agencyId")]
    public string AgencyId { get; set; } = string.Empty;

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    [JsonPropertyName("paidOn")]
    public DateTime PaidOn { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The number the government body gave for the payment, such as SARS's payment reference.</summary>
    [JsonPropertyName("reference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; set; }

    /// <summary>The expense that took the payment out of the books.</summary>
    [JsonPropertyName("expenseId")]
    public string ExpenseId { get; set; } = string.Empty;

    /// <summary>Interest paid with it for paying late.</summary>
    [JsonPropertyName("interest")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Interest { get; set; }

    /// <summary>The interest's own expense, kept apart from the payment so the profit and loss counts it as an ordinary cost.</summary>
    [JsonPropertyName("interestExpenseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InterestExpenseId { get; set; }
}

/// <summary>A South African, Singapore or Irish payroll return marked as filed, with the acknowledgement the government body gave for it.</summary>
public sealed record PayrollFiledReturn
{
    /// <summary>Which form it is, one of the country's return codes.</summary>
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    /// <summary>Which return of its kind, such as the month "2026-12" or the year and form "2026|IR8A".</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    [JsonPropertyName("reference")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reference { get; set; }
}
