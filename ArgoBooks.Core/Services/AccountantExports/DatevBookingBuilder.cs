using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>One DATEV booking of a money or personal account against a contra account, with Credit true when the account is credited (H).</summary>
public sealed record DatevBooking(DateTime Date, decimal Amount, bool Credit, string Account, string ContraAccount, string TaxKey, string Document, string Text);

/// <summary>A customer or supplier with the personal account their bookings use.</summary>
public sealed record DatevContact(string Account, bool IsCustomer, string Name, bool IsCompany, string Email, string Phone, string Website, Address Address);

/// <summary>An account the bookings use, as the owner sees it: the key their pick is kept under, the name it has in Argo Books, and the DATEV account it books to.</summary>
public sealed record DatevAccountUse(string Key, string Name, string Number, bool IsCategory);

/// <summary>What a DATEV export of one period holds.</summary>
public sealed record DatevExport(
    IReadOnlyList<DatevBooking> Bookings, IReadOnlyList<DatevContact> Contacts, IReadOnlyList<DatevAccountUse> Accounts, int WaitingForRates);

/// <summary>A period's records as DATEV bookings, leaving depreciation to the tax adviser's asset accounting in DATEV.</summary>
public sealed class DatevBookingBuilder
{
    public const string WalkInCustomerAccount = "10000";
    public const string WalkInSupplierAccount = "70000";

    private readonly CompanyData _data;
    private readonly DateTime _start;
    private readonly DateTime _end;
    private readonly DatevChart _chart;
    private readonly IReadOnlyDictionary<string, string>? _chosen;
    private readonly string _currency;
    private readonly List<DatevBooking> _bookings = [];
    private readonly Dictionary<string, DatevAccountUse> _accounts = [];
    private readonly Dictionary<string, string> _customerAccounts;
    private readonly Dictionary<string, string> _supplierAccounts;
    private readonly HashSet<string> _usedPersonalAccounts = [];
    private int _waiting;

    public DatevBookingBuilder(CompanyData data, DateTime start, DateTime end, DatevChart chart, IReadOnlyDictionary<string, string>? chosen = null)
    {
        _data = data;
        _start = start.Date;
        _end = end.Date;
        _chart = chart;
        _chosen = chosen;
        _currency = string.IsNullOrEmpty(data.Settings.Localization.Currency) ? "EUR" : data.Settings.Localization.Currency;
        _customerAccounts = PersonalAccounts(data.Customers.Select(c => c.Id), 10000, 69999);
        _supplierAccounts = PersonalAccounts(data.Suppliers.Select(s => s.Id), 70000, 99999);
    }

    /// <summary>The account a key books to: the owner's pick when it is a valid number, otherwise the chart's default.</summary>
    public static string AccountFor(DatevChart chart, string key, string name, IReadOnlyDictionary<string, string>? chosen) =>
        chosen != null && chosen.TryGetValue(key, out var number) && DatevCharts.IsValidNumber(number)
            ? number
            : DatevCharts.DefaultFor(chart, key, name);

    public DatevExport Build()
    {
        AddRevenues();
        AddPayments();
        AddExpenses();
        AddOwnerMoney();
        AddLoans();
        AddSalesTaxPayments();
        AddAssetSales();

        var bookings = _bookings
            .OrderBy(b => b.Date)
            .ThenBy(b => b.Document, StringComparer.Ordinal)
            .ToList();
        var accounts = _accounts.Values
            .OrderBy(a => a.IsCategory)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        return new DatevExport(bookings, Contacts(), accounts, _waiting);
    }

    private bool InPeriod(DateTime date) => date.Date >= _start && date.Date <= _end;

    /// <summary>An amount in the company's currency at the rate on its own date, or null while that rate is missing.</summary>
    private decimal? Money(decimal amount, string? currency, DateTime date)
    {
        var converted = DisplayCurrency.FromNative(amount, string.IsNullOrEmpty(currency) ? "USD" : currency, _currency, date.Date);
        if (converted == null)
            _waiting++;
        return converted is { } value ? Math.Round(value, 2, MidpointRounding.AwayFromZero) : null;
    }

    private string Account(string key, string name)
    {
        if (!_accounts.TryGetValue(key, out var use))
        {
            use = new DatevAccountUse(key, name, AccountFor(_chart, key, name, _chosen), key.Contains(':'));
            _accounts[key] = use;
        }
        return use.Number;
    }

    private string Bank => Account(DatevAccountKeys.Bank, "Bank");

    private string Debtor(string? customerId)
    {
        var account = !string.IsNullOrEmpty(customerId) && _customerAccounts.TryGetValue(customerId, out var number) ? number : WalkInCustomerAccount;
        _usedPersonalAccounts.Add(account);
        return account;
    }

    private string Creditor(string? supplierId)
    {
        var account = !string.IsNullOrEmpty(supplierId) && _supplierAccounts.TryGetValue(supplierId, out var number) ? number : WalkInSupplierAccount;
        _usedPersonalAccounts.Add(account);
        return account;
    }

    private void Book(DateTime date, decimal amount, bool credit, string account, string contra, string taxKey, string document, string text)
    {
        var rounded = Math.Round(amount, 2, MidpointRounding.AwayFromZero);
        if (rounded == 0)
            return;
        // DATEV takes only positive amounts, so a negative one is the same booking on the other side.
        if (rounded < 0)
        {
            rounded = -rounded;
            credit = !credit;
        }
        _bookings.Add(new DatevBooking(date.Date, rounded, credit, account, contra, taxKey, document, text));
    }

    /// <summary>DATEV's BU key for German VAT at <paramref name="ratePercent"/>: 3 and 2 for tax on sales at 19% and 7%, 9 and 8 for tax on purchases.</summary>
    public static string TaxKey(decimal ratePercent, bool onSales) => Math.Round(ratePercent, 2) switch
    {
        19m => onSales ? "3" : "9",
        7m => onSales ? "2" : "8",
        _ => ""
    };

    private string CategoryIdOf(string? productId)
    {
        var categoryId = string.IsNullOrEmpty(productId) ? null : _data.GetProduct(productId)?.CategoryId;
        return !string.IsNullOrEmpty(categoryId) && _data.GetCategory(categoryId) != null ? categoryId : "";
    }

    private string CategoryName(string categoryId) =>
        _data.GetCategory(categoryId)?.Name is { Length: > 0 } name ? name : "Uncategorized";

    /// <summary>A transaction's gross amount shared over its lines in cents, with the last line taking what rounding leaves, and each share's VAT rate in percent.</summary>
    private static List<(LineItem? Line, decimal Amount, decimal RatePercent)> Shares(Transaction transaction, decimal gross)
    {
        var lines = transaction.LineItems;
        var lineTax = LineAllocation.HasLineTax(lines);
        var weights = lines.Select(l => lineTax ? l.Amount : l.Subtotal).ToList();
        var total = weights.Sum();
        if (lines.Count == 0 || total == 0)
            return [(null, gross, transaction.TaxRate)];

        var shares = new List<(LineItem?, decimal, decimal)>();
        var left = gross;
        for (var i = 0; i < lines.Count; i++)
        {
            var share = i == lines.Count - 1 ? left : Math.Round(gross * weights[i] / total, 2, MidpointRounding.AwayFromZero);
            left -= share;
            shares.Add((lines[i], share, lineTax ? lines[i].TaxRate * 100m : transaction.TaxRate));
        }
        return shares;
    }

    private static string Document(params string?[] candidates) => candidates.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? "";

    private void AddRevenues()
    {
        foreach (var revenue in _data.Revenues.Where(r => InPeriod(r.Date)))
        {
            if (Money(revenue.Total, revenue.OriginalCurrency, revenue.Date) is not { } gross)
                continue;

            var invoice = string.IsNullOrEmpty(revenue.InvoiceId) ? null : _data.GetInvoice(revenue.InvoiceId);
            var account = OwedByCustomer(revenue) ? Debtor(revenue.CustomerId) : Bank;
            var document = Document(invoice?.InvoiceNumber, revenue.ReferenceNumber, revenue.Id);
            var text = Document(revenue.Description, CustomerName(revenue.CustomerId));
            foreach (var group in Shares(revenue, gross).GroupBy(s => (Contra: RevenueAccount(s.Line), Key: TaxKey(s.RatePercent, onSales: true))))
                Book(revenue.Date, group.Sum(s => s.Amount), credit: false, account, group.Key.Contra, group.Key.Key, document, text);
        }
    }

    /// <summary>Whether a sale is booked against the customer: it has an invoice, which its payments settle, or is not paid yet.</summary>
    private static bool OwedByCustomer(Revenue revenue) => !string.IsNullOrEmpty(revenue.InvoiceId) || !RevenueAggregator.IsCollected(revenue);

    private string RevenueAccount(LineItem? line)
    {
        var categoryId = CategoryIdOf(line?.ProductId);
        return Account(BookAccountKeys.Revenue(categoryId), CategoryName(categoryId));
    }

    private string ExpenseAccount(LineItem? line)
    {
        if (line?.IsStockPurchase == true)
            return Account(DatevAccountKeys.StockPurchases, "Stock bought for resale");
        var categoryId = CategoryIdOf(line?.ProductId);
        return Account(BookAccountKeys.Expense(categoryId), CategoryName(categoryId));
    }

    private string CustomerName(string? customerId) =>
        string.IsNullOrEmpty(customerId) ? "" : _data.GetCustomer(customerId) is { } c ? Document(c.CompanyName, c.Name) : "";

    private string SupplierName(string? supplierId) =>
        string.IsNullOrEmpty(supplierId) ? "" : _data.GetSupplier(supplierId)?.Name ?? "";

    private void AddPayments()
    {
        var revenues = _data.Revenues.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var payment in _data.Payments.Where(p => InPeriod(p.Date)))
        {
            if (Money(Math.Abs(payment.Amount), payment.OriginalCurrency, payment.Date) is not { } amount)
                continue;

            var invoice = string.IsNullOrEmpty(payment.InvoiceId) ? null : _data.GetInvoice(payment.InvoiceId);
            var revenue = revenues.GetValueOrDefault(payment.RevenueId);
            var customer = Document(invoice?.CustomerId, revenue?.CustomerId, payment.CustomerId);
            var document = Document(invoice?.InvoiceNumber, revenue?.ReferenceNumber, payment.Id);
            var text = Document(payment.Notes, CustomerName(customer));

            if (payment.IsBadDebt)
            {
                Book(payment.Date, amount, credit: true, Debtor(customer), Account(DatevAccountKeys.BadDebts, "Bad Debts"),
                    TaxKey(SaleRatePercent(invoice, revenue), onSales: true), document, text);
            }
            else if (payment.IsRefund || payment.IsCreditNote)
            {
                var account = payment.IsCreditNote ? Debtor(customer) : Bank;
                Book(payment.Date, amount, credit: true, account, Account(DatevAccountKeys.Refunds, "Refunds"),
                    TaxKey(RefundRatePercent(payment, invoice, revenue), onSales: true), document, text);
            }
            else if (revenue == null || OwedByCustomer(revenue))
            {
                // A payment on a sale already paid at the time of sale moved no money of its own.
                Book(payment.Date, payment.Amount < 0 ? -amount : amount, credit: false, Bank, Debtor(customer), "", document, text);
            }
        }
    }

    private static decimal SaleRatePercent(Invoice? invoice, Revenue? revenue)
    {
        if (invoice != null && invoice.Total - invoice.TaxAmount != 0)
            return Math.Round(invoice.TaxAmount / (invoice.Total - invoice.TaxAmount) * 100m, 2, MidpointRounding.AwayFromZero);
        return revenue?.TaxRate ?? 0m;
    }

    private static decimal RefundRatePercent(Payment refund, Invoice? invoice, Revenue? revenue)
    {
        var amount = Math.Abs(refund.Amount);
        if (refund.RefundTaxAmount is { } tax && amount - Math.Abs(tax) != 0)
            return Math.Round(Math.Abs(tax) / (amount - Math.Abs(tax)) * 100m, 2, MidpointRounding.AwayFromZero);
        return SaleRatePercent(invoice, revenue);
    }

    private void AddExpenses()
    {
        var rule = PurchaseTax.RuleFor(_data);
        foreach (var expense in _data.Expenses)
        {
            var gross = InPeriod(expense.Date) || (expense.PaidDate is { } paid && expense.IsBill && InPeriod(paid))
                ? Money(expense.Total, expense.OriginalCurrency, expense.Date)
                : null;
            if (gross is not { } amount)
                continue;

            var document = Document(expense.ReferenceNumber, expense.Id);
            var text = Document(expense.Description, SupplierName(expense.SupplierId));
            if (InPeriod(expense.Date))
            {
                var account = expense.IsBill ? Creditor(expense.SupplierId) : Bank;
                var capitalized = AssetDepreciation.CapitalizedShare(expense, _data.Assets, rule);
                var parts = new List<(string Contra, decimal Amount, decimal Rate)>();
                foreach (var (line, share, rate) in Shares(expense, amount))
                {
                    // The share that bought an asset goes to the asset account, so the adviser's asset accounting depreciates it.
                    var assetShare = Math.Round(share * capitalized, 2, MidpointRounding.AwayFromZero);
                    if (assetShare != 0)
                        parts.Add((Account(DatevAccountKeys.AssetPurchases, "Assets bought"), assetShare, rate));
                    parts.Add((ExpenseAccount(line), share - assetShare, rate));
                }
                foreach (var group in parts.GroupBy(p => (p.Contra, Key: TaxKey(p.Rate, onSales: false))))
                    Book(expense.Date, group.Sum(p => p.Amount), credit: true, account, group.Key.Contra, group.Key.Key, document, text);
            }

            if (expense.IsBill && expense.PaidDate is { } paidOn && InPeriod(paidOn))
                Book(paidOn, amount, credit: true, Bank, Creditor(expense.SupplierId), "", document, text);
        }
    }

    private void AddOwnerMoney()
    {
        foreach (var entry in _data.OwnerMoney.Where(o => InPeriod(o.Date)))
        {
            if (Money(entry.Amount, entry.Currency, entry.Date) is not { } amount)
                continue;
            var moneyIn = entry.Direction == OwnerMoneyDirection.In;
            var contra = moneyIn
                ? Account(DatevAccountKeys.OwnerContributions, "Owner Contributions")
                : Account(DatevAccountKeys.OwnerDraws, "Owner Draws");
            Book(entry.Date, amount, credit: !moneyIn, Bank, contra, "", entry.Id, entry.Description);
        }
    }

    private void AddLoans()
    {
        var loans = _data.Loans.GroupBy(l => l.Id).ToDictionary(g => g.Key, g => g.First());
        foreach (var entry in _data.LoanEntries.Where(e => InPeriod(e.Date) && e.CashChange != 0))
        {
            var loan = loans.GetValueOrDefault(entry.LoanId);
            if (Money(Math.Abs(entry.CashChange), loan?.Currency, entry.Date) is not { } amount)
                continue;
            Book(entry.Date, amount, credit: entry.CashChange < 0, Bank, Account(DatevAccountKeys.Loans, "Loans"), "",
                entry.Id, Document(entry.Description, loan?.Name));
        }
    }

    private void AddSalesTaxPayments()
    {
        foreach (var filing in _data.SalesTaxFilings.Where(f => f.PaidDate != default && InPeriod(f.PaidDate) && f.Amount != 0))
        {
            if (Money(Math.Abs(filing.Amount), filing.Currency, filing.PaidDate) is not { } amount)
                continue;
            Book(filing.PaidDate, amount, credit: filing.Amount > 0, Bank, Account(DatevAccountKeys.SalesTaxPayments, "Sales tax paid"), "",
                Document(filing.ConfirmationNumber, filing.Id), "");
        }
    }

    private void AddAssetSales()
    {
        foreach (var asset in _data.Assets.Where(a => a.DisposedDate is { } d && InPeriod(d) && a.Proceeds != 0))
        {
            var date = asset.DisposedDate!.Value;
            if (Money(asset.Proceeds, asset.Currency, date) is not { } amount)
                continue;
            Book(date, amount, credit: false, Bank, Account(DatevAccountKeys.AssetSales, "Assets sold"), "", asset.Id, asset.Name);
        }
    }

    private List<DatevContact> Contacts()
    {
        var contacts = new List<DatevContact>();
        foreach (var customer in _data.Customers)
        {
            if (!_customerAccounts.TryGetValue(customer.Id, out var account) || !_usedPersonalAccounts.Contains(account))
                continue;
            var isCompany = !string.IsNullOrWhiteSpace(customer.CompanyName);
            contacts.Add(new DatevContact(account, true, isCompany ? customer.CompanyName! : customer.Name, isCompany,
                customer.Email, customer.Phone, "", customer.Address));
        }
        foreach (var supplier in _data.Suppliers)
        {
            if (!_supplierAccounts.TryGetValue(supplier.Id, out var account) || !_usedPersonalAccounts.Contains(account))
                continue;
            contacts.Add(new DatevContact(account, false, supplier.Name, true, supplier.Email, supplier.Phone, supplier.Website, supplier.Address));
        }
        if (_usedPersonalAccounts.Contains(WalkInCustomerAccount))
            contacts.Add(new DatevContact(WalkInCustomerAccount, true, "Diverse Debitoren", true, "", "", "", new Address()));
        if (_usedPersonalAccounts.Contains(WalkInSupplierAccount))
            contacts.Add(new DatevContact(WalkInSupplierAccount, false, "Diverse Kreditoren", true, "", "", "", new Address()));
        return contacts.OrderBy(c => c.Account, StringComparer.Ordinal).ToList();
    }

    /// <summary>A personal account for each id from the number it ends in (CUS-007 is 10007), so a contact keeps it from one export to the next.</summary>
    private static Dictionary<string, string> PersonalAccounts(IEnumerable<string> ids, int walkIn, int last)
    {
        var result = new Dictionary<string, string>();
        var taken = new HashSet<int> { walkIn };
        var leftOver = new List<string>();
        foreach (var id in ids.Distinct().Order(StringComparer.Ordinal))
        {
            var digits = new string(id.Reverse().TakeWhile(char.IsAsciiDigit).Reverse().ToArray());
            if (digits.Length is > 0 and <= 5 && int.TryParse(digits, out var n) && walkIn + n <= last && taken.Add(walkIn + n))
                result[id] = (walkIn + n).ToString(System.Globalization.CultureInfo.InvariantCulture);
            else
                leftOver.Add(id);
        }

        var next = taken.Max() + 1;
        foreach (var id in leftOver)
        {
            while (taken.Contains(next))
                next++;
            if (next > last)
                break;
            taken.Add(next);
            result[id] = next.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return result;
    }
}
