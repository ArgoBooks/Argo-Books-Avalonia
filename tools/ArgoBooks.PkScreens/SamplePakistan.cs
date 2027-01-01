using System.Globalization;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.PkScreens;

/// <summary>
/// The design's business: Zarnigar Textiles, a cloth wholesaler in Azam Cloth Market, Lahore, registered for sales tax, selling to garment
/// makers and to unregistered tailors. It has posted every invoice to FBR through PRAL since 1 October 2026.
/// </summary>
internal static class SamplePakistan
{
    public const string TraderName = "Zarnigar Textiles";
    public const string Ntn = "4821736";

    /// <summary>The sample's "today", the Monday before January's Annex-C is due.</summary>
    public static readonly DateTime Today = new(2027, 2, 8);

    public const string Tariq = "CUS-001";
    public const string Seaview = "CUS-002";
    public const string Bilal = "CUS-003";
    public const string Noor = "CUS-004";
    public const string Rehmat = "CUS-005";

    /// <summary>Sheeting for the uniform maker in Karachi, posted on Saturday afternoon and still inside IRIS's 72 hours.</summary>
    public const string PostedInvoice = "STI-2027-0011";

    /// <summary>Lawn for the shop in Anarkali, sent as a registered buyer and refused by FBR with error 0106.</summary>
    public const string RefusedInvoice = "STI-2027-0010";

    /// <summary>A tailor's January order, which carries further tax.</summary>
    public const string UnregisteredInvoice = "STI-2027-0007";

    /// <summary>Tariq Garments' lawn of 29 January, the debit note window is opened on.</summary>
    public const string ToCorrect = "STI-2027-0008";

    /// <summary>The sheeting Tariq Garments sent part of back, which debit note DN-2027-0001 cites.</summary>
    public const string ReturnedInvoice = "STI-2027-0005";

    public const string RegisteredDraftId = "INV-2027-00031";
    public const string UnregisteredDraftId = "INV-2027-00032";

    public const string Lawn = "PRD-PK-L1";
    public const string Cambric = "PRD-PK-L2";
    public const string Drill = "PRD-PK-L3";
    public const string Sheeting = "PRD-PK-L4";
    public const string Khaddar = "PRD-PK-L5";

    private const string FabricSales = "CAT-PK-FAB";
    private const string FabricBought = "CAT-PK-STOCK";
    private const string Packing = "CAT-PK-PACK";
    private const string Power = "CAT-PK-POWER";
    private const string Rent = "CAT-PK-RENT";
    private const string Wages = "CAT-PK-SAL";

    private const string Chenab = "SUP-PK-01";
    private const string SandalBar = "SUP-PK-02";
    private const string AlKarim = "SUP-PK-03";
    private const string Lesco = "SUP-PK-04";

    private static readonly DateTime LiveSince = new(2026, 10, 1);

    private static readonly CultureInfo Pk = CultureInfo.GetCultureInfo("en-PK");

    public static void Apply(CompanyData data)
    {
        Clear(data);
        data.Settings.Localization.Currency = "PKR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        InvoiceTemplateFactory.EnsureDefaults(data);
        Company(data);
        Customers(data);
        Suppliers(data);
        Products(data);
        var catalog = new TaxCodeCatalog(data, SalesTaxRulesService.Shared);
        Invoices(data, catalog);
        Purchases(data, catalog);
        Fbr(data);
        DebitNote(data);
        foreach (var invoice in data.Invoices)
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
        Returns(data);
    }

    private static void Clear(CompanyData data)
    {
        data.Customers.Clear();
        data.Suppliers.Clear();
        data.Invoices.Clear();
        data.Revenues.Clear();
        data.Expenses.Clear();
        data.Payments.Clear();
        data.Quotes.Clear();
        data.RecurringInvoices.Clear();
        data.RecurringTransactions.Clear();
        data.Receipts.Clear();
        data.Returns.Clear();
        data.LostDamaged.Clear();
        data.BankImportSessions.Clear();
        data.Employees.Clear();
        data.PayRuns.Clear();
        data.Rentals.Clear();
        data.RentalInventory.Clear();
        data.Inventory.Clear();
        data.StockAdjustments.Clear();
        data.StockTransfers.Clear();
        data.PurchaseOrders.Clear();
        data.Loans.Clear();
        data.LoanEntries.Clear();
        data.OwnerMoney.Clear();
        data.Assets.Clear();
        data.Trips.Clear();
        data.Cars.Clear();
        data.Products.Clear();
        data.SalesTaxFilings.Clear();
        data.CorrectionNotes = [];
        data.EInvoiceOutbox = [];
    }

    private static void Company(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = TraderName;
        company.BusinessType = CompanyInfo.Partnership;
        company.Country = "Pakistan";
        company.ProvinceState = "PB";
        company.City = "Lahore";
        company.Address = "Shop 27, Block C, Azam Cloth Market";
        company.PostalCode = "54000";
        company.Email = "accounts@zarnigartextiles.pk";
        company.Phone = "+92 42 37654218";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-PK", Country = "PK", AgencyId = "pk-fbr", Frequency = SalesTaxFrequency.Monthly, IsHome = true, FilingMethodId = "regular",
                Number = Ntn
            }
        ];
        foreach (var template in data.InvoiceTemplates)
        {
            template.ShowLogo = false;
            template.PaymentInstructions = "Pay by bank transfer to Zarnigar Textiles, Meezan Bank, Azam Cloth Market branch, IBAN PK17MEZN0002110104587392.";
            template.DefaultNotes = string.Empty;
            template.ShowDueDateProminent = false;
        }
    }

    private static void Customers(CompanyData data)
    {
        Customer(data, Tariq, "Tariq Mehmood", "Tariq Garments (Pvt) Ltd", "3859214", "Plot 41, Sundar Industrial Estate, Raiwind Road", "Lahore", "PB",
            "accounts@tariqgarments.pk", "+92 4235297410", Registered("PUNJAB", new DateTime(2027, 1, 4)));
        Customer(data, Seaview, "Farhan Qureshi", "Seaview Uniforms (Pvt) Ltd", "5172460", "Plot C-17, Sector 24, Korangi Industrial Area", "Karachi", "SD",
            "purchase@seaviewuniforms.pk", "+92 2135058833", Registered("SINDH", new DateTime(2027, 2, 6)));
        Customer(data, Bilal, "Bilal Ahmed", "Bilal Tailors", "35202-4417893-5", "12 Main Bazaar, Ichhra", "Lahore", "PB", "bilaltailors@gmail.com",
            "+92 3214417893", new CustomerPakistan
            {
                BuyerType = FbrBuyerType.Unregistered, Province = "PUNJAB", FbrRegistration = "Unregistered", FbrActive = false,
                CheckedOn = new DateTime(2026, 10, 6)
            });
        Customer(data, Noor, "Saima Noor", "Noor Bridal Studio", string.Empty, "Shop 8, Liberty Market, Gulberg III", "Lahore", "PB", "noorbridal@gmail.com",
            "+92 3008456120", new CustomerPakistan { BuyerType = FbrBuyerType.Unregistered, Province = "PUNJAB" });
        Customer(data, Rehmat, "Rehmat Ali", "Rehmat Cloth House", "6230418", "Shop 5, Anarkali Bazaar", "Lahore", "PB", "rehmatcloth@gmail.com",
            "+92 4237238810", new CustomerPakistan { BuyerType = FbrBuyerType.Registered, Province = "PUNJAB" });
    }

    private static CustomerPakistan Registered(string province, DateTime checkedOn) => new()
    {
        BuyerType = FbrBuyerType.Registered, Province = province, FbrRegistration = "Registered", FbrActive = true, CheckedOn = checkedOn
    };

    private static void Customer(CompanyData data, string id, string name, string company, string number, string street, string city, string state,
        string email, string phone, CustomerPakistan pakistan) =>
        data.Customers.Add(new Customer
        {
            Id = id,
            Name = name,
            CompanyName = company,
            TaxNumber = number,
            Email = email,
            Phone = phone,
            Address = new Address { Street = street, City = city, State = state, Country = "Pakistan" },
            Pakistan = pakistan,
            CreatedAt = new DateTime(2026, 9, 20),
            UpdatedAt = new DateTime(2026, 9, 20)
        });

    private static void Suppliers(CompanyData data)
    {
        Supplier(data, Chenab, "Chenab Looms (Pvt) Ltd", "2947583", "14 km Sheikhupura Road", "Faisalabad");
        Supplier(data, SandalBar, "Sandal Bar Weaving Mills", "3318062", "Plot 9, Small Industrial Estate, Samundri Road", "Faisalabad");
        Supplier(data, AlKarim, "Al-Karim Packaging", string.Empty, "Shop 3, Shahalam Market", "Lahore");
        Supplier(data, Lesco, "Lahore Electric Supply Company (LESCO)", "3079617", "22-A Queens Road", "Lahore");
    }

    private static void Supplier(CompanyData data, string id, string name, string ntn, string street, string city) =>
        data.Suppliers.Add(new Supplier
        {
            Id = id,
            Name = name,
            TaxNumber = ntn,
            Address = new Address { Street = street, City = city, State = "PB", Country = "Pakistan" },
            PaymentTerms = "30 days",
            CreatedAt = new DateTime(2026, 9, 20),
            UpdatedAt = new DateTime(2026, 9, 20)
        });

    private static readonly Dictionary<string, (string Name, string Hs, decimal Price)> Cloth = new()
    {
        [Lawn] = ("Cotton lawn, dyed, 60s x 60s, 92 x 88", "5208.3100", 420m),
        [Cambric] = ("Cambric, bleached, 40s x 40s, 124 x 64", "5208.2200", 310m),
        [Drill] = ("Cotton drill, dyed, 20s x 16s, 108 x 56", "5209.3200", 540m),
        [Sheeting] = ("PC 65/35 sheeting, bleached, 45s x 45s, 133 x 72", "5513.1100", 285m),
        [Khaddar] = ("Khaddar, unbleached, 10s x 10s, 44 x 40", "5209.1100", 380m),
    };

    private static void Products(CompanyData data)
    {
        data.Categories.RemoveAll(c => c.Id.StartsWith("CAT-PK-", StringComparison.Ordinal));
        data.Categories.Add(new Category { Id = FabricSales, Type = CategoryType.Revenue, Name = "Fabric sales" });
        foreach (var (id, name) in new[]
                 {
                     (FabricBought, "Fabric bought for resale"), (Packing, "Packing and bales"), (Power, "Electricity"), (Rent, "Shop rent"),
                     (Wages, "Salaries")
                 })
        {
            data.Categories.Add(new Category { Id = id, Type = CategoryType.Expense, Name = name });
            data.Products.Add(new Product
            {
                Id = "PRD-PK-" + id[7..], Name = name, CategoryId = id, ItemType = "Service", Type = CategoryType.Expense,
                CreatedAt = new DateTime(2026, 9, 20), UpdatedAt = new DateTime(2026, 9, 20)
            });
        }
        foreach (var (id, (name, _, price)) in Cloth)
        {
            data.Products.Add(new Product
            {
                Id = id, Name = name, Sku = "ZT-" + id[^2..], CategoryId = FabricSales, ItemType = "Product", Type = CategoryType.Revenue,
                UnitPrice = price, UnitOfMeasure = "Meter", CreatedAt = new DateTime(2026, 9, 20), UpdatedAt = new DateTime(2026, 9, 20)
            });
        }
    }

    #region Invoices

    private static readonly (int Year, int Month, int Day, string Customer, (string Product, decimal Metres)[] Lines)[] Sales =
    [
        (2026, 10, 2, Tariq, [(Drill, 2400), (Sheeting, 1000)]),
        (2026, 10, 6, Bilal, [(Lawn, 300), (Cambric, 200)]),
        (2026, 10, 12, Seaview, [(Drill, 2000)]),
        (2026, 10, 16, Noor, [(Lawn, 450)]),
        (2026, 10, 21, Tariq, [(Cambric, 1500)]),
        (2026, 10, 27, Seaview, [(Khaddar, 1200)]),
        (2026, 11, 3, Seaview, [(Drill, 2200), (Sheeting, 800)]),
        (2026, 11, 9, Tariq, [(Lawn, 800), (Cambric, 1200)]),
        (2026, 11, 13, Bilal, [(Khaddar, 300)]),
        (2026, 11, 18, Tariq, [(Drill, 1600)]),
        (2026, 11, 24, Noor, [(Lawn, 500), (Cambric, 150)]),
        (2026, 11, 28, Seaview, [(Sheeting, 2500)]),
        (2026, 12, 2, Tariq, [(Drill, 2600)]),
        (2026, 12, 7, Noor, [(Lawn, 700)]),
        (2026, 12, 8, Noor, [(Lawn, 650)]),
        (2026, 12, 11, Seaview, [(Drill, 1800), (Khaddar, 900)]),
        (2026, 12, 16, Bilal, [(Lawn, 350), (Cambric, 250)]),
        (2026, 12, 21, Tariq, [(Sheeting, 1800), (Cambric, 800)]),
        (2026, 12, 28, Seaview, [(Khaddar, 1000)]),
        (2027, 1, 4, Tariq, [(Drill, 3000), (Sheeting, 1200)]),
        (2027, 1, 7, Bilal, [(Lawn, 400), (Cambric, 300)]),
        (2027, 1, 11, Seaview, [(Drill, 2500)]),
        (2027, 1, 15, Noor, [(Lawn, 600)]),
        (2027, 1, 19, Tariq, [(Sheeting, 2000), (Cambric, 1000)]),
        (2027, 1, 22, Seaview, [(Khaddar, 1500)]),
        (2027, 1, 26, Bilal, [(Khaddar, 250), (Lawn, 200)]),
        (2027, 1, 29, Tariq, [(Lawn, 1000)]),
        (2027, 2, 2, Tariq, [(Drill, 1800)]),
        (2027, 2, 5, Rehmat, [(Lawn, 350)]),
        (2027, 2, 6, Seaview, [(Sheeting, 3000)]),
    ];

    /// <summary>Noor Bridal Studio's order of 7 December, cancelled in IRIS the next morning because 700 m was typed for 650 m.</summary>
    private const string CancelledInIris = "STI-2026-0156";

    private static void Invoices(CompanyData data, TaxCodeCatalog catalog)
    {
        var numbers = new Dictionary<int, int> { [2026] = 142, [2027] = 0 };
        foreach (var sale in Sales)
        {
            var issued = new DateTime(sale.Year, sale.Month, sale.Day);
            var number = ++numbers[sale.Year];
            var id = $"STI-{sale.Year}-{number:0000}";
            var invoice = Build(data, catalog, id, sale.Customer, issued, sale.Lines);
            invoice.Series = new SeriesNumber { Kind = DocumentKind.Invoice, Year = sale.Year, Number = number };
            data.Invoices.Add(invoice);
            if (id == RefusedInvoice)
                continue;
            InvoiceSendService.BookRevenue(invoice, data);
            if (PaidOn(invoice) is { } paid)
                Pay(data, invoice, paid);
        }

        var cancelled = data.Invoices.Single(i => i.Id == CancelledInIris);
        cancelled.Status = InvoiceStatus.Cancelled;
        data.Revenues.RemoveAll(r => r.InvoiceId == cancelled.Id);
        data.Payments.RemoveAll(p => p.InvoiceId == cancelled.Id);

        AddDraft(data, catalog, RegisteredDraftId, Seaview, [(Drill, 2000), (Khaddar, 800)]);
        AddDraft(data, catalog, UnregisteredDraftId, Bilal, [(Lawn, 300), (Cambric, 250)]);
        data.IdCounters.Invoice = 32;
    }

    /// <summary>The garment makers pay within their 30 days, the tailors and the studio pay when they collect the cloth.</summary>
    private static DateTime? PaidOn(Invoice invoice)
    {
        var paid = invoice.CustomerId is Bilal or Noor ? invoice.IssueDate : invoice.IssueDate.AddDays(invoice.CustomerId == Seaview ? 27 : 29);
        return paid <= Today ? paid : null;
    }

    private static Invoice Build(CompanyData data, TaxCodeCatalog catalog, string id, string customerId, DateTime issued,
        (string Product, decimal Metres)[] lines)
    {
        var customer = data.GetCustomer(customerId)!;
        var buyer = customer.Pakistan!.BuyerType;
        var code = buyer == FbrBuyerType.Unregistered ? "PK:standard-further" : "PK:standard";
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = id,
            CustomerId = customerId,
            IssueDate = issued,
            DueDate = issued.AddDays(30),
            LineItems = lines.Select(l => new LineItem
            {
                ProductId = l.Product, Description = Cloth[l.Product].Name, Quantity = l.Metres, UnitPrice = Cloth[l.Product].Price, Unit = "Meter",
                TaxCodeId = code, HsnCode = Cloth[l.Product].Hs
            }).ToList(),
            PricesIncludeTax = false,
            OriginalCurrency = "PKR",
            TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty,
            PassProcessingFee = false,
            Status = InvoiceStatus.Sent,
            Pakistan = new InvoicePakistan { BuyerType = buyer, SellerProvince = "PUNJAB", BuyerProvince = customer.Pakistan.Province },
            CreatedAt = issued,
            UpdatedAt = issued
        };
        InvoiceMath.RecomputeCodedTax(invoice, catalog);
        invoice.TotalUSD = invoice.Total;
        return invoice;
    }

    private static void AddDraft(CompanyData data, TaxCodeCatalog catalog, string id, string customerId, (string Product, decimal Metres)[] lines)
    {
        var draft = Build(data, catalog, id, customerId, Today, lines);
        draft.InvoiceNumber = "#" + id;
        draft.Series = null;
        draft.Status = InvoiceStatus.Draft;
        data.Invoices.Add(draft);
    }

    private static void Pay(CompanyData data, Invoice invoice, DateTime on) =>
        data.Payments.Add(new Payment
        {
            Id = "PAY-" + invoice.Id,
            InvoiceId = invoice.Id,
            CustomerId = invoice.CustomerId,
            Date = on,
            Amount = invoice.Total,
            AmountUSD = invoice.Total,
            OriginalCurrency = "PKR",
            PaymentMethod = invoice.CustomerId is Bilal or Noor ? PaymentMethod.Cash : PaymentMethod.BankTransfer
        });

    #endregion

    #region Purchases

    private static void Purchases(CompanyData data, TaxCodeCatalog catalog)
    {
        foreach (var (year, month, chenab, sandalBar, power, packing) in new[]
                 {
                     (2026, 10, 1_420_000m, 1_050_000m, 46_500m, 28_000m),
                     (2026, 11, 1_560_000m, 1_130_000m, 44_800m, 31_500m),
                     (2026, 12, 1_880_000m, 1_240_000m, 41_200m, 35_000m),
                     (2027, 1, 2_150_000m, 1_480_000m, 52_000m, 38_500m),
                 })
        {
            var start = new DateTime(year, month, 1);
            var tag = start.ToString("MMM yyyy", Pk);
            Purchase(data, catalog, Chenab, start.AddDays(4), "Greige and dyed cloth, " + tag, chenab, FabricBought, $"CL/{year % 100}/{month * 37 + 112}");
            Purchase(data, catalog, SandalBar, start.AddDays(13), "Drill and sheeting, " + tag, sandalBar, FabricBought, $"SBW-{month * 53 + 2811}");
            Purchase(data, catalog, AlKarim, start.AddDays(7), "Bale wrapping and twine, " + tag, packing, Packing, $"AK-{month * 19 + 340}", taxed: false);
            Purchase(data, catalog, Lesco, start.AddDays(19), "Electricity, shop 27, " + tag, power, Power, $"LESCO {month:00}-{year % 100}");
            Purchase(data, catalog, null, start, "Shop rent, " + tag, 180_000m, Rent, "RENT " + tag, taxed: false);
            Purchase(data, catalog, null, start.AddDays(24), "Salaries, " + tag, 420_000m, Wages, "SAL " + tag, taxed: false);
        }

        // January's second lot from Chenab Looms, and February to date.
        Purchase(data, catalog, Chenab, new DateTime(2027, 1, 24), "Dyed lawn and cambric, Jan 2027", 980_000m, FabricBought, "CL/27/0148");
        Purchase(data, catalog, null, new DateTime(2027, 2, 1), "Shop rent, Feb 2027", 180_000m, Rent, "RENT Feb 2027", taxed: false);
        Purchase(data, catalog, Chenab, new DateTime(2027, 2, 3), "Greige and dyed cloth, Feb 2027", 1_260_000m, FabricBought, "CL/27/0163");
        Purchase(data, catalog, AlKarim, new DateTime(2027, 2, 5), "Bale wrapping and twine, Feb 2027", 22_000m, Packing, "AK-378", taxed: false);
    }

    private static void Purchase(CompanyData data, TaxCodeCatalog catalog, string? supplierId, DateTime on, string what, decimal amount, string category,
        string reference, bool taxed = true)
    {
        var parts = taxed ? TaxPartMath.Compute(catalog.Resolve("PK:standard", on)!, amount, false) : [];
        var tax = TaxPartMath.Tax(parts);
        data.Expenses.Add(new Expense
        {
            Id = $"EXP-PK-{data.Expenses.Count + 1:000}",
            SupplierId = supplierId,
            Date = on,
            Description = what,
            LineItems = [new LineItem { ProductId = "PRD-PK-" + category[7..], Description = what, Quantity = 1, UnitPrice = amount }],
            Quantity = 1,
            UnitPrice = amount,
            Amount = amount,
            TaxAmount = tax,
            TaxAmountUSD = tax,
            TaxCodeId = taxed ? "PK:standard" : null,
            TaxParts = parts,
            Total = amount + tax,
            TotalUSD = amount + tax,
            OriginalCurrency = "PKR",
            ReferenceNumber = reference,
            PaymentMethod = supplierId == null ? PaymentMethod.Cash : PaymentMethod.BankTransfer
        });
    }

    #endregion

    #region FBR Digital Invoicing

    private static readonly string[] Passed = ["SN001", "SN002", "SN008"];

    private static void Fbr(CompanyData data)
    {
        var settings = new PakistanEInvoiceSettings
        {
            Enabled = true,
            StartDate = LiveSince,
            Environment = EInvoiceEnvironment.Production,
            RegisteredName = "ZARNIGAR TEXTILES",
            Ntn = Ntn,
            Province = "PUNJAB",
            Activity = "Wholesaler",
            Sector = "Wholesale / Retails",
            WhitelistedIp = "203.0.113.58",
            TokenValidTo = new DateTime(2031, 9, 28),
            ScenariosPassed = new Dictionary<string, DateTime>
            {
                [Passed[0]] = new(2026, 9, 24, 11, 42, 0), [Passed[1]] = new(2026, 9, 24, 11, 58, 0), [Passed[2]] = new(2026, 9, 25, 10, 16, 0)
            }
        };
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Pakistan = settings,
            Credentials = new EInvoiceCredentials
            {
                FbrSandboxToken = "3b0d6f1e-84c2-3a57-9e1d-5c7a20b94f68",
                FbrProductionToken = "7c1e94d2-5b3a-3f08-9d47-2e6a81c0b5f3"
            }
        };

        var count = 0;
        foreach (var invoice in data.Invoices.Where(i => i.Status != InvoiceStatus.Draft && i.Id != RefusedInvoice).OrderBy(i => i.IssueDate))
        {
            count++;
            var sentAt = invoice.Id == PostedInvoice
                ? new DateTime(2027, 2, 6, 16, 20, 7, 413)
                : invoice.IssueDate.AddHours(10).AddMinutes(14 + count * 17 % 290).AddSeconds(count * 23 % 60).AddMilliseconds(count * 379 % 1000);
            var record = Posted(data, invoice, invoice.LineItems, sentAt, FbrDigitalInvoicing.SaleInvoiceType, null);
            if (invoice.Id == CancelledInIris)
            {
                var cancelledAt = new DateTime(2026, 12, 8, 10, 12, 0);
                record.Ids.FbrCancelledInIrisAt = cancelledAt;
                record.Log(cancelledAt, "Cancelled in IRIS: 700 m was typed for 650 m. Replaced by STI-2026-0157.");
            }
            invoice.EInvoice = record;
        }

        var refused = data.Invoices.Single(i => i.Id == RefusedInvoice);
        var at = new DateTime(2027, 2, 5, 12, 38, 44, 251);
        var rejected = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Pakistan,
            Format = EInvoiceFormat.FbrDigitalInvoice,
            Route = EInvoiceRouteKind.Direct,
            Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Rejected,
            IssuedAt = at,
            SentAt = at,
            DecidedAt = at.AddSeconds(2)
        };
        rejected.Log(at, "Posted to FBR through PRAL with the production token");
        rejected.Log(at.AddSeconds(2), "Refused by FBR, error 0106", EInvoiceHistoryState.Failed);
        var error = FbrDigitalInvoicing.Error("0106")!;
        rejected.Problems.Add(new EInvoiceProblem
        {
            Source = EInvoiceProblemSource.TaxSystem,
            Code = error.Code,
            SystemText = error.FbrText,
            Meaning = error.Meaning,
            WhatToDo = [.. error.WhatToDo],
            Field = new EInvoiceFieldRef { Target = error.Target, Name = error.Field }
        });
        refused.EInvoice = rejected;

        var posted = data.Invoices.Where(i => i.EInvoice is { Status: EInvoiceStatus.Accepted }).ToList();
        settings.LastAcceptedAt = posted.Max(i => i.EInvoice!.DecidedAt);
        settings.LastConnectedAt = settings.LastAcceptedAt;
    }

    /// <summary>The record of an invoice or debit note FBR accepted, with the number it gave and the JSON Argo posted.</summary>
    private static EInvoiceRecord Posted(CompanyData data, Invoice invoice, IReadOnlyList<LineItem> lines, DateTime sentAt, string type, string? reference)
    {
        var number = FbrDigitalInvoicing.InvoiceNumber(Ntn, sentAt);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Pakistan,
            Format = EInvoiceFormat.FbrDigitalInvoice,
            Route = EInvoiceRouteKind.Direct,
            Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Accepted,
            IssuedAt = sentAt,
            SentAt = sentAt,
            DecidedAt = sentAt.AddSeconds(2),
            Ids = new EInvoiceIdentifiers
            {
                FbrInvoiceNumber = number,
                FbrItemNumbers = lines.Select((_, i) => $"{number}-{i + 1}").ToList()
            }
        };
        record.FileName = $"{(reference == null ? invoice.InvoiceNumber : "DN")} {number}.json";
        record.File = Encoding.UTF8.GetBytes(Json(data, invoice, lines, sentAt, type, reference));
        record.Log(sentAt, "Posted to FBR through PRAL with the production token");
        record.Log(sentAt.AddSeconds(2), $"FBR accepted it as {number}");
        return record;
    }

    /// <summary>The invoice as the DI API's postinvoicedata takes it.</summary>
    private static string Json(CompanyData data, Invoice invoice, IReadOnlyList<LineItem> lines, DateTime sentAt, string type, string? reference)
    {
        var customer = data.GetCustomer(invoice.CustomerId)!;
        var buyer = FbrDigitalInvoicing.BuyerTypeOf(invoice, customer);
        string N(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        var items = FbrDigitalInvoicing.Lines(invoice, buyer, lines).Select(l => $$"""
                {
                  "hsCode": "{{l.Item.HsnCode}}",
                  "productDescription": "{{l.Item.Description}}",
                  "rate": "18%",
                  "uoM": "{{l.Item.Unit}}",
                  "quantity": {{N(l.Item.Quantity)}},
                  "totalValues": {{N(l.Total)}},
                  "valueSalesExcludingST": {{N(l.Value)}},
                  "fixedNotifiedValueOrRetailPrice": 0,
                  "salesTaxApplicable": {{N(l.SalesTax)}},
                  "salesTaxWithheldAtSource": 0,
                  "extraTax": "",
                  "furtherTax": {{N(l.FurtherTax)}},
                  "sroScheduleNo": "",
                  "fedPayable": 0,
                  "discount": 0,
                  "saleType": "{{FbrDigitalInvoicing.StandardSaleType}}",
                  "sroItemSerialNo": ""
                }
            """);
        return $$"""
            {
              "invoiceType": "{{type}}",
              "invoiceDate": "{{sentAt:yyyy-MM-dd}}",
              "sellerNTNCNIC": "{{Ntn}}",
              "sellerBusinessName": "ZARNIGAR TEXTILES",
              "sellerProvince": "PUNJAB",
              "sellerAddress": "{{data.Settings.Company.Address}}, Lahore",
              "buyerNTNCNIC": "{{new string((customer.TaxNumber ?? string.Empty).Where(char.IsDigit).ToArray())}}",
              "buyerBusinessName": "{{customer.CompanyName}}",
              "buyerProvince": "{{customer.Pakistan!.Province}}",
              "buyerAddress": "{{customer.Address.Street}}, {{customer.Address.City}}",
              "buyerRegistrationType": "{{(buyer == FbrBuyerType.Registered ? "Registered" : "Unregistered")}}",
              "invoiceRefNo": "{{reference}}",
              "items": [
            {{string.Join(",\n", items)}}
              ]
            }
            """;
    }

    /// <summary>Tariq Garments sent back 150 m of the sheeting on invoice 5, because the shade lot didn't match the sample.</summary>
    private static void DebitNote(CompanyData data)
    {
        var invoice = data.Invoices.Single(i => i.Id == ReturnedInvoice);
        var on = new DateTime(2027, 2, 3);
        var note = CorrectionNotes.StartCorrection(data, invoice, EInvoiceCountry.Pakistan, CorrectionKind.CreditPart, on);
        note.After!.Single(l => l.ProductId == Sheeting).Quantity -= 150;
        CorrectionNotes.FigureCorrection(data, invoice, note);
        note.FbrReason = "Goods returned";
        note.ReasonText = "150 m of PC sheeting returned: the shade lot did not match the approved sample.";
        note.CreatedAt = on.AddHours(11);
        // The trader keeps its debit notes in a series of their own, DN-2027-0001 and on.
        var numbering = DocumentNumbering.ForEInvoicing(data)!;
        numbering.KeepCorrectiveSeries();
        var claimed = numbering.Claim(note.Kind, on);
        note.Id = claimed.Number;
        note.Number = claimed.Number;
        note.Series = claimed.Series;
        CorrectionNotes.Issue(data, invoice, note);

        var taken = note.Before!.Where(l => l.ProductId == Sheeting).Select(l => l.Clone()).ToList();
        taken[0].Quantity = 150;
        note.EInvoice = Posted(data, invoice, taken, on.AddHours(11).AddMinutes(42).AddSeconds(18).AddMilliseconds(806), FbrDigitalInvoicing.DebitNoteType,
            invoice.EInvoice!.Ids.FbrInvoiceNumber);
        note.OriginalSystemId = invoice.EInvoice.Ids.FbrInvoiceNumber;
        note.SentAt = note.EInvoice.SentAt;
    }

    #endregion

    #region Returns

    /// <summary>Files October to December, each paid by CPR on the 14th, a day before the tax was due.</summary>
    private static void Returns(CompanyData data)
    {
        var rules = SalesTaxRulesService.Shared;
        var reg = data.Settings.Company.SalesTaxRegistrations[0];
        var ids = new IdGenerator(data);
        foreach (var row in SalesTaxPeriods.Rows(data, reg, Today, rules).Where(r => r.Period.Start < new DateTime(2027, 1, 1)).OrderBy(r => r.Period.Start))
        {
            var filing = SalesTaxReturns.NewFiling(data, reg, row.Period, rules);
            var paid = row.Period.Start.AddMonths(1).AddDays(13);
            filing.Id = ids.NextSalesTaxFilingId();
            filing.PaidDate = paid;
            filing.PaymentMethod = "CPR, internet banking";
            filing.ConfirmationNumber = $"CPR-IT-{paid:yyyyMMdd}-{4821 + row.Period.Start.Month}";
            filing.CreatedAt = paid;
            data.SalesTaxFilings.Add(filing);
        }
    }

    #endregion
}
