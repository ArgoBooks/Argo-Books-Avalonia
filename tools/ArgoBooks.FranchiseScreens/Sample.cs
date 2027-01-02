using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.FranchiseScreens;

/// <summary>One side of the sample franchise system the screens show, and how to fill a company with it.</summary>
internal sealed record Sample(string Name, Action<CompanyData> Fill)
{
    public static readonly Sample HeadOffice = new(SampleHeadOffice.Name, SampleHeadOffice.Fill);

    public static readonly Sample Kensington = new(SampleKensington.Name, SampleKensington.Fill);

    /// <summary>A company of its own holding this sample, for documents rendered without the app.</summary>
    public CompanyData Build()
    {
        var data = new CompanyData();
        Fill(data);
        data.InvalidateLookupCaches();
        return data;
    }
}

/// <summary>Adds a sample business's customers, categories and records to a company, with ids and amounts the way the app stores them.</summary>
internal sealed class SampleBook
{
    private readonly CompanyData _data;
    private readonly Dictionary<string, Product> _products = [];
    private readonly Dictionary<int, int> _revenues = [];
    private readonly Dictionary<int, int> _expenses = [];
    private readonly Dictionary<int, int> _payments = [];
    private int _customers, _suppliers;

    public SampleBook(CompanyData data)
    {
        _data = data;
        Clear(data);
    }

    /// <summary>Empties the sample company, so only the business's own records are left.</summary>
    private static void Clear(CompanyData data)
    {
        data.Customers.Clear();
        data.Products.Clear();
        data.Suppliers.Clear();
        data.Employees.Clear();
        data.PayRuns.Clear();
        data.Categories.Clear();
        data.Accountants.Clear();
        data.Assets.Clear();
        data.SalesTaxFilings.Clear();
        data.OwnerMoney.Clear();
        data.Loans.Clear();
        data.LoanEntries.Clear();
        data.ContractorSlipAmounts.Clear();
        data.TaxCategoryLines.Clear();
        data.TaxSummaryYears.Clear();
        data.Cars.Clear();
        data.Trips.Clear();
        data.MileageYears.Clear();
        data.Revenues.Clear();
        data.Expenses.Clear();
        data.Invoices.Clear();
        data.Quotes.Clear();
        data.Payments.Clear();
        data.BankImportSessions.Clear();
        data.RecurringInvoices.Clear();
        data.RecurringTransactions.Clear();
        data.Inventory.Clear();
        data.StockAdjustments.Clear();
        data.StockTransfers.Clear();
        data.PurchaseOrders.Clear();
        data.RentalInventory.Clear();
        data.Rentals.Clear();
        data.Returns.Clear();
        data.LostDamaged.Clear();
        data.Receipts.Clear();
        data.PendingConversions.Clear();
        data.ForecastRecords.Clear();
        data.EventLog.Clear();
        data.UsFiledForms = null;
        data.GstFiledReturns = null;
        data.Franchise = null;
        data.Settings.Company.Franchise = null;
        data.Settings.Company.LogoFileName = null;
        data.InvalidateLookupCaches();
    }

    /// <summary>Sets the company's own details, in Canadian dollars.</summary>
    public void Company(string name, string province, string city, string address, string postalCode, string email, string phone)
    {
        var company = _data.Settings.Company;
        company.Name = name;
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Canada";
        company.ProvinceState = province;
        company.City = city;
        company.Address = address;
        company.PostalCode = postalCode;
        company.Email = email;
        company.Phone = phone;
        company.SalesTaxRegistrations = [];
        _data.Settings.Localization.Currency = "CAD";
        _data.Settings.Localization.DateFormat = "MMM D, YYYY";
    }

    /// <summary>A category of the business's own, outside any template.</summary>
    public Category Category(CategoryType type, string name, string icon, Category? parent = null)
    {
        var category = new Category
        {
            Id = new IdGenerator(_data).NextCategoryId(type), Type = type, Name = name, Icon = icon, ParentId = parent?.Id
        };
        _data.Categories.Add(category);
        return category;
    }

    /// <summary>The template category with this account number.</summary>
    public Category Account(string number) => _data.Categories.First(c => c.FranchiseAccount == number);

    /// <summary>An item in the category that records are put against: its first product, or a new one named for what the records are.</summary>
    public Product ItemFor(Category category, string? name = null)
    {
        var key = category.Id + "|" + name;
        if (_products.TryGetValue(key, out var known))
            return known;
        var product = name == null ? _data.Products.FirstOrDefault(p => p.CategoryId == category.Id) : null;
        if (product == null)
        {
            product = new Product
            {
                Id = new IdGenerator(_data).NextProductId(), Name = name ?? category.Name, CategoryId = category.Id, Type = category.Type, ItemType = "Service"
            };
            _data.Products.Add(product);
        }
        _products[key] = product;
        return product;
    }

    public Customer Customer(string name, string? companyName, string street, string city, string province, string postalCode, string email = "", string phone = "")
    {
        var customer = new Customer
        {
            Id = $"CUS-{++_customers:000}", Name = name, CompanyName = companyName, Email = email, Phone = phone,
            Address = new Address { Street = street, City = city, State = province, ZipCode = postalCode, Country = "Canada" }
        };
        _data.Customers.Add(customer);
        return customer;
    }

    public Supplier Supplier(string name, string city, string province, string email = "")
    {
        var supplier = new Supplier
        {
            Id = $"SUP-{++_suppliers:000}", Name = name, Email = email, Address = new Address { City = city, State = province, Country = "Canada" }
        };
        _data.Suppliers.Add(supplier);
        return supplier;
    }

    /// <summary>A sale, with the sales tax on top at <paramref name="taxRate"/> percent.</summary>
    public Revenue Revenue(DateTime date, Category category, decimal beforeTax, decimal taxRate, string description, string? item = null,
        Customer? from = null, PaymentMethod method = PaymentMethod.DebitCard)
    {
        var year = _revenues.GetValueOrDefault(date.Year) + 1;
        _revenues[date.Year] = year;
        var revenue = new Revenue { Id = $"REV-{date.Year}-{year:00000}", CustomerId = from?.Id, Subtotal = beforeTax };
        Fill(revenue, date, ItemFor(category, item), beforeTax, taxRate, description, method);
        _data.Revenues.Add(revenue);
        return revenue;
    }

    /// <summary>A purchase, with the sales tax paid on it at <paramref name="taxRate"/> percent.</summary>
    public Expense Expense(DateTime date, Category category, decimal beforeTax, decimal taxRate, string description, Supplier? to = null,
        PaymentMethod method = PaymentMethod.BankTransfer)
    {
        var year = _expenses.GetValueOrDefault(date.Year) + 1;
        _expenses[date.Year] = year;
        var expense = new Expense { Id = $"PUR-{date.Year}-{year:00000}", SupplierId = to?.Id, PaidDate = date };
        Fill(expense, date, ItemFor(category), beforeTax, taxRate, description, method);
        _data.Expenses.Add(expense);
        return expense;
    }

    /// <summary>One payment split over several categories, such as a month's franchise fees.</summary>
    public Expense Expense(DateTime date, IReadOnlyList<(Category Category, decimal Amount)> parts, decimal taxRate, string description, Supplier? to = null)
    {
        var expense = Expense(date, parts[0].Category, parts.Sum(p => p.Amount), taxRate, description, to);
        expense.LineItems = parts.Select(p => new LineItem
        {
            ProductId = ItemFor(p.Category).Id, Description = p.Category.Name, Quantity = 1, UnitPrice = p.Amount
        }).ToList();
        return expense;
    }

    /// <summary>Money given back to a customer for a sale, recorded as the app records a refund: the amount with its tax, as a negative payment.</summary>
    public Payment Refund(DateTime date, Revenue sale, decimal beforeTax, decimal taxRate, string reason)
    {
        var year = _payments.GetValueOrDefault(date.Year) + 1;
        _payments[date.Year] = year;
        var tax = Math.Round(beforeTax * taxRate / 100m, 2, MidpointRounding.AwayFromZero);
        var refund = new Payment
        {
            Id = $"PAY-{date.Year}-{year:00000}", RevenueId = sale.Id, Date = date, Amount = -(beforeTax + tax), AmountUSD = -(beforeTax + tax),
            OriginalCurrency = "CAD", PaymentMethod = PaymentMethod.DebitCard, IsRefund = true, RefundTaxAmount = tax, RefundReason = reason,
            CreatedAt = date.AddHours(15)
        };
        _data.Payments.Add(refund);
        return refund;
    }

    /// <summary>Splits a total into parts that vary by up to a fifth either way, to the cent, and add up to it exactly.</summary>
    public static List<decimal> Split(decimal total, int count, int seed)
    {
        var random = new Random(seed);
        var weights = Enumerable.Range(0, count).Select(_ => 0.8 + random.NextDouble() * 0.4).ToList();
        var sum = weights.Sum();
        var parts = weights.Take(count - 1).Select(w => Math.Round(total * (decimal)(w / sum), 2)).ToList();
        parts.Add(total - parts.Sum());
        return parts;
    }

    private static void Fill(Transaction record, DateTime date, Product item, decimal beforeTax, decimal taxRate, string description, PaymentMethod method)
    {
        var tax = Math.Round(beforeTax * taxRate / 100m, 2, MidpointRounding.AwayFromZero);
        record.Date = date;
        record.Description = description;
        record.LineItems = [new LineItem { ProductId = item.Id, Description = description, Quantity = 1, UnitPrice = beforeTax }];
        record.Quantity = 1;
        record.UnitPrice = beforeTax;
        record.UnitPriceUSD = beforeTax;
        record.Amount = beforeTax;
        record.TaxRate = taxRate;
        record.TaxAmount = tax;
        record.TaxAmountUSD = tax;
        record.Total = beforeTax + tax;
        record.TotalUSD = beforeTax + tax;
        record.OriginalCurrency = "CAD";
        record.PaymentMethod = method;
        record.CreatedAt = date.AddHours(21);
        record.UpdatedAt = date.AddHours(21);
    }
}
