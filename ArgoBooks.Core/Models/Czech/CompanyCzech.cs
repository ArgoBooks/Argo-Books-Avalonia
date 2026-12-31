using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.Czech;

/// <summary>A Czech business's IČO, the register entry its invoices print, and the account its QR Platba codes pay, from Edit Company's Czechia section.</summary>
public sealed record CompanyCzech
{
    /// <summary>The 8-digit business ID (identifikační číslo osoby).</summary>
    [JsonPropertyName("ico")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Ico { get; set; }

    /// <summary>The words naming the register the business is entered in, which § 435 of the Civil Code asks every business document to carry.</summary>
    [JsonPropertyName("registerEntry")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegisterEntry { get; set; }

    /// <summary>The account customers pay, in the Czech form prefix-number/bank code.</summary>
    [JsonPropertyName("bankAccount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BankAccount { get; set; }

    /// <summary>The flat tax year by year, or null for a business outside the flat tax.</summary>
    [JsonPropertyName("flatTax")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CzechFlatTaxSetup? FlatTax { get; set; }
}

/// <summary>Where most of a sole trader's income comes from, which sets the income limit of each flat tax band (§ 2a(5) of the Income Tax Act).</summary>
public enum CzechFlatTaxActivity
{
    /// <summary>Any mix of activities.</summary>
    Any,
    /// <summary>At least 75% from activities with 80% or 60% flat-rate expenses, such as most trades.</summary>
    MostlySixtyOrEighty,
    /// <summary>At least 75% from activities with 80% flat-rate expenses: crafts and farming.</summary>
    MostlyEighty
}

/// <summary>A sole trader's flat tax: the band chosen for each year, where the income comes from, and the monthly payments made.</summary>
public sealed class CzechFlatTaxSetup
{
    [JsonPropertyName("years")]
    public List<CzechFlatTaxYearSetup> Years { get; set; } = [];

    [JsonPropertyName("activity")]
    public CzechFlatTaxActivity Activity { get; set; } = CzechFlatTaxActivity.Any;

    /// <summary>Each monthly payment the owner marked as paid.</summary>
    [JsonPropertyName("payments")]
    public List<CzechFlatTaxPayment> Payments { get; set; } = [];

    /// <summary>The day the owner became a VAT payer, which ends the flat tax with that year (§ 2a(8)(a)(2) of the Income Tax Act).</summary>
    [JsonPropertyName("vatPayerFrom")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? VatPayerFrom { get; set; }
}

/// <summary>The band a year is paid in.</summary>
public sealed class CzechFlatTaxYearSetup
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    /// <summary>1, 2 or 3, or 0 for a year the owner is not in the flat tax.</summary>
    [JsonPropertyName("band")]
    public int Band { get; set; } = 1;

    /// <summary>True when a band 1 payer adds the monthly surcharge that frees them from recording sales (EET OFF, § 2b).</summary>
    [JsonPropertyName("eetOff")]
    public bool EetOff { get; set; }
}

/// <summary>One month's flat tax payment as the owner recorded it.</summary>
public sealed class CzechFlatTaxPayment
{
    [JsonPropertyName("year")]
    public int Year { get; set; }

    [JsonPropertyName("month")]
    public int Month { get; set; }

    [JsonPropertyName("paidOn")]
    public DateTime PaidOn { get; set; }

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>The owner money entry that takes the payment out of the business, so bank matching can pair it with the bank line.</summary>
    [JsonPropertyName("ownerMoneyId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OwnerMoneyId { get; set; }
}

/// <summary>The files a Czech invoice goes out as: ISDOC lets the customer's accounting software read it without retyping.</summary>
public enum CzechInvoiceFile
{
    /// <summary>One PDF with the ISDOC data inside it (ISDOC.PDF).</summary>
    PdfWithIsdoc,
    /// <summary>The PDF and a separate .isdoc file.</summary>
    PdfAndIsdoc,
    PdfOnly
}
