namespace ArgoBooks.Core.Services.BooksImport;

/// <summary>The accounting program a set of exports came from.</summary>
public enum BooksSource
{
    Xero,
    Myob
}

/// <summary>What one chosen export file holds.</summary>
public enum BooksFileKind
{
    Unknown,
    Accounts,
    Contacts,
    Customers,
    Suppliers,
    Items,
    SalesInvoices,
    Bills,
    Journals,
    TrialBalance,
    SpendMoney,
    ReceiveMoney,
    TaxCodes,
    TransactionJournals,
    Employees,
    Jobs,
    OtherList
}

/// <summary>Where an account sits in the books, which decides what a line posted to it becomes.</summary>
public enum BooksAccountClass
{
    Unknown,
    Bank,
    Income,
    Expense,
    Equity,
    OtherAsset,
    Liability
}

/// <summary>An account from the chart of accounts.</summary>
public sealed record BooksAccount(string Code, string Name, BooksAccountClass Class, string? TaxCode, bool Inactive = false);

/// <summary>A customer or supplier card.</summary>
public sealed class BooksContact
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Street { get; set; } = "";
    public string City { get; set; } = "";
    public string Region { get; set; } = "";
    public string PostalCode { get; set; } = "";
    public string Country { get; set; } = "";
    public string TaxNumber { get; set; } = "";
    public string ContactPerson { get; set; } = "";
    public string Website { get; set; } = "";
    public string Notes { get; set; } = "";
    public bool Inactive { get; set; }

    /// <summary>True when the file says which side the contact is on, so its transactions do not decide it.</summary>
    public bool SideKnown { get; set; }

    public bool IsCustomer { get; set; }
    public bool IsSupplier { get; set; }

    /// <summary>Hints from the card's default sales or purchase settings, used only when no file or transaction settles the side.</summary>
    public bool LooksLikeCustomer { get; set; }
    public bool LooksLikeSupplier { get; set; }
}

/// <summary>A product or service from the items list.</summary>
public sealed class BooksItem
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal? SalePrice { get; set; }
    public decimal? CostPrice { get; set; }
    public string? SalesAccount { get; set; }
    public string? PurchaseAccount { get; set; }
    public bool Sells { get; set; }
    public bool Buys { get; set; }
    public bool Stocked { get; set; }
    public bool Inactive { get; set; }
}

/// <summary>One line of an invoice, bill or bank entry.</summary>
public sealed class BooksLine
{
    public string? ItemCode { get; set; }
    public string? AccountCode { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }

    /// <summary>The line's amount after its discount, holding the tax only when the document's prices do.</summary>
    public decimal Amount { get; set; }

    public decimal Tax { get; set; }
    public string? TaxCode { get; set; }
}

/// <summary>How far along an invoice or bill is, which decides whether it comes in at all.</summary>
public enum BooksDocumentState
{
    Open,
    Draft,
    Void,
    CreditNote,
    QuoteOrOrder
}

/// <summary>An invoice or a bill with its lines.</summary>
public sealed class BooksDocument
{
    public bool IsSale { get; set; }
    public string Number { get; set; } = "";
    public string ContactName { get; set; } = "";
    public DateTime Date { get; set; }
    public DateTime? DueDate { get; set; }
    public string Reference { get; set; } = "";
    public bool PricesIncludeTax { get; set; }
    public List<BooksLine> Lines { get; } = [];
    public decimal Freight { get; set; }
    public decimal FreightTax { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }

    /// <summary>How much is paid, or null when the export does not say.</summary>
    public decimal? AmountPaid { get; set; }

    public string? Currency { get; set; }
    public BooksDocumentState State { get; set; }
}

/// <summary>Money paid out of or into a bank account straight to other accounts, with no invoice or bill.</summary>
public sealed class BooksMoneyEntry
{
    public bool MoneyIn { get; set; }
    public DateTime Date { get; set; }
    public string ContactName { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Memo { get; set; } = "";

    /// <summary>Lines whose amounts leave the tax out.</summary>
    public List<BooksLine> Lines { get; } = [];

    public string? Currency { get; set; }
}

/// <summary>The money in the business's bank accounts on a day, which the company's own opening balance can start from.</summary>
public sealed record BooksOpeningBalance(decimal Amount, DateTime Date, int Accounts);

/// <summary>Something the exports hold that does not come across, said in plain words by the window that shows it.</summary>
public enum BooksNoteKind
{
    PayrollHistory,
    BankReconciliation,
    NoPaymentDates,
    PaymentStatusUnknown,
    CreditNotes,
    QuotesAndOrders,
    VoidedDocuments,
    DraftBills,
    Journals,
    JournalsNeedChart,
    TransactionJournals,
    OtherAccountMovements,
    OtherBalances,
    BalancesNeedChart,
    StockOnHand,
    Jobs,
    Employees,
    OtherLists,
    UnknownFiles,
    PartlyPaidBills,
    XeroBankTransactions
}

/// <summary>A note about what does not come across, with how many records it covers when that is known.</summary>
public sealed record BooksNote(BooksNoteKind Kind, int Count = 0);

/// <summary>Everything read from one program's exports, before any of it is written to the company.</summary>
public sealed class BooksExport
{
    public BooksSource Source { get; init; }
    public List<BooksAccount> Accounts { get; } = [];
    public List<BooksContact> Contacts { get; } = [];
    public List<BooksItem> Items { get; } = [];
    public List<BooksDocument> Documents { get; } = [];
    public List<BooksMoneyEntry> Money { get; } = [];
    public BooksOpeningBalance? OpeningBalance { get; set; }

    /// <summary>The rates of the program's own tax codes, by code, when its tax code list was exported.</summary>
    public Dictionary<string, decimal> TaxRates { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<BooksNote> Notes { get; } = [];

    /// <summary>The account with the code, or null.</summary>
    public BooksAccount? Account(string? code) =>
        string.IsNullOrWhiteSpace(code) ? null : Accounts.FirstOrDefault(a => string.Equals(a.Code, AccountCode(code), StringComparison.OrdinalIgnoreCase));

    /// <summary>An account code as it is stored, with MYOB's optional separator after the first digit left out.</summary>
    public string AccountCode(string code)
    {
        var trimmed = code.Trim();
        return Source == BooksSource.Myob ? new string(trimmed.Where(char.IsDigit).ToArray()) : trimmed;
    }

    /// <summary>Where an account sits: from the chart when it was exported, and for MYOB from the first digit of its number, which MYOB fixes by the kind of account.</summary>
    public BooksAccountClass ClassOf(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return BooksAccountClass.Unknown;
        if (Account(code) is { } account)
            return account.Class;
        return Source == BooksSource.Myob ? MyobClass(AccountCode(code), isBank: false) : BooksAccountClass.Unknown;
    }

    /// <summary>The kind of a MYOB account from its number: 1 assets, 2 liabilities, 3 equity, 4 and 8 income, 5, 6 and 9 costs and expenses.</summary>
    internal static BooksAccountClass MyobClass(string digits, bool isBank) => digits.FirstOrDefault() switch
    {
        '1' => isBank ? BooksAccountClass.Bank : BooksAccountClass.OtherAsset,
        '2' => BooksAccountClass.Liability,
        '3' => BooksAccountClass.Equity,
        '4' or '8' => BooksAccountClass.Income,
        '5' or '6' or '9' => BooksAccountClass.Expense,
        _ => BooksAccountClass.Unknown
    };

    /// <summary>Adds to the count of a note, or adds the note.</summary>
    public void Note(BooksNoteKind kind, int count = 0)
    {
        var index = Notes.FindIndex(n => n.Kind == kind);
        if (index < 0)
            Notes.Add(new BooksNote(kind, count));
        else
            Notes[index] = Notes[index] with { Count = Notes[index].Count + count };
    }
}
