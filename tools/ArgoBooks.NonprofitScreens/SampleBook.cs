using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using SkiaSharp;

namespace ArgoBooks.NonprofitScreens;

/// <summary>One of the sample organizations the screens show, and how to fill a company with it.</summary>
internal sealed record Sample(string Name, Action<CompanyData> Fill, string Signatory)
{
    public const string SignatureFile = "nonprofit-signature.png";

    public static readonly Sample FoodBank = new("Lakeview Harvest Food Bank", SampleFoodBank.Fill, SampleFoodBank.Signatory);

    public static readonly Sample League = new("Cedar Valley Youth Sports League", SampleLeague.Fill, SampleLeague.Signatory);

    /// <summary>A company of its own holding this sample, for documents rendered without the app.</summary>
    public CompanyData Build()
    {
        var data = new CompanyData();
        Fill(data);
        data.InvalidateLookupCaches();
        return data;
    }

    /// <summary>The signatory's name written in a script face, as the signature picture a treasurer would upload.</summary>
    public byte[] SignaturePng()
    {
        using var typeface = SKTypeface.FromFamilyName("Segoe Script") ?? SKTypeface.Default;
        using var font = new SKFont(typeface, 96);
        var info = new SKImageInfo(Math.Max(900, (int)Math.Ceiling(font.MeasureText(Signatory)) + 48), 240, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { Color = new SKColor(0x1B, 0x2B, 0x5E), IsAntialias = true };
        surface.Canvas.DrawText(Signatory, 24, 150, font, paint);
        using var image = surface.Snapshot();
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}

/// <summary>Adds a sample organization's people, categories and records to a company, with ids and amounts the way the app stores them.</summary>
internal sealed class SampleBook
{
    private readonly CompanyData _data;
    private readonly string _currency;
    private readonly Dictionary<Category, Product> _products = [];
    private int _customers, _suppliers, _categories, _productCount;
    private readonly Dictionary<int, int> _revenues = [];
    private readonly Dictionary<int, int> _expenses = [];

    public SampleBook(CompanyData data, string currency)
    {
        _data = data;
        _currency = currency;
        Clear(data);
    }

    public NonprofitBooks Books => _data.Nonprofit ??= new NonprofitBooks();

    /// <summary>Empties the sample company, so only the organization's own records are left.</summary>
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
        data.Nonprofit = new NonprofitBooks();
        data.Settings.Company.LogoFileName = null;
        data.InvalidateLookupCaches();
    }

    /// <summary>A category with one item of the same name, since the statement reads a record's category from its first item.</summary>
    public Category Category(CategoryType type, string name, string icon)
    {
        var category = new Category { Id = $"{(type == CategoryType.Revenue ? "REV" : "EXP")}-CAT-{++_categories:000}", Type = type, Name = name, Icon = icon };
        _data.Categories.Add(category);
        var product = new Product
        {
            Id = $"PRD-{++_productCount:000}", Name = name, CategoryId = category.Id, Type = type, ItemType = "Service"
        };
        _data.Products.Add(product);
        _products[category] = product;
        return category;
    }

    public Customer Customer(string name, string street, string city, string state, string zip, string country, string email = "", string phone = "", string? companyName = null)
    {
        var customer = new Customer
        {
            Id = $"CUS-{++_customers:000}", Name = name, CompanyName = companyName, Email = email, Phone = phone,
            Address = new Address { Street = street, City = city, State = state, ZipCode = zip, Country = country }
        };
        _data.Customers.Add(customer);
        return customer;
    }

    public Supplier Supplier(string name, string city, string state, string country, string email = "")
    {
        var supplier = new Supplier
        {
            Id = $"SUP-{++_suppliers:000}", Name = name, Email = email,
            Address = new Address { City = city, State = state, Country = country }
        };
        _data.Suppliers.Add(supplier);
        return supplier;
    }

    public Revenue Revenue(DateTime date, Category category, decimal amount, string description, Customer? from = null,
        Fund? fund = null, Grant? grant = null, DonationGift? gift = null, PaymentMethod method = PaymentMethod.BankTransfer, decimal quantity = 1)
    {
        var year = _revenues.GetValueOrDefault(date.Year) + 1;
        _revenues[date.Year] = year;
        var revenue = new Revenue
        {
            Id = $"REV-{date.Year}-{year:00000}", CustomerId = from?.Id, Subtotal = amount, Gift = gift
        };
        Fill(revenue, date, category, amount, description, fund, grant, method, quantity);
        _data.Revenues.Add(revenue);
        return revenue;
    }

    public Expense Expense(DateTime date, Category category, decimal amount, string description, Supplier? to = null,
        Fund? fund = null, Grant? grant = null, PaymentMethod method = PaymentMethod.BankTransfer)
    {
        var year = _expenses.GetValueOrDefault(date.Year) + 1;
        _expenses[date.Year] = year;
        var expense = new Expense { Id = $"PUR-{date.Year}-{year:00000}", SupplierId = to?.Id, PaidDate = date };
        Fill(expense, date, category, amount, description, fund, grant, method, 1);
        _data.Expenses.Add(expense);
        return expense;
    }

    /// <summary>Puts the records in date order and numbers them the way the app does, a new run of numbers each year, then points receipts and grant payments at the new numbers.</summary>
    public void Renumber()
    {
        var map = new Dictionary<string, string>();
        Renumber(_data.Revenues, "REV", map);
        Renumber(_data.Expenses, "PUR", map);
        foreach (var receipt in Books.Receipts)
            receipt.RevenueIds = receipt.RevenueIds.Select(id => map.GetValueOrDefault(id, id)).ToList();
        foreach (var installment in Books.Grants.SelectMany(g => g.Installments).Where(i => i.RevenueId != null))
            installment.RevenueId = map.GetValueOrDefault(installment.RevenueId!, installment.RevenueId!);
        _data.InvalidateLookupCaches();
    }

    private static void Renumber<T>(List<T> records, string prefix, Dictionary<string, string> map) where T : Transaction
    {
        var sorted = records.OrderBy(r => r.Date).ToList();
        records.Clear();
        records.AddRange(sorted);
        foreach (var year in sorted.GroupBy(r => r.Date.Year))
        {
            var number = 0;
            foreach (var record in year)
            {
                var id = $"{prefix}-{year.Key}-{++number:00000}";
                map[record.Id] = id;
                record.Id = id;
            }
        }
    }

    /// <summary>Records the same kind of expense several times over a period, in amounts that vary a little and add up to the total exactly.</summary>
    public List<Expense> Expenses(decimal total, int count, DateTime from, DateTime to, Category category, Func<DateTime, string> description,
        Supplier? supplier = null, Fund? fund = null, Grant? grant = null, int seed = 1) =>
        Split(total, count, seed).Select((amount, i) =>
        {
            var date = count == 1 ? from : from.AddDays(Math.Round((to - from).TotalDays * i / (count - 1)));
            return Expense(date, category, amount, description(date), supplier, fund, grant);
        }).ToList();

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

    private void Fill(Transaction record, DateTime date, Category category, decimal amount, string description, Fund? fund, Grant? grant,
        PaymentMethod method, decimal quantity)
    {
        var unit = Math.Round(amount / quantity, 2);
        record.Date = date;
        record.Description = description;
        record.LineItems = [new LineItem { ProductId = _products[category].Id, Description = description, Quantity = quantity, UnitPrice = unit }];
        record.Quantity = quantity;
        record.UnitPrice = unit;
        record.UnitPriceUSD = unit;
        record.Amount = amount;
        record.Total = amount;
        record.TotalUSD = amount;
        record.OriginalCurrency = _currency;
        record.PaymentMethod = method;
        record.FundId = fund?.Id;
        record.GrantId = grant?.Id;
        record.CreatedAt = date.AddHours(10);
        record.UpdatedAt = date.AddHours(10);
    }
}

/// <summary>Made-up people and places, the same on every run.</summary>
internal sealed class SamplePeople(int seed, string[]? firstNames = null, string[]? lastNames = null)
{
    private readonly string[] _first = firstNames ?? FirstNames;
    private readonly string[] _last = lastNames ?? LastNames;

    private readonly Random _random = new(seed);
    private readonly HashSet<string> _used = [];

    public static readonly string[] FirstNames =
    [
        "Gordon", "Dana", "Brent", "Karen", "Wayne", "Shelley", "Darcy", "Brenda", "Trevor", "Tracy", "Kyle", "Lorraine", "Ravi", "Megan",
        "Arjun", "Jessica", "Joel", "Priya", "Nathan", "Harpreet", "Derek", "Maria", "Mitchell", "Grace", "Ryan", "Joanne", "Marcus",
        "Colleen", "Harvey", "Heather", "Lorne", "Lindsay", "Murray", "Amanda", "Ken", "Crystal", "Adrian", "Rhonda", "Omar", "Dianne",
        "Emeka", "Olena", "Paolo", "Ingrid", "Jun", "Fatima", "Tomas", "Aisha", "Bohdan", "Mei", "Leif", "Rosalie", "Quinn", "Theresa",
        "Glen", "Kendra", "Stuart", "Nadia", "Dwayne", "Simone", "Neil", "Carla", "Raymond", "Tanya", "Jordan", "Wendy"
    ];

    public static readonly string[] LastNames =
    [
        "Kowalchuk", "Hiebert", "Olson", "Bouchard", "Desjardins", "Wiebe", "Friesen", "Nakonechny", "Hrycyk", "Petersen", "Lindgren",
        "Bear", "Starblanket", "McKay", "Pelletier", "Sandhu", "Grewal", "Reyes", "Santos", "Nguyen", "Chen", "Wong", "Schmidt",
        "Becker", "Kraus", "Zacharias", "MacDonald", "Campbell", "Fraser", "Stewart", "Thompson", "Anderson", "Johnson", "Larson",
        "Halvorson", "Yakimchuk", "Dyck", "Penner", "Klassen", "Ens", "Boyko", "Tkachuk", "Lavallee", "Desnomie", "Okafor", "Adeyemi",
        "Haddad", "Khalil", "Bergstrom", "Moen", "Tanaka", "Ferreira", "Sharma", "Patel", "Gill", "Ross", "Hnatiuk", "Sawchuk",
        "Gauthier", "Lepage", "Kirkpatrick", "Wolfe", "Ironstar", "Saulteaux", "Brandt", "Vogel", "Mikkelsen", "Rasmussen"
    ];

    private const string Initials = "ABCDEFGHJKLMNPRSTW";

    public int Next(int max) => _random.Next(max);

    public T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

    /// <summary>A full name no other donor has, with a middle initial for about half of them.</summary>
    public string Name()
    {
        while (true)
        {
            var first = Pick(_first);
            var last = Pick(_last);
            if (!_used.Add(first + last))
                continue;
            return _random.Next(2) == 0 ? $"{first} {Initials[_random.Next(Initials.Length)]}. {last}" : $"{first} {last}";
        }
    }

    /// <summary>Keeps a name that is given by hand from being made up again for someone else.</summary>
    public string Reserve(string name)
    {
        var parts = name.Split(' ');
        _used.Add(parts[0] + parts[^1]);
        return name;
    }

    public string Email(string name, string domain)
    {
        var parts = name.Replace(".", string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return $"{parts[0].ToLowerInvariant()}.{parts[^1].ToLowerInvariant()}@{domain}";
    }

    /// <summary>A day in the year, with most gifts in the giving season at its end.</summary>
    public DateTime GivingDay(int year)
    {
        var roll = _random.Next(100);
        var month = roll < 38 ? 12 : roll < 52 ? 11 : roll < 62 ? 10 : 1 + _random.Next(9);
        var day = 1 + _random.Next(month == 12 ? 31 : 28);
        return new DateTime(year, month, day);
    }
}
