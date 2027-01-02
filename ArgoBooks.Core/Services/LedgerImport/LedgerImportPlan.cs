using ArgoBooks.Core.Models.Entities;

namespace ArgoBooks.Core.Services.LedgerImport;

/// <summary>What an import will bring in and what it will leave out, worked out before anything is written.</summary>
public sealed class LedgerImportPlan
{
    internal LedgerImportPlan(LedgerFile file) => File = file;

    public LedgerFile File { get; }

    /// <summary>The program the file came from, by its own name.</summary>
    public string ProgramName => File.Source switch
    {
        LedgerSource.Reckon => "Reckon Accounts",
        LedgerSource.Tally => "Tally",
        _ => "QuickBooks Desktop"
    };

    public int NewCategories { get; internal set; }
    public int NewCustomers { get; internal set; }
    public int MatchedCustomers { get; internal set; }
    public int NewSuppliers { get; internal set; }
    public int MatchedSuppliers { get; internal set; }
    public int NewProducts { get; internal set; }
    public int MatchedProducts { get; internal set; }

    /// <summary>What it leaves out, each with the reason in plain words.</summary>
    public List<LedgerLeftOut> LeftOut { get; } = [];

    /// <summary>The documents it brings in, opening balances first, then by date.</summary>
    internal List<LedgerDocument> Documents { get; } = [];

    internal Dictionary<string, Customer> CustomerMatches { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, Supplier> SupplierMatches { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<LedgerContact> Customers { get; } = [];
    internal List<LedgerContact> Suppliers { get; } = [];
    internal List<LedgerItem> Items { get; } = [];
    internal List<LedgerAccount> Categories { get; } = [];

    /// <summary>True when the import would bring in nothing at all.</summary>
    public bool IsEmpty => Documents.Count == 0 && NewCustomers == 0 && NewSuppliers == 0 && NewProducts == 0 && NewCategories == 0;

    /// <summary>Every date the import writes a record on, so exchange rates can be fetched before it starts.</summary>
    public List<DateTime> Dates => Documents.Select(d => d.Date.Date).Distinct().ToList();

    public int Count(params LedgerDocumentKind[] kinds) => Documents.Count(d => kinds.Contains(d.Kind));

    public decimal Total(params LedgerDocumentKind[] kinds) => Documents.Where(d => kinds.Contains(d.Kind)).Sum(d => d.Total);

    /// <summary>The summary's rows, each a heading and what the import does with it.</summary>
    public List<LedgerPlanRow> Rows(LedgerText t)
    {
        var rows = new List<LedgerPlanRow>();
        void Contacts(string title, int fresh, int matched)
        {
            if (fresh + matched == 0)
                return;
            rows.Add(new LedgerPlanRow(title, fresh + matched,
                matched > 0 ? t.Tr("{0} new, {1} already in Argo Books", fresh, matched) : t.Tr("{0} new", fresh)));
        }
        void Kinds(string title, params LedgerDocumentKind[] kinds)
        {
            var documents = Documents.Where(d => !d.IsOpening && kinds.Contains(d.Kind)).ToList();
            if (documents.Count > 0)
                rows.Add(new LedgerPlanRow(title, documents.Count, t.Tr("{0}, totalling {1}", documents.Count, t.Money(documents.Sum(d => d.Total)))));
        }

        Contacts(t.Tr("Customers"), NewCustomers, MatchedCustomers);
        Contacts(t.Tr("Suppliers"), NewSuppliers, MatchedSuppliers);
        Contacts(t.Tr("Products and services"), NewProducts, MatchedProducts);
        if (NewCategories > 0)
            rows.Add(new LedgerPlanRow(t.Tr("Categories"), NewCategories, t.Tr("{0} new, from your income and expense accounts", NewCategories)));
        Kinds(t.Tr("Invoices"), LedgerDocumentKind.Invoice, LedgerDocumentKind.DebitNote);
        Kinds(t.Tr("Sales paid on the spot"), LedgerDocumentKind.CashSale, LedgerDocumentKind.OtherIncome);
        Kinds(t.Tr("Credit notes"), LedgerDocumentKind.CreditNote);
        Kinds(t.Tr("Customer payments"), LedgerDocumentKind.CustomerPayment);
        Kinds(t.Tr("Bills"), LedgerDocumentKind.Bill);
        Kinds(t.Tr("Expenses"), LedgerDocumentKind.Expense);
        Kinds(t.Tr("Supplier credits"), LedgerDocumentKind.SupplierCredit);
        Kinds(t.Tr("Bill payments"), LedgerDocumentKind.SupplierPayment);
        var opening = Documents.Count(d => d.IsOpening);
        if (opening > 0)
            rows.Add(new LedgerPlanRow(t.Tr("Opening balances"), opening, t.Tr("{0} unpaid from before the books began, brought in as invoices and bills with no tax", opening)));
        return rows;
    }
}

/// <summary>One row of the summary shown before an import.</summary>
public sealed record LedgerPlanRow(string Title, int Count, string Detail);
