using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>An account in the books BIR asks a CAS to keep, with its code.</summary>
public sealed record BirAccount(string Code, string Title)
{
    public override string ToString() => $"{Code} {Title}";
}

/// <summary>One line of a journal entry: the account it posts to and its debit or credit.</summary>
public sealed record BirPosting(BirAccount Account, decimal Debit, decimal Credit);

/// <summary>One journal entry worked out from a record, in double entry, as the General Journal and General Ledger print it.</summary>
public sealed record BirEntry(DateTime Date, string Reference, string Description, IReadOnlyList<BirPosting> Postings, BirEntryKind Kind, string RecordId);

public enum BirEntryKind
{
    Sale,
    Receipt,
    Purchase
}

/// <summary>A Sales or Purchase Journal row, in the columns BIR prescribes.</summary>
public sealed record BirTradeRow(DateTime Date, string Tin, string Name, string Address, string Description, string Reference,
    decimal Amount, decimal Discount, decimal Vat, decimal Net);

/// <summary>A Cash Receipts Journal row.</summary>
public sealed record BirReceiptRow(DateTime Date, string Reference, string Customer, string Description, decimal Cash, decimal Withheld, decimal Receivable);

/// <summary>A Cash Disbursements Journal row, with any expanded withholding tax kept back from the payee.</summary>
public sealed record BirDisbursementRow(DateTime Date, string Reference, string Payee, string Description, decimal Cash, BirAccount Account, decimal Expense, decimal InputTax,
    decimal Withheld = 0m);

/// <summary>A General Ledger line, with the account's balance after it.</summary>
public sealed record BirLedgerRow(DateTime Date, string Reference, string Description, decimal Debit, decimal Credit, decimal Balance);

/// <summary>One account's page in the General Ledger.</summary>
public sealed record BirLedgerAccount(BirAccount Account, decimal Opening, IReadOnlyList<BirLedgerRow> Rows)
{
    public decimal Closing => Rows.Count > 0 ? Rows[^1].Balance : Opening;
}

/// <summary>
/// The books a Philippine business keeps in its CAS, worked out in double entry from its sales, payments and purchases: the Sales, Purchase,
/// Cash Receipts and Cash Disbursements Journals, the General Journal and the General Ledger.
/// </summary>
public sealed class BirBooks
{
    public static readonly BirAccount Cash = new("1010", "Cash in Bank");
    public static readonly BirAccount Receivable = new("1100", "Accounts Receivable");
    public static readonly BirAccount Withholding = new("1150", "Creditable Withholding Tax");
    public static readonly BirAccount InputTax = new("1200", "Input Tax");
    public static readonly BirAccount OutputTax = new("2100", "Output Tax");
    public static readonly BirAccount Revenue = new("4010", "Service Revenue");
    public static readonly BirAccount OtherExpenses = new("5990", "Other Expenses");
    public static readonly BirAccount WithholdingPayable = new("2150", "Withholding Tax Payable - Expanded");

    private readonly CompanyData _data;
    private readonly Dictionary<string, BirAccount> _expenseAccounts = new(StringComparer.Ordinal);

    public BirBooks(CompanyData data, DateTime from, DateTime to)
    {
        _data = data;
        From = from.Date;
        To = to.Date;
        Build();
    }

    public DateTime From { get; }
    public DateTime To { get; }

    public List<BirEntry> Entries { get; } = [];
    public List<BirTradeRow> Sales { get; } = [];
    public List<BirTradeRow> Purchases { get; } = [];
    public List<BirReceiptRow> Receipts { get; } = [];
    public List<BirDisbursementRow> Disbursements { get; } = [];

    /// <summary>The General Ledger: every account with a posting in the period, in code order, each from its balance before the period.</summary>
    public IReadOnlyList<BirLedgerAccount> Ledger()
    {
        var before = new BirBooks(_data, DateTime.MinValue.AddDays(1), From.AddDays(-1));
        var opening = before.Entries.SelectMany(e => e.Postings).GroupBy(p => p.Account.Code).ToDictionary(g => g.Key, g => g.Sum(p => p.Debit - p.Credit));
        return Entries.SelectMany(e => e.Postings.Select(p => (Entry: e, Posting: p)))
            .GroupBy(x => x.Posting.Account.Code)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g =>
            {
                decimal balance = opening.GetValueOrDefault(g.Key);
                var start = balance;
                var rows = g.OrderBy(x => x.Entry.Date).ThenBy(x => x.Entry.Reference, StringComparer.Ordinal).Select(x =>
                {
                    balance += x.Posting.Debit - x.Posting.Credit;
                    return new BirLedgerRow(x.Entry.Date, x.Entry.Reference, x.Entry.Description, x.Posting.Debit, x.Posting.Credit, balance);
                }).ToList();
                return new BirLedgerAccount(g.First().Posting.Account, start, rows);
            }).ToList();
    }

    /// <summary>The share of a customer's invoice it withholds as creditable tax, such as 0.02, or 0 when it withholds none.</summary>
    public static decimal WithholdingRate(CompanyData data, string? customerId) =>
        data.Settings.Company.Philippines?.WithholdingCustomers.FirstOrDefault(w => w.CustomerId == customerId)?.Percent / 100m ?? 0m;

    /// <summary>The tax a customer withholds from an invoice: the rate on the amount before VAT.</summary>
    public static decimal WithheldOn(CompanyData data, Invoice invoice) =>
        Math.Round((invoice.Total - invoice.TaxAmount) * WithholdingRate(data, invoice.CustomerId), 2, MidpointRounding.AwayFromZero);

    /// <summary>A TIN with its branch code, written as BIR prints it: 008-456-219-00000.</summary>
    public static string FormatTin(string? tin, string? branch = null)
    {
        string digits = new((tin ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (digits.Length < 9)
            return tin?.Trim() ?? string.Empty;
        string branchDigits = new((branch ?? (digits.Length > 9 ? digits[9..] : "00000")).Where(char.IsAsciiDigit).ToArray());
        return $"{digits[..3]}-{digits[3..6]}-{digits[6..9]}-{branchDigits.PadLeft(5, '0')[..5]}";
    }

    private bool InPeriod(DateTime date) => date.Date >= From && date.Date <= To;

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    private static string AddressOf(Models.Common.Address? address) =>
        address == null ? string.Empty : string.Join(", ", new[] { address.Street, address.City }.Where(p => !string.IsNullOrWhiteSpace(p)));

    private BirAccount ExpenseAccount(Expense purchase)
    {
        string? categoryId = purchase.LineItems.Select(l => _data.GetProduct(l.ProductId ?? string.Empty)?.CategoryId).FirstOrDefault(id => id != null);
        if (categoryId == null || _data.GetCategory(categoryId) is not { } category)
            return OtherExpenses;
        if (!_expenseAccounts.TryGetValue(category.Id, out BirAccount? account))
        {
            var expenseCategories = _data.Categories.Where(c => c.Type == Enums.CategoryType.Expense).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
            int index = expenseCategories.FindIndex(c => c.Id == category.Id);
            account = new BirAccount((5010 + 10 * Math.Max(0, index)).ToString(System.Globalization.CultureInfo.InvariantCulture), category.Name);
            _expenseAccounts[category.Id] = account;
        }

        return account;
    }

    private void Build()
    {
        foreach (Invoice invoice in _data.Invoices.Where(i => InPeriod(i.IssueDate) && i.Status is not (Enums.InvoiceStatus.Draft or Enums.InvoiceStatus.Cancelled)).OrderBy(i => i.IssueDate).ThenBy(i => i.InvoiceNumber))
        {
            Customer? customer = _data.GetCustomer(invoice.CustomerId);
            decimal vat = Cents(invoice.TaxAmount);
            decimal net = Cents(invoice.Total - invoice.TaxAmount);
            string name = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? string.Empty;
            string description = invoice.LineItems.FirstOrDefault()?.Description ?? "Services";
            Sales.Add(new BirTradeRow(invoice.IssueDate, FormatTin(customer?.TaxNumber), name, AddressOf(customer?.Address), description, invoice.InvoiceNumber,
                Cents(invoice.Total), 0m, vat, net));
            Entries.Add(new BirEntry(invoice.IssueDate, invoice.InvoiceNumber, $"Service invoice to {name}",
            [
                new BirPosting(Receivable, Cents(invoice.Total), 0m),
                new BirPosting(Revenue, 0m, net),
                new BirPosting(OutputTax, 0m, vat)
            ], BirEntryKind.Sale, invoice.Id));
        }

        foreach (Payment payment in _data.Payments.Where(p => !p.IsRefund && !p.IsCreditNote && InPeriod(p.Date) && p.Amount > 0).OrderBy(p => p.Date))
        {
            Invoice? invoice = _data.Invoices.FirstOrDefault(i => i.Id == payment.InvoiceId);
            Customer? customer = _data.GetCustomer(payment.CustomerId.Length > 0 ? payment.CustomerId : invoice?.CustomerId ?? string.Empty);
            string name = customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? string.Empty;
            decimal withheld = 0m;
            if (invoice != null && WithheldOn(_data, invoice) is > 0 and var full)
            {
                decimal due = invoice.Total - full;
                withheld = due > 0 ? Cents(full * Math.Min(1m, payment.Amount / due)) : 0m;
            }

            decimal cash = Cents(payment.Amount);
            string reference = string.IsNullOrWhiteSpace(payment.ReferenceNumber) ? $"CR-{payment.Date:MMdd}" : payment.ReferenceNumber!;
            string description = invoice != null ? $"Collection on {invoice.InvoiceNumber}" : "Collection";
            Receipts.Add(new BirReceiptRow(payment.Date, reference, name, description, cash, withheld, cash + withheld));
            List<BirPosting> postings = [new BirPosting(Cash, cash, 0m)];
            if (withheld != 0)
                postings.Add(new BirPosting(Withholding, withheld, 0m));
            postings.Add(new BirPosting(Receivable, 0m, cash + withheld));
            Entries.Add(new BirEntry(payment.Date, reference, $"{description} from {name}", postings, BirEntryKind.Receipt, payment.Id));
        }

        foreach (Expense purchase in _data.Expenses.Where(e => InPeriod(e.Date)).OrderBy(e => e.Date).ThenBy(e => e.ReferenceNumber))
        {
            Supplier? supplier = _data.GetSupplier(purchase.SupplierId ?? string.Empty);
            decimal vat = Cents(purchase.TaxAmount);
            decimal total = Cents(purchase.Total);
            decimal net = total - vat;
            BirAccount account = ExpenseAccount(purchase);
            string name = supplier?.Name ?? purchase.Description;
            string reference = string.IsNullOrWhiteSpace(purchase.ReferenceNumber) ? purchase.Id : purchase.ReferenceNumber;
            Purchases.Add(new BirTradeRow(purchase.Date, FormatTin(supplier?.TaxNumber), name, AddressOf(supplier?.Address), purchase.Description, reference,
                total, 0m, vat, net));
            decimal withheld = Cents(purchase.BirEwt?.Tax ?? 0m);
            Disbursements.Add(new BirDisbursementRow(purchase.Date, reference, name, purchase.Description, total - withheld, account, net, vat, withheld));
            List<BirPosting> postings = [new BirPosting(account, net, 0m)];
            if (vat != 0)
                postings.Add(new BirPosting(InputTax, vat, 0m));
            if (withheld != 0)
                postings.Add(new BirPosting(WithholdingPayable, 0m, withheld));
            postings.Add(new BirPosting(Cash, 0m, total - withheld));
            Entries.Add(new BirEntry(purchase.Date, reference, $"{purchase.Description}, {name}", postings, BirEntryKind.Purchase, purchase.Id));
        }

        Entries.Sort((a, b) => a.Date != b.Date ? a.Date.CompareTo(b.Date) : string.CompareOrdinal(a.Reference, b.Reference));
    }
}
