namespace ArgoBooks.Core.Services.LedgerImport;

/// <summary>The program a books file came from.</summary>
public enum LedgerSource
{
    QuickBooksDesktop,
    Reckon,
    Tally
}

/// <summary>What an account or ledger is for, which decides what the records posted to it become.</summary>
public enum LedgerAccountKind
{
    Income,
    Expense,
    CostOfSales,
    Bank,
    Cash,
    Receivable,
    Payable,
    Tax,
    Equity,
    RoundOff,
    OtherBalance,
    NonPosting
}

/// <summary>A GST tax head, or a sales tax with no head of its own.</summary>
public enum LedgerTaxHead
{
    SalesTax,
    Cgst,
    Sgst,
    Igst,
    Cess
}

/// <summary>The kind of document a books file holds, as Argo Books records it.</summary>
public enum LedgerDocumentKind
{
    /// <summary>A sale on credit: an invoice the customer owes.</summary>
    Invoice,

    /// <summary>A sale paid there and then, which is revenue already collected.</summary>
    CashSale,

    /// <summary>A sales return or price cut against an invoice the customer owes.</summary>
    CreditNote,

    /// <summary>An extra charge against an invoice the customer owes.</summary>
    DebitNote,

    /// <summary>A purchase on credit: a bill owed to a supplier.</summary>
    Bill,

    /// <summary>A purchase paid there and then.</summary>
    Expense,

    /// <summary>A purchase return or price cut from a supplier, which is an expense below zero.</summary>
    SupplierCredit,

    /// <summary>Money received from a customer against what they owe.</summary>
    CustomerPayment,

    /// <summary>Money paid to a supplier against what the business owes.</summary>
    SupplierPayment,

    /// <summary>Income received without an invoice, such as a deposit of interest.</summary>
    OtherIncome
}

/// <summary>Everything a QuickBooks Desktop, Reckon or Tally export holds that Argo Books can bring in, read into one shape.</summary>
public sealed class LedgerFile
{
    public LedgerSource Source { get; set; }

    /// <summary>The names of the files read, for the summary.</summary>
    public List<string> FileNames { get; } = [];

    public List<LedgerAccount> Accounts { get; } = [];

    public List<LedgerContact> Customers { get; } = [];

    public List<LedgerContact> Suppliers { get; } = [];

    public List<LedgerItem> Items { get; } = [];

    public List<LedgerDocument> Documents { get; } = [];

    /// <summary>What the file holds that cannot come into Argo Books, each with the reason.</summary>
    public List<LedgerLeftOut> LeftOut { get; } = [];

    /// <summary>True when the file holds nothing at all to bring in or report.</summary>
    public bool IsEmpty => Accounts.Count == 0 && Customers.Count == 0 && Suppliers.Count == 0
                           && Items.Count == 0 && Documents.Count == 0 && LeftOut.Count == 0;

    public LedgerAccount? Account(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Accounts.FirstOrDefault(a => string.Equals(a.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public LedgerItem? Item(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Items.FirstOrDefault(i => string.Equals(i.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>An account in QuickBooks or Reckon, or a ledger in Tally.</summary>
public sealed class LedgerAccount
{
    public string Name { get; set; } = string.Empty;

    public LedgerAccountKind Kind { get; set; }

    /// <summary>The tax head of a tax ledger, when it names one.</summary>
    public LedgerTaxHead? TaxHead { get; set; }

    /// <summary>The balance it opened with, positive for a debit; zero when the file gives none.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>True for an income or expense account, which becomes a category.</summary>
    public bool IsCategory => Kind is LedgerAccountKind.Income or LedgerAccountKind.Expense or LedgerAccountKind.CostOfSales;
}

/// <summary>A customer or supplier.</summary>
public sealed class LedgerContact
{
    public string Name { get; set; } = string.Empty;

    public string? CompanyName { get; set; }

    public string? ContactPerson { get; set; }

    public string? Email { get; set; }

    public string? Phone { get; set; }

    public string? Street { get; set; }

    public string? City { get; set; }

    public string? State { get; set; }

    public string? PostalCode { get; set; }

    public string? Country { get; set; }

    /// <summary>Their GSTIN, or another tax number the file carries.</summary>
    public string? TaxNumber { get; set; }

    /// <summary>Tally's GST registration type, such as Regular, Composition, Unregistered or Consumer.</summary>
    public string? GstRegistrationType { get; set; }

    /// <summary>Their PAN, the Indian income tax number.</summary>
    public string? Pan { get; set; }

    public string? PaymentTerms { get; set; }

    public string? Notes { get; set; }

    /// <summary>What they owed or were owed when the books opened, positive for a debit, when the file gives no bills for it.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>The unpaid bills that make up the opening balance.</summary>
    public List<LedgerOpeningBill> OpeningBills { get; } = [];
}

/// <summary>One unpaid bill a customer or supplier carried into the books.</summary>
public sealed class LedgerOpeningBill
{
    public string Name { get; set; } = string.Empty;

    public DateTime? Date { get; set; }

    /// <summary>Positive for a debit: what a customer owes, or an advance paid to a supplier.</summary>
    public decimal Amount { get; set; }

    public DateTime? DueDate { get; set; }
}

/// <summary>A product, service or stock item.</summary>
public sealed class LedgerItem
{
    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsService { get; set; }

    public decimal Price { get; set; }

    public decimal Cost { get; set; }

    /// <summary>The income account its sales are posted to.</summary>
    public string? IncomeAccount { get; set; }

    /// <summary>The cost account its purchases are posted to, when they go to stock first.</summary>
    public string? CostAccount { get; set; }

    public string? Unit { get; set; }

    /// <summary>The unit quantity code GST returns count it in, such as NOS.</summary>
    public string? GstUnit { get; set; }

    public string? Hsn { get; set; }

    /// <summary>The GST rate in percent; null when the file gives none.</summary>
    public decimal? GstRate { get; set; }

    public bool IsExempt { get; set; }

    public decimal OpeningQuantity { get; set; }
}

/// <summary>An invoice, bill, payment or other document from the file.</summary>
public sealed class LedgerDocument
{
    public LedgerDocumentKind Kind { get; set; }

    public DateTime Date { get; set; }

    /// <summary>The document's number, such as an invoice number or a voucher number.</summary>
    public string Number { get; set; } = string.Empty;

    /// <summary>The other side's own number, such as the supplier's invoice number on a bill.</summary>
    public string? Reference { get; set; }

    /// <summary>The customer or supplier, when there is one.</summary>
    public string? Party { get; set; }

    public string? Memo { get; set; }

    public DateTime? DueDate { get; set; }

    public List<LedgerLine> Lines { get; } = [];

    public List<LedgerTaxLine> Taxes { get; } = [];

    /// <summary>What was added to reach a round total, negative when it was rounded down.</summary>
    public decimal RoundOff { get; set; }

    /// <summary>The total, tax included, positive.</summary>
    public decimal Total { get; set; }

    /// <summary>True when an invoice or bill was marked paid in the file itself.</summary>
    public bool MarkedPaid { get; set; }

    /// <summary>The bank, cash or card account the money moved through, when the file says.</summary>
    public string? PaidThrough { get; set; }

    /// <summary>How it was paid as the file names it, such as Check or Visa.</summary>
    public string? Method { get; set; }

    /// <summary>The bill names a payment or note is set against, each with the amount, positive.</summary>
    public List<LedgerSettlement> Settles { get; } = [];

    /// <summary>The name later payments refer to this invoice or bill by, when it differs from its number.</summary>
    public string? BillName { get; set; }

    /// <summary>True for an unpaid invoice or bill carried in from before the books began, which comes in with no tax.</summary>
    public bool IsOpening { get; set; }

    /// <summary>The GST state code or name of the place of supply.</summary>
    public string? PlaceOfSupply { get; set; }

    /// <summary>What a reader calls the document in a sentence, such as "Invoice 1042 on 7/16/2026".</summary>
    public string Label { get; set; } = string.Empty;

    public decimal Subtotal => Lines.Sum(l => l.Amount);

    public decimal TaxTotal => Taxes.Sum(t => t.Amount);
}

/// <summary>One line of a document: an item sold or bought, or an amount posted to an account.</summary>
public sealed class LedgerLine
{
    public string? Item { get; set; }

    /// <summary>The income or expense account the line is posted to.</summary>
    public string? Account { get; set; }

    public string Description { get; set; } = string.Empty;

    public decimal Quantity { get; set; } = 1;

    public decimal Rate { get; set; }

    /// <summary>The line's amount before tax.</summary>
    public decimal Amount { get; set; }

    public string? Unit { get; set; }

    public string? Hsn { get; set; }

    /// <summary>The GST or sales tax rate in percent the line is taxed at, when the file says.</summary>
    public decimal? TaxRate { get; set; }

    /// <summary>The line's own tax, when the file gives tax per line.</summary>
    public decimal? Tax { get; set; }

    /// <summary>The tax code the file names, such as Reckon's GST or FRE.</summary>
    public string? TaxCode { get; set; }
}

/// <summary>A tax charged on a document.</summary>
public sealed class LedgerTaxLine
{
    public LedgerTaxHead Head { get; set; }

    public decimal Amount { get; set; }

    public decimal? Rate { get; set; }
}

/// <summary>A bill a payment or note is set against.</summary>
public sealed record LedgerSettlement(string BillName, decimal Amount);

/// <summary>Something in the file that does not come into Argo Books, said in plain words.</summary>
public sealed record LedgerLeftOut(string What, string Reason);
