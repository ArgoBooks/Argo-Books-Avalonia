using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Integrations;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Validation;

namespace ArgoBooks.Core.Services.LedgerImport;

/// <summary>Plans and writes an import from QuickBooks Desktop, Reckon or Tally into the company, matching what it already has.</summary>
public static class LedgerImporter
{
    /// <summary>The import source of records an IIF file brought in.</summary>
    public const string IifSource = "iif";

    /// <summary>The import source of records a Tally export brought in.</summary>
    public const string TallySource = "tally";

    #region Plan

    /// <summary>Works out what the file brings in and what it leaves out, changing nothing.</summary>
    public static LedgerImportPlan Plan(CompanyData data, LedgerFile file, LedgerText? text = null)
    {
        var t = text ?? LedgerText.For(data);
        var plan = new LedgerImportPlan(file);
        plan.LeftOut.AddRange(file.LeftOut);
        var india = IndiaCompany.Is(data);

        foreach (var account in file.Accounts.Where(a => a.IsCategory))
        {
            plan.Categories.Add(account);
            var type = account.Kind == LedgerAccountKind.Income ? CategoryType.Revenue : CategoryType.Expense;
            if (!data.Categories.Any(c => c.Type == type && Same(c.Name, Leaf(account.Name))))
                plan.NewCategories++;
        }

        foreach (var contact in ContactsOf(file.Customers, file.Documents.Where(IsCustomerSide)))
        {
            plan.Customers.Add(contact);
            if (MatchCustomer(data, contact) is { } existing)
            {
                plan.CustomerMatches[contact.Name] = existing;
                plan.MatchedCustomers++;
            }
            else
            {
                plan.NewCustomers++;
            }
        }
        foreach (var contact in ContactsOf(file.Suppliers, file.Documents.Where(d => !IsCustomerSide(d))))
        {
            plan.Suppliers.Add(contact);
            if (MatchSupplier(data, contact) is { } existing)
            {
                plan.SupplierMatches[contact.Name] = existing;
                plan.MatchedSuppliers++;
            }
            else
            {
                plan.NewSuppliers++;
            }
        }
        foreach (var item in file.Items)
        {
            plan.Items.Add(item);
            if (ImportLookup.FindProduct(data, item.Name, CategoryType.Revenue) != null)
                plan.MatchedProducts++;
            else
                plan.NewProducts++;
        }

        var documents = Openings(file, t, plan.LeftOut).Concat(file.Documents.OrderBy(d => d.Date).ThenBy(d => Order(d.Kind))).ToList();
        var numbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var doc in documents)
        {
            if (Problem(data, file, plan, doc, india, numbers, t) is { } reason)
                plan.LeftOut.Add(new LedgerLeftOut(doc.Label, reason));
            else
                plan.Documents.Add(doc);
        }
        return plan;
    }

    private static bool IsCustomerSide(LedgerDocument d) =>
        d.Kind is LedgerDocumentKind.Invoice or LedgerDocumentKind.CashSale or LedgerDocumentKind.CreditNote or LedgerDocumentKind.DebitNote
            or LedgerDocumentKind.CustomerPayment or LedgerDocumentKind.OtherIncome;

    // Documents are written in date order, sales and purchases before the payments and notes against them.
    private static int Order(LedgerDocumentKind kind) => kind switch
    {
        LedgerDocumentKind.CustomerPayment or LedgerDocumentKind.SupplierPayment => 2,
        LedgerDocumentKind.CreditNote or LedgerDocumentKind.DebitNote or LedgerDocumentKind.SupplierCredit => 1,
        _ => 0
    };

    // A party a document names that the lists left out still comes in, by its name alone.
    private static List<LedgerContact> ContactsOf(List<LedgerContact> listed, IEnumerable<LedgerDocument> documents)
    {
        var all = listed.ToList();
        foreach (var name in documents.Select(d => d.Party).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!all.Any(c => Same(c.Name, name)))
                all.Add(new LedgerContact { Name = name });
        }
        return all;
    }

    private static string? Problem(CompanyData data, LedgerFile file, LedgerImportPlan plan, LedgerDocument doc, bool india, HashSet<string> numbers, LedgerText t)
    {
        if (FiledPeriodLock.IsLocked(data, doc.Date))
            return t.Tr("It falls in a sales tax period you have already filed, so it is left out to keep that return as filed.");

        switch (doc.Kind)
        {
            case LedgerDocumentKind.Invoice:
            case LedgerDocumentKind.DebitNote when !india:
                if (doc.Party == null)
                    return t.Tr("It names no customer.");
                var number = doc.Number.Trim();
                if (number.Length > 0 && (data.Invoices.Any(i => Same(i.InvoiceNumber, number) || Same(i.Id, number)) || !numbers.Add(number)))
                    return t.Tr("An invoice numbered {0} is already in Argo Books.", number);
                break;
            case LedgerDocumentKind.CreditNote or LedgerDocumentKind.DebitNote:
                if (!india)
                    return t.Tr("Credits and refunds to customers are left out. Record it as a return or refund on its sale in Argo Books.");
                if (CorrectedInvoice(data, plan, doc) == null)
                    return t.Tr("The invoice it corrects is not in Argo Books or this file, so add the note from that invoice once it is.");
                if ((data.CorrectionNotes ?? []).Any(n => Same(n.Number, doc.Number)) || !numbers.Add("note:" + doc.Number))
                    return t.Tr("A note numbered {0} is already in Argo Books.", doc.Number);
                break;
            case LedgerDocumentKind.CustomerPayment:
                if (doc.Party == null)
                    return t.Tr("It names no customer.");
                if (plan.CustomerMatches.TryGetValue(doc.Party, out var payer)
                    && data.Payments.Any(p => p.CustomerId == payer.Id && p.Date.Date == doc.Date.Date && p.Amount == doc.Total
                                              && Same(p.ReferenceNumber, doc.Reference ?? doc.Number)))
                    return t.Tr("It is already in Argo Books.");
                break;
            case LedgerDocumentKind.SupplierPayment:
                if (doc.Party == null)
                    return t.Tr("It names no supplier.");
                // A payment leaves no record of its own, only the bills it marked paid on its date.
                if (plan.SupplierMatches.TryGetValue(doc.Party, out var payee)
                    && data.Expenses.Any(e => e.ImportSource == SourceOf(file) && e.SupplierId == payee.Id && e.PaidDate?.Date == doc.Date.Date))
                    return t.Tr("It is already in Argo Books.");
                break;
            default:
                var source = SourceOf(file);
                var reference = doc.Reference ?? doc.Number;
                IEnumerable<Transaction> records = doc.Kind is LedgerDocumentKind.CashSale or LedgerDocumentKind.OtherIncome ? data.Revenues : data.Expenses;
                var sign = doc.Kind == LedgerDocumentKind.SupplierCredit ? -1 : 1;
                if (records.Any(r => r.ImportSource == source && r.Date.Date == doc.Date.Date && r.Total == sign * doc.Total && Same(r.ReferenceNumber, reference)))
                    return t.Tr("It is already in Argo Books.");
                break;
        }
        return null;
    }

    private static string SourceOf(LedgerFile file) => file.Source == LedgerSource.Tally ? TallySource : IifSource;

    /// <summary>The invoice a credit or debit note corrects: the one it is set against by name, or the customer's only invoice.</summary>
    private static string? CorrectedInvoice(CompanyData data, LedgerImportPlan plan, LedgerDocument note)
    {
        foreach (var settle in note.Settles)
        {
            if (plan.Documents.FirstOrDefault(d => d.Kind == LedgerDocumentKind.Invoice && Same(d.Party, note.Party)
                                                   && (Same(d.BillName, settle.BillName) || Same(d.Number, settle.BillName))) is { } planned)
                return planned.Number;
            if (data.Invoices.FirstOrDefault(i => Same(i.InvoiceNumber, settle.BillName) || Same(i.Id, settle.BillName)) is { } existing)
                return existing.Id;
        }
        return null;
    }

    // Bills a party carried in from before the books began become unpaid invoices and bills.
    private static List<LedgerDocument> Openings(LedgerFile file, LedgerText t, List<LedgerLeftOut> leftOut)
    {
        var first = file.Documents.Count > 0 ? file.Documents.Min(d => d.Date).AddDays(-1) : DateTime.Today;
        var documents = new List<LedgerDocument>();
        void Add(LedgerContact contact, bool customer, string name, DateTime? date, decimal debit, DateTime? due)
        {
            // A customer owes a debit and a supplier is owed a credit; the other way round is an advance.
            var owed = customer ? debit : -debit;
            var label = t.Tr("Opening bill {0} for {1}", name, contact.Name);
            if (owed < 0)
            {
                leftOut.Add(new LedgerLeftOut(label, t.Tr("The advance of {0} from before the books began is left out. Allow for it when you next settle up with them.", t.Money(-owed))));
                return;
            }
            var doc = new LedgerDocument
            {
                Kind = customer ? LedgerDocumentKind.Invoice : LedgerDocumentKind.Bill,
                Date = date ?? first,
                Number = name,
                Reference = customer ? null : name,
                Party = contact.Name,
                DueDate = due,
                Total = owed,
                IsOpening = true,
                Label = label,
                Lines = { new LedgerLine { Description = t.Tr("Opening balance"), Quantity = 1, Rate = owed, Amount = owed } }
            };
            documents.Add(doc);
        }

        foreach (var (contact, customer) in file.Customers.Select(c => (c, true)).Concat(file.Suppliers.Select(s => (s, false))))
        {
            foreach (var bill in contact.OpeningBills)
                Add(contact, customer, bill.Name, bill.Date, bill.Amount, bill.DueDate);
            if (contact.OpeningBalance != 0)
                Add(contact, customer, t.Tr("Opening balance"), null, contact.OpeningBalance, null);
        }
        // Each party's single opening balance shares one name, so the number names the party too.
        foreach (var group in documents.GroupBy(d => d.Number, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            foreach (var doc in group)
                doc.Number = $"{doc.Number} - {doc.Party}";
        }
        return documents;
    }

    #endregion

    #region Matching

    private static bool Same(string? a, string? b) =>
        a != null && b != null && string.Equals(Normal(a), Normal(b), StringComparison.Ordinal);

    private static string Normal(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

    private static string? Gstin(string? number)
    {
        var clean = IndianIds.Clean(number);
        return clean.Length == 15 && GstStates.ForGstin(clean) != null ? clean : null;
    }

    // A GSTIN names one business for sure, an email nearly so, and a name only when no other record shares it.
    internal static Customer? MatchCustomer(CompanyData data, LedgerContact contact)
    {
        if (Gstin(contact.TaxNumber) is { } gstin && data.Customers.FirstOrDefault(c => Gstin(c.TaxNumber) == gstin) is { } byGstin)
            return byGstin;
        if (!string.IsNullOrWhiteSpace(contact.Email) && data.Customers.FirstOrDefault(c => string.Equals(c.Email, contact.Email, StringComparison.OrdinalIgnoreCase)) is { } byEmail)
            return byEmail;
        var named = data.Customers.Where(c => Same(c.Name, contact.Name)).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    internal static Supplier? MatchSupplier(CompanyData data, LedgerContact contact)
    {
        if (Gstin(contact.TaxNumber) is { } gstin && data.Suppliers.FirstOrDefault(s => Gstin(s.India?.Gstin) == gstin || Gstin(s.TaxNumber) == gstin) is { } byGstin)
            return byGstin;
        if (!string.IsNullOrWhiteSpace(contact.Email) && data.Suppliers.FirstOrDefault(s => string.Equals(s.Email, contact.Email, StringComparison.OrdinalIgnoreCase)) is { } byEmail)
            return byEmail;
        var named = data.Suppliers.Where(s => Same(s.Name, contact.Name)).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }

    /// <summary>The last part of a QuickBooks account name such as "Utilities:Water".</summary>
    private static string Leaf(string name) => name.Contains(':') ? name[(name.LastIndexOf(':') + 1)..].Trim() : name.Trim();

    #endregion

    #region Write

    /// <summary>Writes the plan into the company and returns what came in, with anything that could not.</summary>
    public static LedgerImportResult Import(CompanyData data, LedgerImportPlan plan, LedgerText? text = null, SalesTaxRulesService? rules = null)
    {
        var writer = new Writer(data, plan, text ?? LedgerText.For(data), rules ?? SalesTaxRulesService.Shared);
        writer.Run();
        return writer.Result;
    }

    private sealed class Writer(CompanyData data, LedgerImportPlan plan, LedgerText t, SalesTaxRulesService rules)
    {
        private readonly ImportTaxContext _tax = new(data, rules);
        private readonly bool _india = IndiaCompany.Is(data);
        private readonly bool _australia = CraFormat.IsAustralia(data.Settings.Company.Country);
        private readonly string _currency = data.Settings.Localization.Currency;
        private readonly string _source = SourceOf(plan.File);
        private readonly Dictionary<string, Customer> _customers = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Supplier> _suppliers = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Category> _categories = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Product> _items = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Product> _accountProducts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<LedgerDocument, Invoice> _invoices = [];
        private readonly Dictionary<Expense, (LedgerDocument Doc, decimal Owed)> _bills = [];

        public LedgerImportResult Result { get; } = new();

        public void Run()
        {
            Result.LeftOut.AddRange(plan.LeftOut);
            WriteCategories();
            WriteContacts();
            WriteProducts();
            foreach (var doc in plan.Documents)
                Write(doc);
            SettleMarkedPaid();
        }

        #region Lists

        private void WriteCategories()
        {
            foreach (var account in plan.Categories)
                CategoryFor(account.Name);
        }

        private Category? CategoryFor(string? accountName)
        {
            if (string.IsNullOrWhiteSpace(accountName))
                return null;
            if (_categories.TryGetValue(accountName, out var known))
                return known;
            var account = plan.File.Account(accountName);
            if (account is not { IsCategory: true })
                return null;

            var type = account.Kind == LedgerAccountKind.Income ? CategoryType.Revenue : CategoryType.Expense;
            // A QuickBooks sub-account such as "Utilities:Water" sits under its parent.
            var parts = accountName.Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            Category? parent = null;
            foreach (var name in parts)
            {
                var existing = data.Categories.FirstOrDefault(c => c.Type == type && Same(c.Name, name) && (parent == null || c.ParentId == parent.Id));
                if (existing == null)
                {
                    existing = new Category { Id = new IdGenerator(data).NextCategoryId(type), Name = name, Type = type, ParentId = parent?.Id };
                    data.Categories.Add(existing);
                    Result.Categories++;
                }
                parent = existing;
            }
            _categories[accountName] = parent!;
            return parent;
        }

        private void WriteContacts()
        {
            foreach (var contact in plan.Customers)
            {
                if (plan.CustomerMatches.TryGetValue(contact.Name, out var existing))
                {
                    _customers[contact.Name] = existing;
                    Result.MatchedCustomers++;
                    continue;
                }
                var customer = new Customer
                {
                    Id = new IdGenerator(data).NextCustomerId(),
                    Name = contact.Name,
                    CompanyName = contact.CompanyName,
                    Email = contact.Email ?? string.Empty,
                    Phone = contact.Phone ?? string.Empty,
                    Address = AddressOf(contact),
                    TaxNumber = contact.TaxNumber,
                    Notes = NotesOf(contact)
                };
                if (_india)
                    customer.India = new CustomerIndia { GstStatus = StatusOf(contact), Pan = contact.Pan };
                data.Customers.Add(customer);
                _customers[contact.Name] = customer;
                Result.Customers++;
            }

            foreach (var contact in plan.Suppliers)
            {
                if (plan.SupplierMatches.TryGetValue(contact.Name, out var existing))
                {
                    _suppliers[contact.Name] = existing;
                    Result.MatchedSuppliers++;
                    continue;
                }
                var supplier = new Supplier
                {
                    Id = new IdGenerator(data).NextSupplierId(),
                    Name = contact.Name,
                    Email = contact.Email ?? string.Empty,
                    Phone = contact.Phone ?? string.Empty,
                    Address = AddressOf(contact),
                    PaymentTerms = contact.PaymentTerms ?? string.Empty,
                    TaxNumber = contact.TaxNumber ?? string.Empty,
                    Notes = NotesOf(contact)
                };
                if (_india)
                    supplier.India = new SupplierIndia { GstStatus = StatusOf(contact), Gstin = Gstin(contact.TaxNumber), Pan = contact.Pan };
                data.Suppliers.Add(supplier);
                _suppliers[contact.Name] = supplier;
                Result.Suppliers++;
            }
        }

        private static Address AddressOf(LedgerContact c) => new()
        {
            Street = c.Street ?? string.Empty,
            City = c.City ?? string.Empty,
            State = c.State ?? string.Empty,
            ZipCode = c.PostalCode ?? string.Empty,
            Country = c.Country ?? string.Empty
        };

        private static string NotesOf(LedgerContact c) =>
            string.Join(Environment.NewLine, new[] { c.ContactPerson, c.Notes }.Where(s => !string.IsNullOrWhiteSpace(s)));

        // Tally names a registration Regular, Composition, Consumer or Unregistered, and an SEZ unit as one of its own.
        private static GstStatus StatusOf(LedgerContact c)
        {
            var type = c.GstRegistrationType ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(c.Country) && !CraFormat.IsIndia(c.Country))
                return GstStatus.Overseas;
            if (type.Contains("SEZ", StringComparison.OrdinalIgnoreCase))
                return GstStatus.Sez;
            if (type.Contains("Composition", StringComparison.OrdinalIgnoreCase))
                return GstStatus.Composition;
            if (type.Contains("Regular", StringComparison.OrdinalIgnoreCase) || (type.Length == 0 && Gstin(c.TaxNumber) != null))
                return GstStatus.Registered;
            return GstStatus.Unregistered;
        }

        private void WriteProducts()
        {
            foreach (var item in plan.Items)
            {
                if (ImportLookup.FindProduct(data, item.Name, CategoryType.Revenue) is { } existing)
                {
                    _items[item.Name] = existing;
                    Result.MatchedProducts++;
                    continue;
                }
                var product = new Product
                {
                    Id = new IdGenerator(data).NextProductId(),
                    Name = item.Name,
                    Description = item.Description ?? string.Empty,
                    Type = CategoryType.Revenue,
                    ItemType = item.IsService ? "Service" : "Product",
                    CategoryId = CategoryFor(item.IncomeAccount)?.Id,
                    UnitPrice = Math.Max(0m, item.Price),
                    CostPrice = Math.Max(0m, item.Cost),
                    UnitOfMeasure = UnitOf(item.Unit, item.GstUnit)
                };
                if (_india && (item.Hsn != null || item.GstRate != null || item.IsExempt))
                    product.India = new ProductIndia { HsnCode = item.Hsn, GstUnit = item.GstUnit, GstRate = item.GstRate, IsExempt = item.IsExempt };
                data.Products.Add(product);
                _items[item.Name] = product;
                Result.Products++;
            }
        }

        // GST returns name units by their UQC code, so a Tally unit such as "Mtr" is found through its code.
        private static readonly Dictionary<string, string> UqcUnits = new(StringComparer.OrdinalIgnoreCase)
        {
            ["KGS"] = "kg", ["GMS"] = "g", ["LTR"] = "L", ["MLT"] = "mL", ["MTR"] = "m", ["CMS"] = "cm", ["BOX"] = "Box", ["PAC"] = "Pack"
        };

        private static string UnitOf(string? unit, string? uqc = null) =>
            StockUnits.All.FirstOrDefault(u => string.Equals(u, unit?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (uqc != null && UqcUnits.TryGetValue(uqc, out var mapped) ? mapped : StockUnits.Each);

        // Argo Books files a sale or a cost under a category through its line's product, so an account line gets a product named after the account.
        private Product? ProductFor(LedgerLine line, bool sale)
        {
            if (sale && line.Item != null && _items.TryGetValue(line.Item, out var item))
                return item;
            var account = line.Account ?? (sale ? null : line.Item);
            if (string.IsNullOrWhiteSpace(account))
                return null;
            var key = (sale ? "sale:" : "cost:") + account;
            if (_accountProducts.TryGetValue(key, out var known))
                return known;

            var type = sale ? CategoryType.Revenue : CategoryType.Expense;
            var category = CategoryFor(account);
            var name = Leaf(account);
            var product = data.Products.FirstOrDefault(p => p.Type == type && Same(p.Name, name));
            if (product == null)
            {
                product = new Product
                {
                    Id = new IdGenerator(data).NextProductId(),
                    Name = name,
                    Type = type,
                    ItemType = "Service",
                    CategoryId = category?.Id
                };
                data.Products.Add(product);
                Result.Products++;
            }
            _accountProducts[key] = product;
            return product;
        }

        private Customer? CustomerOf(string? name) => name != null && _customers.TryGetValue(name, out var c) ? c : null;

        private Supplier? SupplierOf(string? name) => name != null && _suppliers.TryGetValue(name, out var s) ? s : null;

        #endregion

        #region Documents

        private void Write(LedgerDocument doc)
        {
            switch (doc.Kind)
            {
                case LedgerDocumentKind.Invoice:
                case LedgerDocumentKind.DebitNote when !_india:
                    WriteInvoice(doc);
                    break;
                case LedgerDocumentKind.CashSale or LedgerDocumentKind.OtherIncome:
                    WriteSale(doc);
                    break;
                case LedgerDocumentKind.Bill or LedgerDocumentKind.Expense or LedgerDocumentKind.SupplierCredit:
                    WriteExpense(doc);
                    break;
                case LedgerDocumentKind.CustomerPayment:
                    WriteCustomerPayment(doc);
                    break;
                case LedgerDocumentKind.SupplierPayment:
                    WriteSupplierPayment(doc);
                    break;
                case LedgerDocumentKind.CreditNote or LedgerDocumentKind.DebitNote:
                    WriteNote(doc);
                    break;
            }
        }

        private decimal? Rate(DateTime date) => UsdConversion.CachedRate(_currency, date);

        private List<LineItem> Lines(LedgerDocument doc, bool sale, out decimal discount)
        {
            discount = 0m;
            var lines = new List<LineItem>();
            foreach (var line in doc.Lines)
            {
                if (line.Amount < 0)
                {
                    discount += -line.Amount;
                    continue;
                }
                var product = ProductFor(line, sale);
                var quantity = line.Quantity > 0 ? line.Quantity : 1;
                var price = line.Rate;
                var lineDiscount = 0m;
                var gross = Math.Round(quantity * price, 2, MidpointRounding.AwayFromZero);
                // The file's amount is what counts; a price that does not give it becomes a line discount, or the price itself.
                if (gross > line.Amount && gross - line.Amount < gross)
                {
                    lineDiscount = gross - line.Amount;
                }
                else if (gross != line.Amount)
                {
                    quantity = 1;
                    price = line.Amount;
                }

                var fileItem = line.Item != null ? plan.File.Item(line.Item) : null;
                lines.Add(new LineItem
                {
                    ProductId = product?.Id,
                    Description = string.IsNullOrWhiteSpace(line.Description) ? product?.Name ?? string.Empty : line.Description,
                    Quantity = quantity,
                    UnitPrice = price,
                    Discount = lineDiscount,
                    Unit = UnitOf(line.Unit ?? fileItem?.Unit, fileItem?.GstUnit) is var unit && unit != StockUnits.Each ? unit : string.Empty,
                    HsnCode = _india ? line.Hsn ?? fileItem?.Hsn : null,
                    GstUnit = _india ? fileItem?.GstUnit : null,
                    GstRate = _india && !doc.IsOpening ? line.TaxRate ?? fileItem?.GstRate : null
                });
            }
            return lines;
        }

        private static string Describe(List<LineItem> lines, string fallback) => lines.Count switch
        {
            0 => fallback,
            1 => lines[0].Description,
            _ => $"{lines[0].Description} (+{lines.Count - 1} more)"
        };

        private static PaymentMethod MethodOf(string? method)
        {
            var m = (method ?? string.Empty).ToLowerInvariant();
            if (m.Length == 0) return PaymentMethod.Other;
            if (m.Contains("cash")) return PaymentMethod.Cash;
            if (m.Contains("cheque") || m.Contains("check")) return PaymentMethod.Check;
            if (m.Contains("debit")) return PaymentMethod.DebitCard;
            if (m.Contains("card") || m.Contains("visa") || m.Contains("master") || m.Contains("amex") || m.Contains("american express") || m.Contains("discover"))
                return PaymentMethod.CreditCard;
            if (m.Contains("paypal")) return PaymentMethod.PayPal;
            if (m.Contains("transfer") || m.Contains("eft") || m.Contains("neft") || m.Contains("rtgs") || m.Contains("imps") || m.Contains("upi")
                || m.Contains("fund") || m.Contains("deposit") || m.Contains("ach") || m.Contains("e-check"))
                return PaymentMethod.BankTransfer;
            return PaymentMethod.Other;
        }

        private void WriteInvoice(LedgerDocument doc)
        {
            var customer = CustomerOf(doc.Party)!;
            var lines = Lines(doc, sale: true, out var discount);
            var number = doc.Number.Trim();
            var ids = new IdGenerator(data);
            string id;
            if (number.Length == 0)
            {
                id = ids.NextInvoiceId(issueDate: doc.Date);
                number = ids.NextInvoiceNumber();
            }
            else
            {
                id = number;
            }

            var invoice = new Invoice
            {
                Id = id,
                InvoiceNumber = number,
                Series = number == doc.Number.Trim() ? null : ids.LastInvoiceSeries,
                CustomerId = customer.Id,
                IssueDate = doc.Date,
                DueDate = doc.DueDate ?? doc.Date,
                LineItems = lines,
                Subtotal = InvoiceMath.Subtotal(lines),
                DiscountAmount = discount,
                TaxAmount = doc.TaxTotal,
                Notes = doc.Memo ?? string.Empty,
                Status = InvoiceStatus.Sent,
                OriginalCurrency = _currency,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            var taxable = InvoiceMath.TaxableBase(invoice.Subtotal, Math.Min(discount, invoice.Subtotal), 0m, 0m);
            invoice.Total = taxable + doc.TaxTotal;

            var place = PlaceOf(doc, sale: true);
            if (doc.IsOpening)
                NoTax(invoice);
            else if (!CodeInvoice(doc, invoice, place))
                ImportedTax.ApplyToInvoice(_tax, invoice, taxGiven: true);
            if (_india && place != null)
            {
                invoice.SupplyPlace = IndiaInvoices.SupplyPlaceOf(place);
                invoice.India ??= new InvoiceIndia { Kind = IndiaInvoices.DefaultKind(data, invoice.LineItems.Select(l => l.TaxCodeId), rules) };
                invoice.India.PlaceOfSupply = place.Code;
            }

            if (doc.RoundOff != 0)
            {
                invoice.Total += doc.RoundOff;
                if (invoice.India != null)
                    invoice.India.RoundOff = doc.RoundOff;
            }
            CheckTotal(doc, invoice.Total);

            data.Invoices.Add(invoice);
            InvoiceSendService.ApplyUsdTotal(data, invoice, Rate(doc.Date));
            InvoiceSendService.BookRevenue(invoice, data);
            if (data.Revenues.LastOrDefault(r => r.InvoiceId == invoice.Id) is { } revenue)
                revenue.ImportSource = _source;
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
            _invoices[doc] = invoice;
            Result.Invoices++;
        }

        // An opening balance is money owed before the books began, so it carries no tax of this period.
        private void NoTax(Invoice invoice)
        {
            var none = IntegrationTaxCodes.HomeNoTax(data, _tax.Catalog, rules, invoice.IssueDate, _tax.NewCodes);
            foreach (var line in invoice.LineItems)
                line.TaxCodeId = none;
            invoice.TaxParts = [];
            invoice.TaxAmount = 0m;
            if (_india)
                invoice.India = new InvoiceIndia { Kind = DocumentKind.Invoice };
        }

        /// <summary>Where an Indian sale is supplied, or where a purchase comes from: the file's place of supply, else the party's state.</summary>
        private GstState? PlaceOf(LedgerDocument doc, bool sale)
        {
            if (!_india)
                return null;
            var home = IndiaInvoices.HomeState(data);
            if ((GstStates.ForRegion(doc.PlaceOfSupply) ?? GstStates.ByCode(doc.PlaceOfSupply)) is { } given)
                return given;
            if (sale)
                return home != null ? IndiaInvoices.DefaultPlaceOfSupply(CustomerOf(doc.Party), null, home) : null;
            var supplier = SupplierOf(doc.Party);
            return GstStates.ForGstin(supplier?.India?.Gstin) ?? GstStates.ForRegion(supplier?.Address.State) ?? home;
        }

        // Codes each line from its own GST rate or Reckon tax code, so the parts match what the file charged; false when the lines cannot all be coded.
        private bool CodeInvoice(LedgerDocument doc, Invoice invoice, GstState? place)
        {
            var codes = LineCodes(doc, invoice.IssueDate, place, sale: true);
            if (codes == null)
                return false;

            for (var i = 0; i < invoice.LineItems.Count; i++)
                invoice.LineItems[i].TaxCodeId = codes[i];
            InvoiceMath.RecomputeCodedTax(invoice, _tax.Catalog);
            KeepFileTax(doc, invoice.TaxParts, invoice.TaxAmount, parts =>
            {
                invoice.TaxParts = parts;
                invoice.Total += doc.TaxTotal - invoice.TaxAmount;
                invoice.TaxAmount = doc.TaxTotal;
            });

            if (_india)
                invoice.India = new InvoiceIndia { Kind = IndiaInvoices.DefaultKind(data, codes, rules) };
            _tax.Chooser.Remember(invoice);
            return true;
        }

        // The file's tax is what was charged and filed, so parts worked out from the rates are scaled to it when rounding sets them apart.
        private void KeepFileTax(LedgerDocument doc, List<RecordedTaxPart> parts, decimal worked, Action<List<RecordedTaxPart>> keep)
        {
            var given = doc.TaxTotal;
            if (TaxPartMath.Round(worked) == TaxPartMath.Round(given) || parts.Count == 0)
                return;
            if (Math.Abs(worked - given) > 1m)
                Result.Warnings.Add(t.Tr("{0}: the file charges {1} of tax where its rates give {2}. The file's tax is kept.", doc.Label, t.Money(given), t.Money(worked)));
            keep(TaxPartMath.ScaleChargedTo(parts, given));
        }

        private void CheckTotal(LedgerDocument doc, decimal total)
        {
            if (doc.Total != 0 && Math.Abs(total - doc.Total) > 0.05m)
                Result.Warnings.Add(t.Tr("{0}: the total comes to {1} here and {2} in the file.", doc.Label, t.Money(total), t.Money(doc.Total)));
        }

        /// <summary>The tax code for each line from the rates the file gives, or null when a line's rate is unknown or has no code.</summary>
        private List<string?>? LineCodes(LedgerDocument doc, DateTime date, GstState? place, bool sale)
        {
            var lines = doc.Lines.Where(l => l.Amount >= 0).ToList();
            if (lines.Count == 0)
                return null;
            if (_india)
                return IndiaCodes(doc, lines, date, place, sale);
            if (_australia && lines.All(l => l.TaxCode != null))
                return lines.Select(l => ReckonCode(l.TaxCode!, date)).ToList() is var codes && codes.All(c => c != null) ? codes : null;
            return null;
        }

        private List<string?>? IndiaCodes(LedgerDocument doc, List<LedgerLine> lines, DateTime date, GstState? place, bool sale)
        {
            var gst = doc.Taxes.Where(x => x.Head != LedgerTaxHead.Cess).Sum(x => x.Amount);
            if (gst == 0)
                return null;
            var home = IndiaInvoices.HomeState(data);
            var interstate = doc.Taxes.Any(x => x.Head == LedgerTaxHead.Igst)
                             || (!doc.Taxes.Any(x => x.Head is LedgerTaxHead.Cgst or LedgerTaxHead.Sgst) && place != null && home != null && place.Code != home.Code);
            decimal? RateOf(LedgerLine l) => l.TaxRate ?? (l.Item != null ? plan.File.Item(l.Item)?.GstRate : null);
            // Lines with no rate of their own, such as freight, carry whatever tax the rated lines leave over.
            var unrated = lines.Where(l => RateOf(l) == null).ToList();
            var leftover = gst - lines.Except(unrated).Sum(l => l.Amount * RateOf(l)!.Value / 100m);
            var unratedBase = unrated.Sum(l => l.Amount);
            decimal? rest = unratedBase <= 0 ? null : Math.Abs(leftover) < 1m ? 0m : Snap(leftover / unratedBase * 100m);

            var codes = new List<string?>();
            foreach (var line in lines)
            {
                var item = line.Item != null ? plan.File.Item(line.Item) : null;
                var rate = RateOf(line) ?? rest;
                if (rate == null)
                    return null;
                var id = rate == 0
                    ? item == null ? "none" : item.IsExempt ? IndiaGstRates.ExemptCodeId : IndiaGstRates.NilRatedCodeId
                    : (interstate ? "igst-" : "cgst-sgst-") + rate.Value.ToString("0.##", CultureInfo.InvariantCulture);
                var code = IndiaInvoices.CodeId(id);
                var offered = sale ? _tax.Catalog.ForSales(date) : _tax.Catalog.ForPurchases(date);
                if (!offered.Any(c => c.Id == code))
                    return null;
                codes.Add(code);
            }
            return codes;
        }

        // A rate worked out from rounded amounts lands near, not on, the GST rate it was charged at.
        private static decimal? Snap(decimal rate)
        {
            decimal[] rates = [0.25m, 1.5m, 3m, 5m, 12m, 18m, 28m, 40m];
            var nearest = rates.OrderBy(r => Math.Abs(r - rate)).First();
            return Math.Abs(nearest - rate) <= 0.5m ? nearest : null;
        }

        // Reckon's Australian codes: GST and its capital and non-capital forms are taxable, FRE and its forms are GST free, INP is input taxed.
        private string? ReckonCode(string code, DateTime date)
        {
            var id = code.Trim().ToUpperInvariant() switch
            {
                "GST" or "NCG" or "CAG" or "GNR" or "ADJ" => "gst",
                "FRE" or "NCF" or "CAF" => "gst-free",
                "EXP" => "export",
                "INP" or "NCI" or "ITS" => "input-taxed",
                "NT" or "N-T" or "NTR" => "none",
                _ => null
            };
            return id != null && _tax.Catalog.Resolve("AU:" + id, date) is { } resolved ? resolved.Id : null;
        }

        private void WriteSale(LedgerDocument doc)
        {
            var lines = Lines(doc, sale: true, out var discount);
            var subtotal = InvoiceMath.Subtotal(lines);
            var quantity = lines.Sum(l => l.Quantity);
            var revenue = new Revenue
            {
                Id = new IdGenerator(data).NextRevenueId(doc.Date),
                Date = doc.Date,
                CustomerId = CustomerOf(doc.Party)?.Id ?? string.Empty,
                Description = Describe(lines, doc.Label),
                LineItems = lines,
                Quantity = quantity > 0 ? quantity : 1,
                UnitPrice = quantity > 0 ? Math.Round(subtotal / quantity, 2, MidpointRounding.AwayFromZero) : subtotal,
                Amount = subtotal,
                Subtotal = subtotal,
                Discount = Math.Min(discount, subtotal),
                TaxAmount = doc.TaxTotal,
                Total = subtotal - Math.Min(discount, subtotal) + doc.TaxTotal + doc.RoundOff,
                ReferenceNumber = doc.Number,
                PaymentMethod = MethodOf(doc.Method ?? doc.PaidThrough),
                PaymentStatus = RevenuePaymentStatus.Paid,
                Notes = doc.Memo ?? string.Empty,
                ImportSource = _source,
                OriginalCurrency = _currency,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            TaxTransaction(doc, revenue, sale: true);
            CheckTotal(doc, revenue.Total);
            UsdConversion.Apply(data, revenue, Rate(doc.Date));
            data.Revenues.Add(revenue);
            Result.Revenues++;
        }

        private void TaxTransaction(LedgerDocument doc, Transaction record, bool sale)
        {
            var place = PlaceOf(doc, sale);
            var codes = LineCodes(doc, record.Date, place, sale);
            if (codes != null)
            {
                for (var i = 0; i < record.LineItems.Count; i++)
                    record.LineItems[i].TaxCodeId = codes[i];
                var parts = InvoiceMath.TaxParts(record.LineItems, record.Discount, 0m, 0m, id => _tax.Catalog.Resolve(id, record.Date), false);
                var worked = TaxPartMath.Tax(parts);
                record.TaxParts = parts;
                KeepFileTax(doc, parts, worked, kept => record.TaxParts = kept);
                record.TaxCodeId = codes.FirstOrDefault(c => c != null);
                record.TaxRate = InvoiceMath.CodedTaxRate(record.Amount - record.Discount, record.TaxAmount, false);
                // A sale is placed where it is supplied, as GST returns read it; a purchase where the chooser puts it, as entering it by hand does.
                record.SupplyPlace = sale && place != null
                    ? IndiaInvoices.SupplyPlaceOf(place)
                    : ScannedTaxMatcher.PlaceOf(ImportedTax.Choose(data, record, _tax.Chooser), record.TaxCodeId!, _tax.Catalog.Resolve(record.TaxCodeId, record.Date));
                if (record is Revenue revenue)
                    _tax.Chooser.Remember(revenue);
            }
            else
            {
                ImportedTax.Apply(_tax, record, pricesIncludeTax: false, taxGiven: true);
            }
        }

        private void WriteExpense(LedgerDocument doc)
        {
            var supplier = SupplierOf(doc.Party);
            var lines = Lines(doc, sale: false, out var discount);
            var subtotal = InvoiceMath.Subtotal(lines);
            var quantity = lines.Sum(l => l.Quantity);
            var bill = doc.Kind == LedgerDocumentKind.Bill;
            var reference = doc.Reference ?? doc.Number;
            var expense = new Expense
            {
                Id = new IdGenerator(data).NextExpenseId(doc.Date),
                Date = doc.Date,
                Description = Describe(lines, doc.Label),
                SupplierId = supplier?.Id,
                LineItems = lines,
                Quantity = quantity > 0 ? quantity : 1,
                UnitPrice = quantity > 0 ? Math.Round(subtotal / quantity, 2, MidpointRounding.AwayFromZero) : subtotal,
                Amount = subtotal,
                Discount = Math.Min(discount, subtotal),
                TaxAmount = doc.TaxTotal,
                Total = subtotal - Math.Min(discount, subtotal) + doc.TaxTotal + doc.RoundOff,
                ReferenceNumber = reference,
                PaymentMethod = MethodOf(doc.Method ?? doc.PaidThrough),
                Notes = doc.Memo ?? string.Empty,
                ImportSource = _source,
                OriginalCurrency = _currency,
                DueDate = bill ? doc.DueDate ?? doc.Date : null,
                Gst = _india && !string.IsNullOrWhiteSpace(reference) ? new ExpenseGst { SupplierInvoiceNumber = reference } : null,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            if (doc.IsOpening)
            {
                expense.TaxCodeId = IntegrationTaxCodes.HomeNoTax(data, _tax.Catalog, rules, doc.Date, _tax.NewCodes);
                expense.TaxParts = [];
            }
            else
            {
                TaxTransaction(doc, expense, sale: false);
            }
            CheckTotal(doc, expense.Total);

            // A supplier credit is a purchase below zero, so it comes off the same categories.
            if (doc.Kind == LedgerDocumentKind.SupplierCredit)
            {
                expense.UnitPrice = -expense.UnitPrice;
                expense.Amount = -expense.Amount;
                expense.Discount = -expense.Discount;
                expense.TaxAmount = -expense.TaxAmount;
                expense.Total = -expense.Total;
                foreach (var part in expense.TaxParts)
                {
                    part.Amount = -part.Amount;
                    part.Taxable = -part.Taxable;
                }
                Result.SupplierCredits++;
            }
            UsdConversion.Apply(data, expense, Rate(doc.Date));
            data.Expenses.Add(expense);
            if (bill)
            {
                _bills[expense] = (doc, expense.Total);
                Result.Bills++;
            }
            else if (doc.Kind == LedgerDocumentKind.Expense)
            {
                Result.Expenses++;
            }
            if (_india && supplier != null)
                expense.Tds = SupplierTds.DeductionFor(data, expense);
        }

        private List<Invoice> OpenInvoices(Customer customer) =>
            data.Invoices.Where(i => i.CustomerId == customer.Id && i.Balance > 0 && i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Cancelled))
                .OrderBy(i => i.IssueDate).ThenBy(i => i.InvoiceNumber, StringComparer.OrdinalIgnoreCase).ToList();

        private Invoice? InvoiceNamed(Customer customer, string name) =>
            _invoices.Where(p => p.Value.CustomerId == customer.Id && (Same(p.Key.BillName, name) || Same(p.Key.Number, name))).Select(p => p.Value).FirstOrDefault()
            ?? data.Invoices.FirstOrDefault(i => i.CustomerId == customer.Id && (Same(i.InvoiceNumber, name) || Same(i.Id, name)));

        private void WriteCustomerPayment(LedgerDocument doc)
        {
            var customer = CustomerOf(doc.Party)!;
            var left = doc.Total;
            var applied = new List<(Invoice Invoice, decimal Amount)>();
            foreach (var settle in doc.Settles)
            {
                if (left <= 0 || InvoiceNamed(customer, settle.BillName) is not { Balance: > 0 } named)
                    continue;
                var amount = Math.Min(Math.Min(settle.Amount, left), named.Balance);
                applied.Add((named, amount));
                left -= amount;
            }
            // QuickBooks payments name no invoice, so they pay the customer's oldest invoices first, as receiving a payment there does.
            foreach (var invoice in OpenInvoices(customer))
            {
                if (left <= 0)
                    break;
                var owed = invoice.Balance - applied.Where(a => a.Invoice == invoice).Sum(a => a.Amount);
                if (owed <= 0)
                    continue;
                var amount = Math.Min(owed, left);
                applied.Add((invoice, amount));
                left -= amount;
            }

            string? groupId = null;
            foreach (var (invoice, amount) in applied.GroupBy(a => a.Invoice).Select(g => (g.Key, g.Sum(a => a.Amount))))
            {
                var payment = new Payment
                {
                    Id = new IdGenerator(data).NextPaymentId(),
                    InvoiceId = invoice.Id,
                    CustomerId = customer.Id,
                    Date = doc.Date,
                    Amount = amount,
                    PaymentMethod = MethodOf(doc.Method ?? doc.PaidThrough),
                    ReferenceNumber = doc.Reference ?? doc.Number,
                    Notes = doc.Memo ?? string.Empty,
                    OriginalCurrency = invoice.OriginalCurrency,
                    CreatedAt = DateTime.UtcNow
                };
                if (applied.Count > 1)
                    payment.GroupId = groupId ??= payment.Id;
                UsdConversion.Apply(data, payment, UsdConversion.CachedRate(payment.OriginalCurrency, payment.Date));
                data.Payments.Add(payment);
                InvoiceTotalsService.Recalculate(invoice, data.Payments);
                InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
                Result.Payments++;
            }
            if (left > 0.005m)
                Result.LeftOut.Add(new LedgerLeftOut(doc.Label, t.Tr("{0} of it matches no unpaid invoice for {1}, so that part is left out.", t.Money(left), customer.Name)));
        }

        private void WriteSupplierPayment(LedgerDocument doc)
        {
            var supplier = SupplierOf(doc.Party);
            var left = doc.Total;
            var owed = _bills.Where(b => b.Key.SupplierId == supplier?.Id && b.Key.PaidDate == null && b.Value.Owed > 0).ToList();
            var order = doc.Settles
                .Select(s => owed.FirstOrDefault(b => Same(b.Value.Doc.BillName, s.BillName) || Same(b.Value.Doc.Number, s.BillName) || Same(b.Value.Doc.Reference, s.BillName)))
                .Where(b => b.Key != null)
                .Concat(owed.OrderBy(b => b.Key.Date))
                .Select(b => b.Key)
                .Distinct()
                .ToList();
            foreach (var bill in order)
            {
                if (left <= 0.005m)
                    break;
                var (source, remaining) = _bills[bill];
                var paid = Math.Min(remaining, left);
                left -= paid;
                remaining -= paid;
                _bills[bill] = (source, remaining);
                // Argo Books marks a bill paid only in full, so a part payment stays on the bill until the rest arrives.
                if (remaining <= 0.005m)
                {
                    bill.PaidDate = doc.Date;
                    bill.PaymentMethod = MethodOf(doc.Method ?? doc.PaidThrough);
                    Result.BillsPaid++;
                }
                else
                {
                    Result.Warnings.Add(t.Tr("{0}: {1} was paid toward {2}, which stays owed until it is paid in full.", doc.Label, t.Money(paid), source.Label));
                }
            }
            if (left > 0.005m)
                Result.LeftOut.Add(new LedgerLeftOut(doc.Label, t.Tr("{0} of it matches no unpaid bill in this file, so that part is left out.", t.Money(left))));
        }

        // A bill or invoice the file marks paid, with no payment in the file to show for it, is paid on its own date.
        private void SettleMarkedPaid()
        {
            foreach (var (doc, invoice) in _invoices.Where(p => p.Key.MarkedPaid && p.Value.Balance > 0))
            {
                var payment = new Payment
                {
                    Id = new IdGenerator(data).NextPaymentId(),
                    InvoiceId = invoice.Id,
                    CustomerId = invoice.CustomerId,
                    Date = doc.Date,
                    Amount = invoice.Balance,
                    PaymentMethod = PaymentMethod.Other,
                    ReferenceNumber = invoice.InvoiceNumber,
                    Notes = t.Tr("Marked paid in {0}", plan.ProgramName),
                    OriginalCurrency = invoice.OriginalCurrency,
                    CreatedAt = DateTime.UtcNow
                };
                UsdConversion.Apply(data, payment, UsdConversion.CachedRate(payment.OriginalCurrency, payment.Date));
                data.Payments.Add(payment);
                InvoiceTotalsService.Recalculate(invoice, data.Payments);
                InvoiceTotalsService.SyncLinkedRevenueStatus(invoice, data.Revenues);
                Result.Payments++;
            }
            foreach (var (bill, (doc, _)) in _bills.Where(b => b.Value.Doc.MarkedPaid && b.Key.PaidDate == null).ToList())
            {
                bill.PaidDate = doc.Date;
                Result.BillsPaid++;
            }
        }

        // An Indian credit or debit note is issued against its invoice, so GST returns report it as a note on that invoice.
        private void WriteNote(LedgerDocument doc)
        {
            var customer = CustomerOf(doc.Party);
            var invoice = doc.Settles.Select(s => customer != null ? InvoiceNamed(customer, s.BillName) : null).FirstOrDefault(i => i != null)
                          ?? doc.Settles.Select(s => data.Invoices.FirstOrDefault(i => Same(i.InvoiceNumber, s.BillName))).FirstOrDefault(i => i != null);
            if (invoice == null)
            {
                Result.LeftOut.Add(new LedgerLeftOut(doc.Label, t.Tr("The invoice it corrects is not in Argo Books or this file, so add the note from that invoice once it is.")));
                return;
            }

            var kind = doc.Kind == LedgerDocumentKind.CreditNote ? DocumentKind.CreditNote : DocumentKind.DebitNote;
            var note = CorrectionNotes.Start(data, invoice, kind, doc.Date);
            note.Id = doc.Number;
            note.Number = doc.Number;
            var goods = doc.Lines.Any(l => l.Item != null);
            note.Reason = kind == DocumentKind.DebitNote ? GstNoteReason.PriceIncreased : goods ? GstNoteReason.GoodsReturned : GstNoteReason.PriceReduced;
            if (!string.IsNullOrWhiteSpace(doc.Memo))
            {
                note.Reason = kind == DocumentKind.DebitNote ? note.Reason : GstNoteReason.Other;
                note.OtherReason = kind == DocumentKind.DebitNote ? null : doc.Memo;
            }
            FillNote(doc, invoice, note);
            if (note.Lines.All(l => l.Taxable == 0))
            {
                Result.LeftOut.Add(new LedgerLeftOut(doc.Label, t.Tr("It has no lines to bring in.")));
                return;
            }

            CorrectionNotes.Figure(data, invoice, note, roundToRupees: doc.RoundOff != 0, rules);
            if (Math.Abs(note.Total - doc.Total) > 1m)
                Result.Warnings.Add(t.Tr("{0}: the total comes to {1} here and {2} in the file.", doc.Label, t.Money(note.Total), t.Money(doc.Total)));
            // A note added as a draft first keeps the number Tally gave it rather than taking the next from Argo Books.
            note.Status = CorrectionNoteStatus.Draft;
            (data.CorrectionNotes ??= []).Add(note);
            CorrectionNotes.Issue(data, invoice, note);
            Result.Notes++;
        }

        // Each note line goes against the invoice line for the same product, and an amount with no product is shared across the invoice's lines.
        private void FillNote(LedgerDocument doc, Invoice invoice, CorrectionNote note)
        {
            var sources = CorrectionNotes.Lines(data, invoice);
            foreach (var line in doc.Lines.Where(l => l.Amount > 0))
            {
                var productId = line.Item != null && _items.TryGetValue(line.Item, out var product) ? product.Id : null;
                var match = productId != null ? sources.FirstOrDefault(s => s.ProductId == productId) : null;
                if (match != null)
                {
                    var target = note.Lines.First(l => l.LineIndex == match.Index);
                    target.Taxable += line.Amount;
                    if (note.Kind == DocumentKind.CreditNote && line.Item != null)
                        target.Quantity += Math.Min(line.Quantity, Math.Max(0m, match.QuantityLeft - target.Quantity));
                    continue;
                }
                var total = sources.Sum(s => s.TaxableLeft);
                if (total <= 0)
                    total = sources.Sum(s => s.Taxable);
                var shared = 0m;
                for (var i = 0; i < sources.Count; i++)
                {
                    var target = note.Lines.First(l => l.LineIndex == sources[i].Index);
                    var share = i == sources.Count - 1
                        ? line.Amount - shared
                        : Math.Round(line.Amount * (total > 0 ? (sources[i].TaxableLeft > 0 ? sources[i].TaxableLeft : sources[i].Taxable) / total : 1m / sources.Count), 2, MidpointRounding.AwayFromZero);
                    target.Taxable += share;
                    shared += share;
                }
            }
        }

        #endregion
    }

    #endregion
}

/// <summary>What an import brought in, and what it could not.</summary>
public sealed class LedgerImportResult
{
    public int Categories { get; internal set; }
    public int Customers { get; internal set; }
    public int MatchedCustomers { get; internal set; }
    public int Suppliers { get; internal set; }
    public int MatchedSuppliers { get; internal set; }
    public int Products { get; internal set; }
    public int MatchedProducts { get; internal set; }
    public int Invoices { get; internal set; }
    public int Revenues { get; internal set; }
    public int Bills { get; internal set; }
    public int Expenses { get; internal set; }
    public int SupplierCredits { get; internal set; }
    public int Notes { get; internal set; }
    public int Payments { get; internal set; }
    public int BillsPaid { get; internal set; }

    public List<LedgerLeftOut> LeftOut { get; } = [];

    /// <summary>Things that came in but are worth a look, such as a total that differs from the file's.</summary>
    public List<string> Warnings { get; } = [];

    public int Added => Categories + Customers + Suppliers + Products + Invoices + Revenues + Bills + Expenses + SupplierCredits + Notes + Payments;
}
