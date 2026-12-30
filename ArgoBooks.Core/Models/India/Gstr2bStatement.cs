namespace ArgoBooks.Core.Models.India;

/// <summary>What a GSTR-2B document is: a supplier's invoice, a credit or debit note, a bill of entry for imported goods, or credit an input service distributor passes on.</summary>
public enum Gstr2bDocumentKind
{
    Invoice,
    CreditNote,
    DebitNote,
    BillOfEntry,
    IsdInvoice,
    IsdCreditNote
}

/// <summary>One supplier document as GSTR-2B lists it, with the tax it offers as credit.</summary>
public sealed record Gstr2bDocument
{
    /// <summary>The GSTR-2B table it came from, such as b2b, cdnr or b2ba.</summary>
    [JsonPropertyName("section")]
    public string Section { get; init; } = "b2b";

    [JsonPropertyName("kind")]
    public Gstr2bDocumentKind Kind { get; init; }

    [JsonPropertyName("supplierGstin")]
    public string SupplierGstin { get; init; } = string.Empty;

    /// <summary>The supplier's trade name as the GST portal has it.</summary>
    [JsonPropertyName("supplierName")]
    public string SupplierName { get; init; } = string.Empty;

    [JsonPropertyName("number")]
    public string Number { get; init; } = string.Empty;

    /// <summary>For an amended document, the number it had before.</summary>
    [JsonPropertyName("originalNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OriginalNumber { get; init; }

    [JsonPropertyName("date")]
    public DateTime Date { get; init; }

    /// <summary>The document's total, tax included.</summary>
    [JsonPropertyName("value")]
    public decimal Value { get; init; }

    /// <summary>The two-digit state code of the place of supply.</summary>
    [JsonPropertyName("placeOfSupply")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlaceOfSupply { get; init; }

    [JsonPropertyName("reverseCharge")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReverseCharge { get; init; }

    /// <summary>False when GSTR-2B says no credit can be taken on it.</summary>
    [JsonPropertyName("creditAvailable")]
    public bool CreditAvailable { get; init; } = true;

    /// <summary>GSTR-2B's code for why no credit can be taken: P for the place of supply, C for a return filed after the yearly cut-off.</summary>
    [JsonPropertyName("noCreditReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? NoCreditReason { get; init; }

    [JsonPropertyName("taxable")]
    public decimal Taxable { get; init; }

    [JsonPropertyName("igst")]
    public decimal Igst { get; init; }

    [JsonPropertyName("cgst")]
    public decimal Cgst { get; init; }

    [JsonPropertyName("sgst")]
    public decimal Sgst { get; init; }

    [JsonPropertyName("cess")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public decimal Cess { get; init; }

    /// <summary>The month of the supplier's return that reported it, as MMYYYY.</summary>
    [JsonPropertyName("supplierPeriod")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SupplierPeriod { get; init; }

    [JsonPropertyName("supplierFiledOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? SupplierFiledOn { get; init; }

    [JsonIgnore]
    public decimal Tax => Igst + Cgst + Sgst + Cess;

    /// <summary>-1 for a credit note, which takes credit away; 1 for everything else.</summary>
    [JsonIgnore]
    public int Sign => Kind is Gstr2bDocumentKind.CreditNote or Gstr2bDocumentKind.IsdCreditNote ? -1 : 1;

    [JsonIgnore]
    public bool IsCreditNote => Sign < 0;
}

/// <summary>What the business decided about a document or a purchase on the purchase matching tab.</summary>
public enum Gstr2bChoiceKind
{
    /// <summary>Keep the books' figures for a partly matched document and claim the lower amount.</summary>
    KeepMine,

    /// <summary>The document is to be rejected on the portal in IMS before GSTR-3B is filed.</summary>
    RejectInIms,

    /// <summary>A purchase GSTR-2B doesn't have yet is looked for again in the next GSTR-2B.</summary>
    Wait,

    /// <summary>The document is the purchase the business chose for it.</summary>
    Link,

    /// <summary>The document is not the purchase it was matched with.</summary>
    Unmatch
}

/// <summary>A choice made on the purchase matching tab, kept with the GSTR-2B it was made on.</summary>
public sealed record Gstr2bChoice
{
    /// <summary>The document's key, or exp:{id} for a purchase.</summary>
    [JsonPropertyName("key")]
    public string Key { get; init; } = string.Empty;

    [JsonPropertyName("kind")]
    public Gstr2bChoiceKind Kind { get; init; }

    [JsonPropertyName("expenseId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ExpenseId { get; init; }

    /// <summary>The document's figures when the choice was made, so a choice on a document that changes is dropped when GSTR-2B is imported again.</summary>
    [JsonPropertyName("figures")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Figures { get; init; }

    [JsonPropertyName("madeOn")]
    public DateTime MadeOn { get; init; }
}

/// <summary>A GSTR-2B imported from the GST portal's download for one registration and period, with the choices made while matching it.</summary>
public sealed class Gstr2bStatement
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("registrationId")]
    public string RegistrationId { get; set; } = string.Empty;

    [JsonPropertyName("gstin")]
    public string Gstin { get; set; } = string.Empty;

    /// <summary>The period GSTR-2B gives, as MMYYYY.</summary>
    [JsonPropertyName("returnPeriod")]
    public string ReturnPeriod { get; set; } = string.Empty;

    [JsonPropertyName("periodStart")]
    public DateTime PeriodStart { get; set; }

    [JsonPropertyName("periodEnd")]
    public DateTime PeriodEnd { get; set; }

    /// <summary>The day the portal made this GSTR-2B.</summary>
    [JsonPropertyName("generatedOn")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? GeneratedOn { get; set; }

    [JsonPropertyName("importedOn")]
    public DateTime ImportedOn { get; set; }

    [JsonPropertyName("fileName")]
    public string FileName { get; set; } = string.Empty;

    [JsonPropertyName("documents")]
    public List<Gstr2bDocument> Documents { get; set; } = [];

    /// <summary>The documents rejected in IMS, which GSTR-2B lists apart and which give no credit.</summary>
    [JsonPropertyName("rejected")]
    public List<Gstr2bDocument> Rejected { get; set; } = [];

    [JsonPropertyName("choices")]
    public List<Gstr2bChoice> Choices { get; set; } = [];
}
