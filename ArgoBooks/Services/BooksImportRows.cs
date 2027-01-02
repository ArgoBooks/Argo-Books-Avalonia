using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Services.BooksImport;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>How a line of the Xero or MYOB summary is drawn.</summary>
public enum BooksRowKind
{
    Heading,
    Line,
    Sub,
    Note
}

/// <summary>One line of the summary shown before a move from Xero or MYOB is written: what it is on the left and how many or how much on the right.</summary>
public sealed record BooksSummaryRow(string Label, string Value, BooksRowKind Kind)
{
    public bool IsHeading => Kind == BooksRowKind.Heading;
    public bool IsSub => Kind == BooksRowKind.Sub;
    public bool IsNote => Kind == BooksRowKind.Note;
    public bool HasValue => Value.Length > 0;
}

/// <summary>The words the Xero and MYOB import windows show, from what the readers found.</summary>
public static class BooksImportRows
{
    public static string SourceName(BooksSource source) => source == BooksSource.Xero ? "Xero" : "MYOB AccountRight";

    /// <summary>The program's short name, as it reads inside a sentence.</summary>
    public static string ShortName(BooksSource source) => source == BooksSource.Xero ? "Xero" : "MYOB";

    public static IReadOnlyList<BooksSummaryRow> Build(BooksImportSummary summary, CompanyData data, SalesTaxRulesService? rules = null)
    {
        var rows = new List<BooksSummaryRow>();
        var money = summary.Currency is { } currency ? CurrencyInfo.GetByCode(currency) : null;
        string Counted(int count, decimal total) => money != null ? $"{count} · {money.Format(total)}" : count.ToString();

        void Line(string label, string value) => rows.Add(new BooksSummaryRow(label, value, BooksRowKind.Line));
        void Sub(string label, string value) => rows.Add(new BooksSummaryRow(label, value, BooksRowKind.Sub));
        void People(string label, int added, int matched)
        {
            if (added > 0 || matched > 0)
                Line(label, added.ToString());
            if (matched > 0)
                Sub("Already in Argo Books, matched by name".Translate(), matched.ToString());
        }

        if (summary.HasAnything)
        {
            rows.Add(new BooksSummaryRow("What comes in".Translate(), string.Empty, BooksRowKind.Heading));
            People("New customers".Translate(), summary.NewCustomers, summary.MatchedCustomers);
            People("New suppliers".Translate(), summary.NewSuppliers, summary.MatchedSuppliers);
            People("New products and services".Translate(), summary.NewProducts, summary.MatchedProducts);
            if (summary.NewCategories > 0)
                Line("New categories, from your chart of accounts".Translate(), summary.NewCategories.ToString());
            if (summary.Invoices > 0)
            {
                Line("Invoices".Translate(), Counted(summary.Invoices, summary.InvoicesTotal));
                if (summary.UnpaidInvoices > 0)
                    Sub("Still unpaid".Translate(), summary.UnpaidInvoices.ToString());
            }
            if (summary.Bills > 0)
            {
                Line("Bills".Translate(), Counted(summary.Bills, summary.BillsTotal));
                if (summary.UnpaidBills > 0)
                    Sub("Still unpaid".Translate(), summary.UnpaidBills.ToString());
            }
            if (summary.MoneyOut > 0)
                Line("Money spent straight from the bank".Translate(), Counted(summary.MoneyOut, summary.MoneyOutTotal));
            if (summary.MoneyIn > 0)
                Line("Money received straight into the bank".Translate(), Counted(summary.MoneyIn, summary.MoneyInTotal));
            if (summary.OwnerEntries > 0)
                Line("Owner money".Translate(), summary.OwnerEntries.ToString());
            if (summary.OpeningBalance is { } opening && !summary.OpeningBalanceKept)
            {
                var company = CurrencyInfo.GetByCode(data.Settings.Localization.Currency);
                Line("Opening bank balance".Translate(), company.Format(opening.Amount));
                Sub("Starts on {0}".TranslateFormat(DateFormatService.Format(opening.Date)), string.Empty);
            }
        }

        if (summary.TaxMatches.Count > 0)
        {
            rows.Add(new BooksSummaryRow("How tax codes match".Translate(), string.Empty, BooksRowKind.Heading));
            var catalog = new TaxCodeCatalog(data, rules ?? SalesTaxRulesService.Shared);
            foreach (var match in summary.TaxMatches)
            {
                var name = match.CodeId != null ? catalog.Resolve(match.CodeId, DateTime.Today)?.Name : null;
                Line(name != null
                        ? $"{match.SourceCode} \u2192 {name}"
                        : "{0} → no tax code, amounts kept as they are".TranslateFormat(match.SourceCode),
                    match.Lines == 1 ? "1 line".Translate() : "{0} lines".TranslateFormat(match.Lines));
            }
        }

        var notes = new List<string>();
        if (!summary.HasAnything)
            notes.Add("Nothing in these files can be brought in.".Translate());
        if (summary.OpeningBalance != null && summary.OpeningBalanceKept)
            notes.Add("Your company already has an opening balance, so it stays as it is.".Translate());
        notes.AddRange(summary.Notes.Select(n => NoteText(n, summary.Source)));
        if (notes.Count > 0)
        {
            rows.Add(new BooksSummaryRow("Not brought in".Translate(), string.Empty, BooksRowKind.Heading));
            rows.AddRange(notes.Select(n => new BooksSummaryRow(n, string.Empty, BooksRowKind.Note)));
        }

        return rows;
    }

    /// <summary>A note about what stays behind, in plain words.</summary>
    public static string NoteText(BooksNote note, BooksSource source)
    {
        var program = ShortName(source);
        return note.Kind switch
        {
            BooksNoteKind.PayrollHistory => "Payroll history isn't imported. Keep the payroll reports from {0} for your records.".TranslateFormat(program),
            BooksNoteKind.BankReconciliation => "Bank reconciliations aren't imported, so start matching your bank from the day you move.".Translate(),
            BooksNoteKind.XeroBankTransactions => "Xero doesn't export money spent or received straight through the bank. Import your bank statement to bring those in.".Translate(),
            BooksNoteKind.NoPaymentDates => "{0} doesn't export payment dates, so a paid invoice or bill counts as paid on its own date.".TranslateFormat(program),
            BooksNoteKind.PaymentStatusUnknown => "The files don't say whether some invoices and bills ({0}) were paid, so they come in as unpaid.".TranslateFormat(note.Count),
            BooksNoteKind.CreditNotes => "Credit notes ({0}) aren't imported. Add any you still need as a refund in Argo Books.".TranslateFormat(note.Count),
            BooksNoteKind.QuotesAndOrders => "Quotes and orders ({0}) aren't imported, only finished sales and purchases.".TranslateFormat(note.Count),
            BooksNoteKind.VoidedDocuments => "Voided invoices and bills ({0}) are left out.".TranslateFormat(note.Count),
            BooksNoteKind.DraftBills => "Bills that were never approved ({0}) are left out.".TranslateFormat(note.Count),
            BooksNoteKind.Journals => "Journals between accounts other than your bank ({0}), such as depreciation, aren't imported.".TranslateFormat(note.Count),
            BooksNoteKind.JournalsNeedChart => "Journals need the chart of accounts to be read. Add that export too to bring them in.".Translate(),
            BooksNoteKind.TransactionJournals => "The transaction journal isn't imported, since it repeats the sales, purchases and payments in their own files.".Translate(),
            BooksNoteKind.OtherAccountMovements => "Payments to or from loans, tax and other accounts ({0}) aren't imported.".TranslateFormat(note.Count),
            BooksNoteKind.OtherBalances => "Balances other than your bank ({0}), such as loans or equipment, aren't imported.".TranslateFormat(note.Count),
            BooksNoteKind.BalancesNeedChart => "The trial balance needs the chart of accounts to find your bank balance. Add that export too to bring it in.".Translate(),
            BooksNoteKind.StockOnHand => "Stock levels aren't imported, so enter your stock counts in Argo Books.".Translate(),
            BooksNoteKind.Jobs => "Jobs ({0}) aren't imported.".TranslateFormat(note.Count),
            BooksNoteKind.Employees => "Employees ({0}) aren't imported. Add your staff in Argo Books if you run payroll here.".TranslateFormat(note.Count),
            BooksNoteKind.OtherLists => "Other lists ({0}), such as personal contacts, aren't imported.".TranslateFormat(note.Count),
            BooksNoteKind.UnknownFiles => "Files that aren't a {0} export ({1}) were skipped.".TranslateFormat(program, note.Count),
            BooksNoteKind.PartlyPaidBills => "Partly paid bills ({0}) come in as unpaid. Mark each one paid once the rest is settled.".TranslateFormat(note.Count),
            _ => string.Empty
        };
    }

    /// <summary>What a chosen file holds, as the line under its name says it.</summary>
    public static string KindText(BooksFileKind kind, BooksSource source) => kind switch
    {
        BooksFileKind.Accounts => "Chart of accounts".Translate(),
        BooksFileKind.Contacts => "Contacts".Translate(),
        BooksFileKind.Customers => "Customers".Translate(),
        BooksFileKind.Suppliers => "Suppliers".Translate(),
        BooksFileKind.Items => "Products and services".Translate(),
        BooksFileKind.SalesInvoices => "Invoices".Translate(),
        BooksFileKind.Bills => "Bills".Translate(),
        BooksFileKind.Journals => "Journals".Translate(),
        BooksFileKind.TrialBalance => "Trial balance".Translate(),
        BooksFileKind.SpendMoney => "Spend money".Translate(),
        BooksFileKind.ReceiveMoney => "Receive money".Translate(),
        BooksFileKind.TaxCodes => "Tax codes".Translate(),
        BooksFileKind.TransactionJournals => "Transaction journal".Translate(),
        BooksFileKind.Employees => "Employees".Translate(),
        BooksFileKind.Jobs => "Jobs".Translate(),
        BooksFileKind.OtherList => "Other list".Translate(),
        _ => "Not a {0} export Argo Books can read".TranslateFormat(ShortName(source))
    };
}
