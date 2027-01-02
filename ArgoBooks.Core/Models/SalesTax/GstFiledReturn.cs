using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Models.SalesTax;

/// <summary>An Indian GST return, payment or annual return the business filed on the GST portal, with a copy of the figures it filed so later changes to the books show.</summary>
public class GstFiledReturn
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>The return's id in India's rules file, such as gstr-1 or gstr-3b.</summary>
    [JsonPropertyName("returnId")]
    public string ReturnId { get; set; } = string.Empty;

    /// <summary>The return's own name when it was filed, such as GSTR-3B.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("registrationId")]
    public string RegistrationId { get; set; } = string.Empty;

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    /// <summary>How often the return was filed for, which a period cut short by a change of scheme doesn't show by its length; null on a copy kept before this was recorded.</summary>
    [JsonPropertyName("frequency")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Enums.SalesTaxFrequency? Frequency { get; set; }

    [JsonPropertyName("dueDate")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? DueDate { get; set; }

    [JsonPropertyName("filedOn")]
    public DateTime FiledOn { get; set; }

    /// <summary>The acknowledgement reference number the portal gave for the return.</summary>
    [JsonPropertyName("arn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Arn { get; set; }

    /// <summary>The challan number (CPIN) of the payment made with it.</summary>
    [JsonPropertyName("challan")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Challan { get; set; }

    /// <summary>True when it was filed as a nil return.</summary>
    [JsonPropertyName("nil")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Nil { get; set; }

    [JsonPropertyName("bySms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BySms { get; set; }

    /// <summary>What was paid in cash with it, or the tax on sales it reported for a sales return; null when it has no amount.</summary>
    [JsonPropertyName("amount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Amount { get; set; }

    /// <summary>The figures it was filed with.</summary>
    [JsonPropertyName("lines")]
    public List<GstFiledLine> Lines { get; set; } = [];

    /// <summary>The sales tax payment recorded with a GSTR-3B or CMP-08, which keeps the period's records locked and can be matched to a bank line.</summary>
    [JsonPropertyName("salesTaxFilingId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SalesTaxFilingId { get; set; }

    /// <summary>The expense recorded for the interest on a CMP-08 paid after its due date.</summary>
    [JsonPropertyName("interestExpenseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InterestExpenseId { get; set; }

    [JsonPropertyName("createdAt")]
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>One figure of a filed GST return: a total such as the IGST on sales, or one document on it.</summary>
public class GstFiledLine
{
    /// <summary>Names the figure the same way each time the return is worked out, such as sales.igst or doc:REV-012.</summary>
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    /// <summary>What the figure is, in English, or a document's number.</summary>
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("amount")]
    public decimal Amount { get; set; }

    /// <summary>For a document, the value before tax it was reported with.</summary>
    [JsonPropertyName("taxable")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Taxable { get; set; }

    /// <summary>True for a document, such as an invoice or credit note, rather than a total.</summary>
    [JsonPropertyName("document")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Document { get; set; }

    /// <summary>For a GSTR-1 document, what it was reported as.</summary>
    [JsonPropertyName("facts")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GstFiledFacts? Facts { get; set; }
}

/// <summary>What GSTR-1 reported a document as: its table, number and date, the buyer's GSTIN, the place of supply and its lines.</summary>
public class GstFiledFacts
{
    /// <summary>The table's number, such as 4A or 7.</summary>
    [JsonPropertyName("table")]
    public string Table { get; set; } = string.Empty;

    /// <summary>The document's number as reported, or null in a return filed before numbers were kept.</summary>
    [JsonPropertyName("number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Number { get; set; }

    /// <summary>The document's date as reported, or null in a return filed before dates were kept.</summary>
    [JsonPropertyName("date")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? Date { get; set; }

    [JsonPropertyName("gstin")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Gstin { get; set; }

    /// <summary>The state code, such as 27.</summary>
    [JsonPropertyName("placeOfSupply")]
    public string PlaceOfSupply { get; set; } = string.Empty;

    [JsonPropertyName("reverseCharge")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReverseCharge { get; set; }

    [JsonPropertyName("lines")]
    public List<GstFiledFactLine> Lines { get; set; } = [];
}

/// <summary>A reported line: its HSN code and rate, with the value before tax and each head of GST, in rupees.</summary>
public class GstFiledFactLine
{
    [JsonPropertyName("hsn")]
    public string Hsn { get; set; } = string.Empty;

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("taxable")]
    public decimal Taxable { get; set; }

    [JsonPropertyName("igst")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Igst { get; set; }

    [JsonPropertyName("cgst")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Cgst { get; set; }

    [JsonPropertyName("sgst")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Sgst { get; set; }
}
