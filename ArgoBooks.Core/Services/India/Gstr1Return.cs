using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.DueDates;

namespace ArgoBooks.Core.Services.India;

/// <summary>The table of GSTR-1 a document is reported in.</summary>
public enum Gstr1Table
{
    /// <summary>4A: sales to registered businesses.</summary>
    B2b,

    /// <summary>4B: sales to registered businesses on which the buyer pays the GST under reverse charge.</summary>
    B2bReverseCharge,

    /// <summary>5: a sale over the B2CL limit, tax included, to a consumer in another state.</summary>
    B2cl,

    /// <summary>6A: exports.</summary>
    Exports,

    /// <summary>6B: sales to units and developers in a special economic zone.</summary>
    Sez,

    /// <summary>7: every other sale to consumers, totalled by place of supply and rate, net of its credit and debit notes.</summary>
    B2cs,

    /// <summary>8: nil-rated, exempt and non-GST sales.</summary>
    NilExempt,

    /// <summary>9B: credit and debit notes to registered businesses.</summary>
    NotesRegistered,

    /// <summary>9B: credit and debit notes to consumers, for the sales in table 5 and exports.</summary>
    NotesUnregistered
}

/// <summary>What a GSTR-1 document is in the books.</summary>
public enum Gstr1Source
{
    Invoice,

    /// <summary>A sale recorded without an invoice, such as a counter sale.</summary>
    Sale,

    CreditNote,

    DebitNote
}

/// <summary>One rate on a GSTR-1 document: its value before tax and the GST on it, in rupees. A credit note's amounts are below zero.</summary>
public sealed record Gstr1Item(decimal Rate, decimal Taxable, GstHeads Tax)
{
    public decimal Cess { get; init; }
}

/// <summary>A document's nil-rated, exempt and non-GST sales for table 8, in rupees.</summary>
public readonly record struct Gstr1Untaxed(decimal Nil, decimal Exempt, decimal NonGst)
{
    public decimal Total => Nil + Exempt + NonGst;

    public bool IsEmpty => Nil == 0 && Exempt == 0 && NonGst == 0;

    public static Gstr1Untaxed operator +(Gstr1Untaxed a, Gstr1Untaxed b) => new(a.Nil + b.Nil, a.Exempt + b.Exempt, a.NonGst + b.NonGst);
}

/// <summary>One line of a document as the HSN summary counts it, in rupees: services have the unit NA and a quantity of 0.</summary>
public sealed record Gstr1HsnLine(string Hsn, string Unit, decimal Quantity, decimal Rate, decimal Taxable, GstHeads Tax);

/// <summary>A sale, credit note or debit note as GSTR-1 reports it.</summary>
public sealed record Gstr1Document
{
    /// <summary>The record's ID: the invoice's, the note's or the sale's.</summary>
    public required string Id { get; init; }

    /// <summary>The number the return reports it under.</summary>
    public required string Number { get; init; }

    public required DateTime Date { get; init; }

    public required Gstr1Source Source { get; init; }

    /// <summary>The table its taxed lines go in; table 8 for a document with only nil-rated, exempt or non-GST lines.</summary>
    public required Gstr1Table Table { get; init; }

    public string? CustomerId { get; init; }

    public string CustomerName { get; init; } = string.Empty;

    /// <summary>The buyer's GSTIN, or null for a consumer.</summary>
    public string? Gstin { get; init; }

    public required GstState PlaceOfSupply { get; init; }

    /// <summary>True when the place of supply is another state or outside India, so the GST is IGST.</summary>
    public bool InterState { get; init; }

    public bool ReverseCharge { get; init; }

    /// <summary>The portal's invoice type: R regular, SEWP or SEWOP for a sale to an SEZ with or without IGST.</summary>
    public string InvoiceType { get; init; } = "R";

    /// <summary>For an export or a note on one: WPAY with IGST paid, WOPAY under a letter of undertaking.</summary>
    public string? ExportType { get; init; }

    /// <summary>The document's value with tax, in rupees; below zero for a credit note.</summary>
    public decimal Value { get; init; }

    public IReadOnlyList<Gstr1Item> Items { get; init; } = [];

    public Gstr1Untaxed Untaxed { get; init; }

    public IReadOnlyList<Gstr1HsnLine> Hsn { get; init; } = [];

    public string? PortCode { get; init; }

    public string? ShippingBillNumber { get; init; }

    public DateTime? ShippingBillDate { get; init; }

    /// <summary>For a note, the invoice it corrects.</summary>
    public string? InvoiceId { get; init; }

    public bool IsNote => Source is Gstr1Source.CreditNote or Gstr1Source.DebitNote;

    /// <summary>True for a sale to a registered business, which the HSN summary counts on its B2B side.</summary>
    public bool ToBusiness => Gstin != null;

    public decimal Taxable => Items.Sum(i => i.Taxable);

    public GstHeads Tax => Items.Aggregate(default(GstHeads), (sum, i) => sum + i.Tax);

    /// <summary>The key its line has in the return's figures, the same each time the return is worked out.</summary>
    public string Key => "doc:" + Id;
}

/// <summary>One table's total on the Tables tab: its documents, value before tax and GST.</summary>
public sealed record Gstr1TableTotal(Gstr1Table Table, int Documents, decimal Taxable, GstHeads Tax)
{
    /// <summary>The table's number on the form, such as 4A or 9B.</summary>
    public string Number => Gstr1.NumberOf(Table);

    public bool IsEmpty => Documents == 0;
}

/// <summary>Table 7's line for one place of supply and rate, net of credit and debit notes.</summary>
public sealed record Gstr1B2csRow(GstState Place, decimal Rate, bool InterState, decimal Taxable, GstHeads Tax);

/// <summary>A row of table 8: one of inter-state or within the state, to registered businesses or to consumers.</summary>
public sealed record Gstr1NilRow(bool InterState, bool ToBusinesses, Gstr1Untaxed Amounts)
{
    /// <summary>The portal's code for the row: INTRB2B, INTRAB2B, INTRB2C or INTRAB2C.</summary>
    public string SupplyType => (InterState ? "INTR" : "INTRA") + (ToBusinesses ? "B2B" : "B2C");
}

/// <summary>One code of the HSN summary (table 12): its HSN or SAC, unit and rate, with the quantity, value and tax added up.</summary>
public sealed record Gstr1HsnRow(string Hsn, string Description, string Unit, decimal Quantity, decimal Rate, decimal Taxable, GstHeads Tax)
{
    public bool IsService => Hsn.StartsWith("99", StringComparison.Ordinal);
}

/// <summary>A range of one series' numbers in table 13: the first and last number, how many, and how many were cancelled.</summary>
/// <param name="Nature">The form's serial number for the kind of document: 1 invoices, 2 invoices for inward supply from unregistered persons, 4 debit notes, 5 credit notes, 7 payment vouchers.</param>
public sealed record Gstr1DocumentRange(int Nature, IndiaDocumentKind Series, string From, string To, int Total, int Cancelled)
{
    public int Issued => Total - Cancelled;
}

/// <summary>What has to be fixed before a GSTR-1 can be filed.</summary>
public enum Gstr1ProblemKind
{
    /// <summary>A customer is marked as a registered business but has no GSTIN.</summary>
    RegisteredWithoutGstin,

    /// <summary>A line of a sale to a business has no HSN or SAC code.</summary>
    MissingHsn,

    /// <summary>An HSN code has fewer digits than the business's turnover needs.</summary>
    ShortHsn,

    /// <summary>A document number is longer than GST's 16 characters.</summary>
    NumberTooLong,

    /// <summary>Two documents in the financial year have the same number.</summary>
    NumberUsedTwice,

    /// <summary>A sale charges IGST but nothing says which state it goes to.</summary>
    NoPlaceOfSupply,

    /// <summary>A customer's GSTIN fails GSTN's check.</summary>
    BadGstin,

    WaitingForRate,

    /// <summary>The IFF's sales to businesses come to more than its monthly limit.</summary>
    OverIffLimit
}

/// <summary>The kind of record a problem is fixed in.</summary>
public enum Gstr1RecordKind
{
    None,
    Invoice,
    Customer,
    Sale,
    Note
}

/// <summary>Something to fix before filing, the words that say so, and the record it is fixed in.</summary>
public sealed record Gstr1Problem(Gstr1ProblemKind Kind, DueText Text, Gstr1RecordKind Record = Gstr1RecordKind.None, string? RecordId = null);

/// <summary>A GSTR-1 or IFF worked out from the books: every document by table, the totals, the HSN summary, the documents issued, and what to fix first.</summary>
public sealed record Gstr1Return
{
    public required string Gstin { get; init; }

    public required DateTime PeriodStart { get; init; }

    public required DateTime PeriodEnd { get; init; }

    /// <summary>True for the IFF, which a quarterly filer may file for the quarter's first two months with only its sales to businesses.</summary>
    public bool IsIff { get; init; }

    public required IReadOnlyList<Gstr1Document> Documents { get; init; }

    /// <summary>Every table the return can have, in the form's order, including empty ones.</summary>
    public required IReadOnlyList<Gstr1TableTotal> Tables { get; init; }

    public required Gstr1TableTotal Total { get; init; }

    public IReadOnlyList<Gstr1B2csRow> B2cs { get; init; } = [];

    public IReadOnlyList<Gstr1NilRow> Nil { get; init; } = [];

    /// <summary>The HSN summary's B2B side: sales to registered businesses and their notes.</summary>
    public IReadOnlyList<Gstr1HsnRow> HsnBusinesses { get; init; } = [];

    /// <summary>The HSN summary's B2C side: sales to consumers, exports and their notes.</summary>
    public IReadOnlyList<Gstr1HsnRow> HsnConsumers { get; init; } = [];

    public IReadOnlyList<Gstr1DocumentRange> DocumentsIssued { get; init; } = [];

    public IReadOnlyList<Gstr1Problem> Problems { get; init; } = [];

    /// <summary>Worth knowing: cancelled invoices, sales in table 5, drafts and anything left out.</summary>
    public IReadOnlyList<DueText> Notes { get; init; } = [];

    /// <summary>For a quarter's GSTR-1, the invoices and notes to businesses already filed in the quarter's IFF, which the return leaves out.</summary>
    public IReadOnlyList<Gstr1Document> InIff { get; init; } = [];

    /// <summary>The GST on the period's sales by head, less credit notes, with the IFF's documents and without the tax customers pay under reverse charge.</summary>
    public GstHeads TaxHeads => Documents.Concat(InIff).Where(d => !d.ReverseCharge).Aggregate(default(GstHeads), (sum, d) => sum + d.Tax);

    public decimal TaxOnSales => TaxHeads.Total;

    public bool HasProblems => Problems.Count > 0;

    /// <summary>True when the period had no sales or notes, counting those the IFF filed, so it can be filed as a nil return.</summary>
    public bool IsNil => Documents.Count == 0 && InIff.Count == 0;

    public Gstr1TableTotal TableOf(Gstr1Table table) => Tables.First(t => t.Table == table);
}

/// <summary>What GSTR-1 reported a document as, kept with a filed return so a later change can say what moved.</summary>
/// <param name="Table">The table's number, such as 4A or 7.</param>
/// <param name="PlaceOfSupply">The state code, such as 27.</param>
/// <param name="Number">The document's number as reported.</param>
/// <param name="Date">The document's date as reported.</param>
public sealed record GstDocumentFacts(string Table, string? Gstin, string PlaceOfSupply, bool ReverseCharge, IReadOnlyList<GstDocumentFactLine> Lines,
    string? Number = null, DateTime? Date = null);

/// <summary>A line of a reported document: its HSN code and rate with the value and tax, in rupees; a nil-rated, exempt or non-GST line has rate 0 and no tax.</summary>
public sealed record GstDocumentFactLine(string Hsn, decimal Rate, decimal Taxable, GstHeads Tax);
