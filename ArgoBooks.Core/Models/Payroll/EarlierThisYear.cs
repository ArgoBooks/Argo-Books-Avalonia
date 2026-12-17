using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Models.Payroll;

/// <summary>Year-to-date figures from payroll run before the business started using Argo Books.</summary>
public class EarlierThisYear
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("paidThrough")]
    public DateTime PaidThrough { get; set; }

    [JsonPropertyName("grossPay")]
    public decimal GrossPay { get; set; }

    [JsonPropertyName("pensionableEarnings")]
    public decimal PensionableEarnings { get; set; }

    [JsonPropertyName("insurableEarnings")]
    public decimal InsurableEarnings { get; set; }

    [JsonPropertyName("cpp")]
    public decimal Cpp { get; set; }

    [JsonPropertyName("cpp2")]
    public decimal Cpp2 { get; set; }

    [JsonPropertyName("ei")]
    public decimal Ei { get; set; }

    [JsonPropertyName("qpip")]
    public decimal Qpip { get; set; }

    [JsonPropertyName("federalTax")]
    public decimal FederalTax { get; set; }

    [JsonPropertyName("provincialTax")]
    public decimal ProvincialTax { get; set; }

    [JsonPropertyName("usTaxes")]
    public List<UsTaxAmount> UsTaxes { get; set; } = [];

    [JsonPropertyName("usDeductions")]
    public List<UsDeductionAmount> UsDeductions { get; set; } = [];
}

/// <summary>One US tax's year-to-date figures.</summary>
public class UsTaxAmount
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    [JsonPropertyName("taxableWages")]
    public decimal TaxableWages { get; set; }

    [JsonPropertyName("withheld")]
    public decimal Withheld { get; set; }
}

/// <summary>One US deduction's year-to-date amount.</summary>
public class UsDeductionAmount
{
    [JsonPropertyName("kind")]
    public UsDeductionKind Kind { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }
}
