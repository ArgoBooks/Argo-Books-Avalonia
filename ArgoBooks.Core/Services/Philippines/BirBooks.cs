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
    Purchase,
    SaleReturn,
    BillPayment
}

/// <summary>A Sales or Purchase Journal row, in the columns BIR prescribes, with the zero-rated and VAT-exempt parts of its net amount.</summary>
public sealed record BirTradeRow(DateTime Date, string Tin, string Name, string Address, string Description, string Reference,
    decimal Amount, decimal Discount, decimal Vat, decimal Net, decimal ZeroRated = 0m, decimal Exempt = 0m)
{
    public decimal Vatable => Net - ZeroRated - Exempt;

    /// <summary>The customer or supplier the row is with, or null when it names none.</summary>
    public string? PartyId { get; init; }
}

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

/// <summary>The books a Philippine business keeps in its CAS, in double entry and in pesos: the four special journals, the General Journal and the General Ledger.</summary>
public sealed class BirBooks
{
    public static readonly BirAccount Cash = new("1010", "Cash in Bank");
    public static readonly BirAccount Receivable = new("1100", "Accounts Receivable");
    public static readonly BirAccount Payable = new("2010", "Accounts Payable");
    public static readonly BirAccount SalesReturns = new("4020", "Sales Returns and Allowances");
    public static readonly BirAccount Withholding = new("1150", "Creditable Withholding Tax");
    public static readonly BirAccount InputTax = new("1200", "Input Tax");
    public static readonly BirAccount OutputTax = new("2100", "Output Tax");
    public static readonly BirAccount Revenue = new("4010", "Service Revenue");
    public static readonly BirAccount OtherExpenses = new("5990", "Other Expenses");
    public static readonly BirAccount WithholdingPayable = new("2150", "Withholding Tax Payable - Expanded");

    private readonly CompanyData _data;
    private readonly BirPesos _pesos = new();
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

    /// <summary>True when a record is still waiting for its exchange rate, so it counts as 0 pesos for now.</summary>
    public bool Pending => _pesos.Pending;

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

    /// <summary>The tax the customer withholds from an invoice, as saved on it, in the invoice's currency.</summary>
    public static decimal WithheldOn(Invoice invoice) => invoice.BirCwt?.Tax ?? 0m;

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

    private static string NameOf(Customer? customer) => customer?.CompanyName is { Length: > 0 } company ? company : customer?.Name ?? string.Empty;

    private void Build()
    {
        foreach (Invoice invoice in _data.Invoices.Where(i => InPeriod(i.IssueDate) && BirVoids.IsPosted(i)).OrderBy(i => i.IssueDate).ThenBy(i => i.InvoiceNumber))
        {
            Customer? customer = _data.GetCustomer(invoice.CustomerId);
            BirSaleSplit split = BirSales.Split(_data, invoice).In(a => _pesos.Of(invoice, a));
            string name = NameOf(customer);
            string description = invoice.LineItems.FirstOrDefault()?.Description ?? "Services";
            AddSale(invoice.IssueDate, customer, name, description, invoice.InvoiceNumber, split, Receivable, $"Service invoice to {name}", invoice.Id);
        }

        foreach (Revenue sale in BirSales.WithoutInvoice(_data).Where(r => InPeriod(r.Date)).OrderBy(r => r.Date).ThenBy(r => r.ReferenceNumber, StringComparer.Ordinal))
        {
            Customer? customer = _data.GetCustomer(sale.CustomerId ?? string.Empty);
            BirSaleSplit split = BirSales.Split(_data, sale).In(a => _pesos.Of(sale, a));
            string name = NameOf(customer);
            string reference = string.IsNullOrWhiteSpace(sale.ReferenceNumber) ? sale.Id : sale.ReferenceNumber;
            AddSale(sale.Date, customer, name, sale.Description, reference, split, Cash, $"Cash sale, {sale.Description}", sale.Id);
        }

        foreach (Payment payment in _data.Payments.Where(p => !p.IsRefund && !p.IsCreditNote && InPeriod(p.Date) && p.Amount > 0).OrderBy(p => p.Date).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            if (_data.Invoices.FirstOrDefault(i => i.Id == payment.InvoiceId) is not { } invoice)
                continue;
            string name = NameOf(_data.GetCustomer(payment.CustomerId.Length > 0 ? payment.CustomerId : invoice.CustomerId));
            decimal share = BirSales.WithheldByCollection(_data, invoice).GetValueOrDefault(payment.Id);
            decimal cash = _pesos.Of(payment, payment.Amount);
            decimal withheld = _pesos.Of(payment, share);
            string reference = string.IsNullOrWhiteSpace(payment.ReferenceNumber) ? $"CR-{payment.Date:MMdd}" : payment.ReferenceNumber!;
            string description = $"Collection on {invoice.InvoiceNumber}";
            Receipts.Add(new BirReceiptRow(payment.Date, reference, name, description, cash, withheld, cash + withheld));
            List<BirPosting> postings = [new BirPosting(Cash, cash, 0m)];
            if (withheld != 0)
                postings.Add(new BirPosting(Withholding, withheld, 0m));
            postings.Add(new BirPosting(Receivable, 0m, cash + withheld));
            Entries.Add(new BirEntry(payment.Date, reference, $"{description} from {name}", postings, BirEntryKind.Receipt, payment.Id));
        }

        foreach (Payment payment in _data.Payments.Where(p => (p.IsRefund || (p.IsCreditNote && !p.IsBadDebt)) && InPeriod(p.Date) && p.Amount != 0).OrderBy(p => p.Date).ThenBy(p => p.Id, StringComparer.Ordinal))
            AddReturn(payment);

        foreach (Expense purchase in _data.Expenses.Where(e => InPeriod(e.Date)).OrderBy(e => e.Date).ThenBy(e => e.ReferenceNumber))
        {
            Supplier? supplier = _data.GetSupplier(purchase.SupplierId ?? string.Empty);
            decimal total = _pesos.Of(purchase, purchase.Total);
            decimal vat = _pesos.Of(purchase, purchase.TaxAmount);
            decimal net = total - vat;
            BirAccount account = ExpenseAccount(purchase);
            string name = supplier?.Name ?? purchase.Description;
            string reference = string.IsNullOrWhiteSpace(purchase.ReferenceNumber) ? purchase.Id : purchase.ReferenceNumber;
            Purchases.Add(new BirTradeRow(purchase.Date, FormatTin(supplier?.TaxNumber), name, AddressOf(supplier?.Address), purchase.Description, reference,
                total, 0m, vat, net, Exempt: vat == 0 ? net : 0m));
            decimal withheld = _pesos.Of(purchase, purchase.BirEwt?.Tax ?? 0m);
            bool paidNow = purchase.CashDate is { } paid && paid.Date == purchase.Date.Date;
            if (paidNow)
                Disbursements.Add(new BirDisbursementRow(purchase.Date, reference, name, purchase.Description, total - withheld, account, net, vat, withheld));
            List<BirPosting> postings = [new BirPosting(account, net, 0m)];
            if (vat != 0)
                postings.Add(new BirPosting(InputTax, vat, 0m));
            if (withheld != 0)
                postings.Add(new BirPosting(WithholdingPayable, 0m, withheld));
            postings.Add(new BirPosting(paidNow ? Cash : Payable, 0m, total - withheld));
            Entries.Add(new BirEntry(purchase.Date, reference, $"{purchase.Description}, {name}", postings, BirEntryKind.Purchase, purchase.Id));
        }

        foreach (Expense bill in _data.Expenses.Where(e => e.IsBill && e.PaidDate is { } paid && paid.Date != e.Date.Date && InPeriod(paid)).OrderBy(e => e.PaidDate))
        {
            string name = _data.GetSupplier(bill.SupplierId ?? string.Empty)?.Name ?? bill.Description;
            string reference = string.IsNullOrWhiteSpace(bill.ReferenceNumber) ? bill.Id : bill.ReferenceNumber;
            decimal owed = _pesos.Of(bill, bill.Total) - _pesos.Of(bill, bill.BirEwt?.Tax ?? 0m);
            DateTime paidOn = bill.PaidDate!.Value.Date;
            Disbursements.Add(new BirDisbursementRow(paidOn, reference, name, $"Payment of {reference}", owed, Payable, owed, 0m));
            Entries.Add(new BirEntry(paidOn, reference, $"Payment of {reference}, {name}", [new BirPosting(Payable, owed, 0m), new BirPosting(Cash, 0m, owed)],
                BirEntryKind.BillPayment, bill.Id));
        }

        Entries.Sort((a, b) => a.Date != b.Date ? a.Date.CompareTo(b.Date) : string.CompareOrdinal(a.Reference, b.Reference));
    }

    private void AddSale(DateTime date, Customer? customer, string name, string description, string reference, BirSaleSplit split, BirAccount debit, string text, string recordId)
    {
        decimal gross = split.Net + split.Vat;
        Sales.Add(new BirTradeRow(date, FormatTin(customer?.TaxNumber), name, AddressOf(customer?.Address), description, reference,
            gross, 0m, split.Vat, split.Net, split.ZeroRated, split.Exempt) { PartyId = customer?.Id });
        List<BirPosting> postings = [new BirPosting(debit, gross, 0m), new BirPosting(Revenue, 0m, split.Net)];
        if (split.Vat != 0)
            postings.Add(new BirPosting(OutputTax, 0m, split.Vat));
        Entries.Add(new BirEntry(date, reference, text, postings, BirEntryKind.Sale, recordId));
    }

    /// <summary>A credit note or refund: a negative Sales Journal row, with the sale's VAT taken back, against what the customer owes or the cash returned.</summary>
    private void AddReturn(Payment payment)
    {
        Invoice? invoice = _data.Invoices.FirstOrDefault(i => i.Id == payment.InvoiceId);
        Revenue? sale = invoice == null ? _data.Revenues.FirstOrDefault(r => r.Id == payment.RevenueId) : null;
        decimal total = invoice?.Total ?? sale?.Total ?? 0m;
        if (total == 0 || (invoice != null && !BirVoids.IsPosted(invoice)))
            return;
        BirSaleSplit whole = invoice != null ? BirSales.Split(_data, invoice) : BirSales.Split(_data, sale!);
        BirSaleSplit split = whole.Times(Math.Abs(payment.Amount) / total).In(a => _pesos.Of(payment, a));
        Customer? customer = _data.GetCustomer(payment.CustomerId.Length > 0 ? payment.CustomerId : invoice?.CustomerId ?? sale?.CustomerId ?? string.Empty);
        string name = NameOf(customer);
        string reference = string.IsNullOrWhiteSpace(payment.ReferenceNumber) ? payment.Id : payment.ReferenceNumber!;
        string of = invoice?.InvoiceNumber ?? sale?.ReferenceNumber ?? string.Empty;
        string what = payment.IsRefund ? $"Refund on {of}" : $"Credit note on {of}";
        decimal gross = split.Net + split.Vat;
        Sales.Add(new BirTradeRow(payment.Date, FormatTin(customer?.TaxNumber), name, AddressOf(customer?.Address), what, reference,
            -gross, 0m, -split.Vat, -split.Net, -split.ZeroRated, -split.Exempt) { PartyId = customer?.Id });
        List<BirPosting> postings = [new BirPosting(SalesReturns, split.Net, 0m)];
        if (split.Vat != 0)
            postings.Add(new BirPosting(OutputTax, split.Vat, 0m));
        postings.Add(new BirPosting(payment.IsRefund ? Cash : Receivable, 0m, gross));
        if (payment.IsRefund)
            Disbursements.Add(new BirDisbursementRow(payment.Date, reference, name, what, gross, SalesReturns, gross, 0m));
        Entries.Add(new BirEntry(payment.Date, reference, $"{what}, {name}", postings, BirEntryKind.SaleReturn, payment.Id));
    }
}
