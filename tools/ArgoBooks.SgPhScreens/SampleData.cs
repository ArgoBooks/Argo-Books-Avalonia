using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Singapore;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.Philippines;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.SgPhScreens;

internal enum SampleBusiness { Cafe, Studio }

/// <summary>The design's two businesses, Moh Guan Coffee in Singapore and Amorsolo Creative Studio in Makati, whose books every screen figure comes from.</summary>
internal static partial class SampleData
{
    public const string CafeName = "Moh Guan Coffee Pte. Ltd.";
    public const string CafeUen = "202415877K";
    public const string StudioName = "Amorsolo Creative Studio, Inc.";
    public const string StudioTin = "008456219";
    public const string Bookkeeper = "Jun Dela Cruz";
    public const string Owner = "Maria Santos";

    /// <summary>The café's catering invoice the InvoiceNow details window opens on.</summary>
    public const string CateringInvoice = "INV-2026-0035";

    /// <summary>The customer whose Peppol ID the customer window shows.</summary>
    public const string DesignStudioId = "CUS-001";

    /// <summary>The studio's unpaid December invoice, printed as the sample invoice.</summary>
    public const string PrintedInvoice = "SI-000147";

    private static readonly SalesTaxRulesService Rules = SalesTaxRulesService.Shared;

    public static TaxRegistration Registration(CompanyData data) => data.Settings.Company.SalesTaxRegistrations.Single(r => r.IsHome);

    public static void Apply(CompanyData data, SampleBusiness business)
    {
        Clear(data);
        InvoiceTemplateFactory.EnsureDefaults(data);
        // The studio prints on the Classic layout, which keeps its registered name, VAT REG TIN and address together at the top, where BIR's sample invoice has them.
        var layout = business == SampleBusiness.Studio ? InvoiceTemplateType.Classic : InvoiceTemplateType.Professional;
        foreach (var template in data.InvoiceTemplates)
        {
            template.ShowLogo = false;
            template.IsDefault = template.BaseTemplate == layout;
        }
        data.Settings.Notifications.DueDateReminders = true;
        if (business == SampleBusiness.Cafe)
            Cafe(data);
        else
            Studio(data);
        foreach (var invoice in data.Invoices)
            InvoiceTotalsService.Recalculate(invoice, data.Payments);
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
        data.Categories.Clear();
        data.SalesTaxFilings.Clear();
        data.EventLog.Clear();
        data.CorrectionNotes = [];
        data.EInvoiceOutbox = [];
        data.IrasData = null;
        data.Settings.EInvoicing = null;
        data.Settings.Company.EInvoicing = null;
        data.Settings.Company.Philippines = null;
    }

    #region Shared builders

    private static decimal UsdRate(string currency) => currency == "SGD" ? 0.74m : 0.0172m;

    private static Address Place(string street, string city, string zip, string country) =>
        new() { Street = street, City = city, ZipCode = zip, Country = country };

    private static Revenue Sale(CompanyData data, string id, string codeId, decimal amount, DateTime date, string currency, string description, bool includesTax,
        string? customerId = null, string? invoiceId = null, List<LineItem>? lines = null)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, includesTax);
        var tax = TaxPartMath.Tax(parts);
        var total = includesTax ? amount : amount + tax;
        var sale = new Revenue
        {
            Id = id, Date = date, Description = description, OriginalCurrency = currency, CustomerId = customerId ?? string.Empty, InvoiceId = invoiceId ?? string.Empty,
            Quantity = 1, UnitPrice = total - tax, Amount = total - tax, Subtotal = total - tax, Total = total, TaxAmount = tax, TaxCodeId = codeId, TaxParts = parts,
            PaymentStatus = RevenuePaymentStatus.Paid, PaymentMethod = PaymentMethod.BankTransfer, LineItems = lines ?? [],
            CreatedAt = date.AddHours(20).ToUniversalTime()
        };
        UsdConversion.SetAmounts(sale, UsdRate(currency));
        data.Revenues.Add(sale);
        return sale;
    }

    private static Expense Purchase(CompanyData data, string id, string codeId, decimal amount, DateTime date, string currency, string description, string supplierId,
        string reference, string? productId = null, DateTime? enteredOn = null)
    {
        var parts = TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
        var tax = TaxPartMath.Tax(parts);
        var purchase = new Expense
        {
            Id = id, Date = date, Description = description, OriginalCurrency = currency, SupplierId = supplierId, ReferenceNumber = reference,
            Quantity = 1, UnitPrice = amount, Amount = amount, Total = amount + tax, TaxAmount = tax, TaxCodeId = codeId, TaxParts = parts,
            PaymentMethod = PaymentMethod.BankTransfer,
            LineItems = [new LineItem { Description = description, Quantity = 1, UnitPrice = amount, ProductId = productId, TaxCodeId = codeId }],
            CreatedAt = (enteredOn ?? date.AddDays(2)).AddHours(10).ToUniversalTime()
        };
        UsdConversion.SetAmounts(purchase, UsdRate(currency));
        data.Expenses.Add(purchase);
        return purchase;
    }

    /// <summary>An invoice with its lines before tax and the revenue sending it makes, which is what the returns count.</summary>
    private static Invoice Invoice(CompanyData data, string number, string customerId, DateTime issued, int days, string codeId, string currency, params (string Description, decimal Quantity, decimal Price)[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var items = lines.Select(l => new LineItem { Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, TaxCodeId = codeId }).ToList();
        var parts = InvoiceMath.TaxParts(items, 0m, 0m, 0m, id => catalog.Resolve(id, issued), pricesIncludeTax: false);
        var subtotal = InvoiceMath.Subtotal(items);
        var tax = TaxPartMath.Tax(parts);
        var template = InvoiceTemplateFactory.DefaultFor(data);
        var invoice = new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(days), OriginalCurrency = currency,
            LineItems = items, Subtotal = subtotal, TaxAmount = tax, TaxParts = parts, TaxRate = subtotal == 0 ? 0 : Math.Round(tax / subtotal * 100m, 2),
            Total = subtotal + tax, Balance = subtotal + tax, Status = InvoiceStatus.Sent, PassProcessingFee = false, TemplateId = template?.Id ?? string.Empty,
            ShowCompanyAddress = true, CreatedAt = issued.AddHours(9).ToUniversalTime(), UpdatedAt = issued.AddHours(9).ToUniversalTime()
        };
        invoice.TotalUSD = Math.Round(invoice.Total * UsdRate(currency), 2);
        data.Invoices.Add(invoice);
        Sale(data, "REV-" + number, codeId, subtotal, issued, currency, items[0].Description, includesTax: false, customerId, invoice.Id,
            [.. items.Select(l => l.Clone())]).PaymentStatus = RevenuePaymentStatus.Unpaid;
        return invoice;
    }

    private static Payment Pay(CompanyData data, Invoice invoice, decimal amount, DateTime date, string reference)
    {
        var payment = new Payment
        {
            Id = "PAY-" + reference, InvoiceId = invoice.Id, RevenueId = "REV-" + invoice.Id, CustomerId = invoice.CustomerId, Date = date,
            OriginalCurrency = invoice.OriginalCurrency, Amount = amount, AmountUSD = Math.Round(amount * UsdRate(invoice.OriginalCurrency), 2),
            ReferenceNumber = reference, PaymentMethod = PaymentMethod.BankTransfer
        };
        data.Payments.Add(payment);
        return payment;
    }

    #endregion

    #region Moh Guan Coffee

    private static void Cafe(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = CafeName;
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Singapore";
        company.ProvinceState = null;
        company.City = "Singapore";
        company.Address = "78 Moh Guan Terrace, #01-19";
        company.PostalCode = "162078";
        company.Email = "hello@mohguancoffee.sg";
        company.Phone = "6225 1078";
        company.Industry = "Café";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-SG", Country = "SG", AgencyId = "sg-iras", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular",
                Number = CafeUen
            }
        ];
        company.EInvoicing = new CompanyEInvoiceIdentity
        {
            LegalRegistrationId = CafeUen, ElectronicAddress = SingaporeIds.PeppolValue(CafeUen), ElectronicAddressScheme = SingaporeIds.PeppolScheme
        };
        data.Settings.Localization.Currency = "SGD";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        CafePeople(data);
        CafeQuarter(data, new DateTime(2026, 7, 1), 25, lateFitOut: true);
        FileQuarter(data, new DateTime(2026, 7, 1), new DateTime(2026, 10, 27, 15, 20, 0));
        // The fit-out bill reached the books in December, after the July to September return was filed.
        Purchase(data, "EXP-SG-FITOUT", "SG:gst", 38500.00m, new DateTime(2026, 9, 18), "SGD", "Kitchen fit-out, new espresso bar", "SUP-007", "BMW-2026-0918",
            enteredOn: new DateTime(2026, 12, 6));
        CafeQuarter(data, new DateTime(2026, 10, 1), 31, lateFitOut: false);
        InvoiceNow(data);
    }

    private static void CafePeople(CompanyData data)
    {
        void Customer(string id, string name, string contact, string uen, string street, string zip, string phone)
        {
            data.Customers.Add(new Customer
            {
                Id = id, Name = contact, CompanyName = name, Email = $"accounts@{name.Split(' ')[0].ToLowerInvariant()}.sg", TaxNumber = uen, Phone = "+65 " + phone,
                Address = Place(street, "Singapore", zip, "Singapore"),
                EInvoicing = new CustomerEInvoiceDetails
                {
                    IsConsumer = false, LegalId = uen, ElectronicAddress = SingaporeIds.PeppolValue(uen), ElectronicAddressScheme = SingaporeIds.PeppolScheme
                }
            });
        }

        Customer(DesignStudioId, "Tiong Bahru Design Studio Pte. Ltd.", "Rachel Goh", "201933614M", "55 Tiong Bahru Road, #02-03", "168716", "62218040");
        Customer("CUS-002", "Seng Poh Architects LLP", "Daniel Teo", "T18LL0442D", "8 Seng Poh Lane, #03-01", "160008", "62754410");
        Customer("CUS-003", "Kim Tian Dental Clinic Pte. Ltd.", "Dr Aisha Rahman", "201708251C", "16 Kim Tian Road, #01-12", "169254", "62731652");
        data.Customers.Add(new Customer
        {
            Id = "CUS-004", Name = "Lim Wei Jie", CompanyName = "Kedai Kopi Lama Sdn. Bhd.", Email = "order@kedaikopilama.my", Phone = "+60 72241850",
            Address = Place("21 Jalan Dhoby", "Johor Bahru", "80000", "Malaysia")
        });

        void Supplier(string id, string name, string gst)
        {
            data.Suppliers.Add(new Supplier { Id = id, Name = name, TaxNumber = gst, Address = Place(string.Empty, "Singapore", string.Empty, "Singapore") });
        }

        Supplier("SUP-001", "Tiong Hoe Coffee Roasters Pte. Ltd.", "201210443N");
        Supplier("SUP-002", "Island Dairy Supply Pte. Ltd.", "199804412K");
        Supplier("SUP-003", "Eng Hoon Properties Pte. Ltd.", "197702216E");
        Supplier("SUP-004", "SP Services Ltd.", "199504470N");
        Supplier("SUP-005", "Auntie Lim's Kueh", string.Empty);
        Supplier("SUP-006", "Orchid Car Leasing Pte. Ltd.", "200611809H");
        Supplier("SUP-007", "Bukit Merah Works Pte. Ltd.", "201524930R");
        Supplier("SUP-008", "Singapore Customs", string.Empty);
        data.Suppliers.Single(s => s.Id == "SUP-008").IsSingaporeCustoms = true;
    }

    /// <summary>A quarter of the café: till takings each day with GST in the price, catering invoices, a shipment of beans abroad, and the month's bills.</summary>
    private static void CafeQuarter(CompanyData data, DateTime start, int firstInvoice, bool lateFitOut)
    {
        var end = start.AddMonths(3).AddDays(-1);
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            var basic = day.DayOfWeek switch { DayOfWeek.Saturday => 2380m, DayOfWeek.Sunday => 2120m, _ => 1650m };
            var takings = basic + day.Day * 37 % 11 * 23.40m + (day.Month % 3) * 41.10m;
            Sale(data, $"REV-TILL-{day:yyyyMMdd}", "SG:gst", takings, day, "SGD", $"Till takings {day:d MMM}", includesTax: true);
        }

        var n = firstInvoice;
        string Next() => $"INV-2026-{n++:0000}";
        var m1 = start;
        var m2 = start.AddMonths(1);
        var m3 = start.AddMonths(2);
        Invoice(data, Next(), DesignStudioId, m1.AddDays(11), 30, "SG:gst", "SGD", ("Catering, breakfast for 30", 30, 18.00m), ("Coffee cart, half day", 1, 650.00m));
        Invoice(data, Next(), "CUS-002", m1.AddDays(23), 30, "SG:gst", "SGD", ("Office coffee subscription, " + m1.ToString("MMMM", CultureInfo.InvariantCulture), 1, 860.00m));
        Invoice(data, Next(), "CUS-003", m2.AddDays(6), 30, "SG:gst", "SGD", ("Catering, lunch for 45", 45, 24.00m));
        Invoice(data, Next(), "CUS-002", m2.AddDays(20), 30, "SG:gst", "SGD", ("Office coffee subscription, " + m2.ToString("MMMM", CultureInfo.InvariantCulture), 1, 860.00m));
        if (lateFitOut)
            Invoice(data, Next(), DesignStudioId, m3.AddDays(4), 30, "SG:gst", "SGD", ("Catering, launch party for 60", 60, 26.00m), ("Coffee cart, full day", 1, 1100.00m));
        else
            Invoice(data, Next(), DesignStudioId, m3.AddDays(4), 30, "SG:gst", "SGD", ("Catering, year-end party for 80", 80, 28.00m), ("Coffee cart, full day", 1, 1100.00m));
        Invoice(data, Next(), "CUS-002", m3.AddDays(18), 30, "SG:gst", "SGD", ("Office coffee subscription, " + m3.ToString("MMMM", CultureInfo.InvariantCulture), 1, 860.00m));

        Sale(data, $"REV-EXPORT-{start:yyyyMM}", "SG:export", lateFitOut ? 1800.00m : 2400.00m, m2.AddDays(13), "SGD", "Whole-bean coffee shipped to Johor Bahru", includesTax: false, "CUS-004");
        Sale(data, $"REV-INTEREST-{start:yyyyMM}", "SG:exempt-financial", lateFitOut ? 36.85m : 41.20m, end, "SGD", "Interest on business deposit account", includesTax: false);

        decimal[] beans = lateFitOut ? [5980m, 6120m, 6310m] : [6240m, 6480m, 7120m];
        decimal[] dairy = lateFitOut ? [2690m, 2720m, 2780m] : [2760m, 2840m, 3150m];
        decimal[] power = lateFitOut ? [1188.40m, 1203.90m, 1161.20m] : [1146.30m, 1098.70m, 1212.40m];
        decimal[] kueh = lateFitOut ? [1180m, 1220m, 1260m] : [1240m, 1310m, 1480m];
        for (var i = 0; i < 3; i++)
        {
            var month = start.AddMonths(i);
            var tag = month.ToString("yyyyMM", CultureInfo.InvariantCulture);
            Purchase(data, $"EXP-BEANS-{tag}", "SG:gst", beans[i], month.AddDays(4), "SGD", "Coffee beans", "SUP-001", $"THR-{tag}");
            Purchase(data, $"EXP-DAIRY-{tag}", "SG:gst", dairy[i], month.AddDays(9), "SGD", "Milk and dairy", "SUP-002", $"IDS-{tag}");
            Purchase(data, $"EXP-RENT-{tag}", "SG:gst", 9500.00m, month, "SGD", "Shop rent", "SUP-003", $"EHP-{tag}");
            Purchase(data, $"EXP-POWER-{tag}", "SG:gst", power[i], month.AddDays(14), "SGD", "Electricity and water", "SUP-004", $"SPS-{tag}");
            Purchase(data, $"EXP-KUEH-{tag}", "SG:none", kueh[i], month.AddDays(20), "SGD", "Kueh and pastries", "SUP-005", $"ALK-{tag}");
            Purchase(data, $"EXP-CAR-{tag}", "SG:motor-car-gst", 1420.00m, month.AddDays(1), "SGD", "Company car lease", "SUP-006", $"OCL-{tag}");
        }

        if (!lateFitOut)
            Purchase(data, "EXP-IMPORT-202611", "SG:gst", 4300.00m, new DateTime(2026, 11, 12), "SGD", "Import GST, espresso machine parts from Italy", "SUP-008", "IP-26111204518");
    }

    /// <summary>Files a quarter's GST F5 as it stood on the day, with the boxes kept for the F7 to compare against.</summary>
    private static void FileQuarter(CompanyData data, DateTime start, DateTime filedAt)
    {
        var reg = Registration(data);
        var period = new SalesTaxPeriods.Period(start, start.AddMonths(3).AddDays(-1), start.AddMonths(4).AddDays(-1));
        var filing = SalesTaxReturns.NewFiling(data, reg, period, Rules);
        filing.Id = "FIL-SG-" + start.ToString("yyyyMM", CultureInfo.InvariantCulture);
        filing.CreatedAt = filedAt.ToUniversalTime();
        filing.PaidDate = filedAt.Date;
        filing.ConfirmationNumber = "GST-F5-" + start.ToString("yyyyMM", CultureInfo.InvariantCulture) + "-4471";
        data.SalesTaxFilings.Add(filing);
    }

    /// <summary>InvoiceNow from the café's first day of registration: the access point account, a record for each catering invoice, and the data IRAS has had.</summary>
    private static void InvoiceNow(CompanyData data)
    {
        var from = new DateTime(2026, 7, 1);
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Singapore = new SingaporeEInvoiceSettings
            {
                Enabled = true, StartDate = from, Environment = EInvoiceEnvironment.Production, AccessPoint = "Storecove", LegalEntityId = "318224",
                PeppolIdActive = true, SendToIras = true, CorppassAuthorisedOn = new DateTime(2026, 6, 24), RequirementFrom = from, SummariseDailySales = true,
                LastConnectedAt = new DateTime(2026, 12, 31, 18, 5, 0), LastAcceptedAt = new DateTime(2026, 12, 19, 10, 42, 0)
            },
            Credentials = new EInvoiceCredentials { AccessPointApiKey = "sc_live_8f2d61b4a7e94c03b1d5" }
        };

        var iras = new List<IrasDataSubmission>();
        foreach (var invoice in data.Invoices.Where(i => i.CustomerId != "CUS-004").OrderBy(i => i.IssueDate))
        {
            var madeAt = invoice.IssueDate.AddHours(10).AddMinutes(invoice.IssueDate.Day * 7 % 50);
            var uuid = Uuid(invoice.InvoiceNumber);
            var waiting = invoice.IssueDate >= new DateTime(2026, 12, 18);
            var ids = new EInvoiceIdentifiers
            {
                ProviderName = "Storecove", AccessPointId = Uuid("storecove " + invoice.InvoiceNumber), Uuid = uuid, IrasStatus = waiting ? "Processing" : "Successful"
            };
            var record = new EInvoiceRecord
            {
                Country = EInvoiceCountry.Singapore, Format = EInvoiceFormat.UblPeppol, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Production,
                Status = EInvoiceStatus.Accepted, Ids = ids, IssuedAt = madeAt, SentAt = madeAt.AddSeconds(40), DecidedAt = madeAt.AddMinutes(1).AddSeconds(12)
            };
            record.Log(madeAt, "PINT SG invoice made and checked");
            record.Log(madeAt.AddSeconds(40), "Sent to Storecove");
            record.Log(madeAt.AddMinutes(1).AddSeconds(12), "Delivered to the customer's access point");
            if (!waiting)
                record.Log(madeAt.AddHours(2), "IRAS received the invoice data");
            invoice.EInvoice = record;
            iras.Add(new IrasDataSubmission
            {
                Id = "IRAS-" + invoice.InvoiceNumber, Kind = IrasDataKind.SaleOnNetwork, RecordIds = [invoice.Id], DocumentDate = invoice.IssueDate,
                DocumentNumber = invoice.InvoiceNumber, Party = data.GetCustomer(invoice.CustomerId)?.CompanyName ?? string.Empty, GstCode = "SR",
                Amount = invoice.Subtotal, Gst = invoice.TaxAmount, Uuid = uuid, Status = waiting ? IrasDataStatus.Processing : IrasDataStatus.Successful,
                SubmittedAt = madeAt.AddMinutes(2)
            });
        }

        foreach (var till in data.Revenues.Where(r => r.Id.StartsWith("REV-TILL-", StringComparison.Ordinal)))
        {
            var waiting = till.Date >= new DateTime(2026, 12, 30);
            iras.Add(new IrasDataSubmission
            {
                Id = "IRAS-" + till.Id, Kind = IrasDataKind.SaleOffNetwork, RecordIds = [till.Id], DocumentDate = till.Date,
                DocumentNumber = "TILL-" + till.Date.ToString("yyyyMMdd", CultureInfo.InvariantCulture), Party = SingaporeIds.Unnamed, GstCode = "SR",
                Amount = till.Total - till.TaxAmount, Gst = till.TaxAmount, Uuid = Uuid(till.Id),
                Status = waiting ? IrasDataStatus.Received : IrasDataStatus.Successful, SubmittedAt = till.Date.AddHours(23)
            });
        }

        // Import permits are outside the GST InvoiceNow Requirement, so the Customs bill stays out of what IRAS is sent.
        foreach (var purchase in data.Expenses.Where(e => e.TaxAmount != 0 && e.TaxCodeId == "SG:gst" && e.SupplierId != "SUP-008"))
        {
            var onNetwork = purchase.SupplierId is "SUP-001" or "SUP-002" or "SUP-003";
            iras.Add(new IrasDataSubmission
            {
                Id = "IRAS-" + purchase.Id, Kind = onNetwork ? IrasDataKind.PurchaseOnNetwork : IrasDataKind.PurchaseOffNetwork, RecordIds = [purchase.Id],
                DocumentDate = purchase.Date, DocumentNumber = purchase.ReferenceNumber, Party = data.GetSupplier(purchase.SupplierId ?? string.Empty)?.Name ?? string.Empty,
                GstCode = "TX", Amount = purchase.Total - purchase.TaxAmount, Gst = purchase.TaxAmount,
                Uuid = Uuid(purchase.Id), Status = purchase.Id == "EXP-SG-FITOUT" ? IrasDataStatus.Waiting : IrasDataStatus.Successful,
                SubmittedAt = purchase.CreatedAt.AddHours(1)
            });
        }

        data.IrasData = iras;
    }

    private static string Uuid(string seed)
    {
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(seed));
        return new Guid(hash).ToString();
    }

    #endregion

    #region Amorsolo Creative Studio

    private static void Studio(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = StudioName;
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Philippines";
        company.ProvinceState = null;
        company.City = "Makati City";
        company.Address = "Unit 1204, 117 Dela Rosa Street, Legaspi Village";
        company.PostalCode = "1229";
        company.Email = "studio@amorsolocreative.ph";
        company.Phone = "(02) 8812 4470";
        company.Industry = "Graphic design services";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration
            {
                Id = "REG-PH", Country = "PH", AgencyId = "ph-bir", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular",
                Number = "008-456-219-00000"
            }
        ];
        data.Settings.Localization.Currency = "PHP";
        data.Settings.Localization.DateFormat = "MM/DD/YYYY";
        company.Philippines = new CompanyPhilippines
        {
            Tin = StudioTin, BranchCode = "00000", Rdo = "050", RdoName = "South Makati", VatRegistered = true,
            Cas = new BirCasRegistration
            {
                AcNumber = "AC_050_012026_000087", AcIssuedOn = new DateTime(2026, 1, 12), AppliedOn = new DateTime(2026, 1, 8), Version = AppInfo.VersionNumber,
                SeriesFrom = "SI-000001", SeriesTo = "SI-999999", Signatory = Owner, SignatoryPosition = "President",
                Users = [new BirUser { Name = Owner, Role = "President. Approves invoices and signs the Sworn Statement." },
                         new BirUser { Name = Bookkeeper, Role = "Bookkeeper. Records sales, collections and purchases." }],
                ChangeNotices = [BirPapers.WithholdingLineChange()]
            },
            WithholdingCustomers =
            [
                new BirWithholdingCustomer { CustomerId = "CUS-001", Percent = 2m },
                new BirWithholdingCustomer { CustomerId = "CUS-002", Percent = 2m },
                new BirWithholdingCustomer { CustomerId = "CUS-003", Percent = 2m },
            ],
            FiledWithholding = FiledBefore(new DateTime(2026, 12, 1))
        };

        StudioPeople(data);
        StudioBooks(data);
        WithholdingScreens.Apply(data);
        StudioEvents(data);
        StudioVoids(data);
    }

    private static List<BirFiledForm> FiledBefore(DateTime month)
    {
        var filed = new List<BirFiledForm>();
        for (var m = new DateTime(month.Year, 1, 1); m < month; m = m.AddMonths(1))
        {
            if (m.Month % 3 != 0)
                filed.Add(new BirFiledForm { Key = PhBirDueDates.RemittanceKey(m), FiledOn = new DateTime(m.Year, m.Month, 10).AddMonths(1) });
            else
            {
                var quarter = m.AddMonths(-2);
                filed.Add(new BirFiledForm { Key = PhBirDueDates.CertificatesKey(quarter), FiledOn = new DateTime(m.Year, m.Month, 20).AddMonths(1) });
                filed.Add(new BirFiledForm { Key = PhBirDueDates.WithholdingReturnKey(quarter), FiledOn = new DateTime(m.Year, m.Month, 28).AddMonths(1) });
            }
        }
        return filed;
    }

    private static void StudioPeople(CompanyData data)
    {
        void Customer(string id, string name, string contact, string tin, string street, string city, string zip, string phone)
        {
            data.Customers.Add(new Customer
            {
                Id = id, Name = contact, CompanyName = name, TaxNumber = tin, Email = $"ap@{name.Split(' ')[0].ToLowerInvariant()}.com.ph", Phone = "+63 " + phone,
                Address = Place(street, city, zip, "Philippines")
            });
        }

        Customer("CUS-001", "Bantayan Land Corporation", "Carlo Reyes", "000-153-790-00000", "32nd Street corner 5th Avenue, Bonifacio Global City", "Taguig City", "1634", "288195500");
        Customer("CUS-002", "Pasig River Foods, Inc.", "Liza Mendoza", "004-512-388-00000", "88 Shaw Boulevard", "Pasig City", "1603", "286311240");
        Customer("CUS-003", "Luzon Digital Bank, Inc.", "Paolo Villanueva", "009-221-604-00000", "6750 Ayala Avenue", "Makati City", "1226", "288852300");
        Customer("CUS-004", "Café Intramuros", "Tess Aquino", "445-118-902-00000", "21 General Luna Street, Intramuros", "Manila", "1002", "285279016");

        void Supplier(string id, string name, string tin, string street, string city)
        {
            data.Suppliers.Add(new Supplier { Id = id, Name = name, TaxNumber = tin, Address = Place(street, city, string.Empty, "Philippines") });
        }

        Supplier("SUP-001", "Legaspi Towers Leasing Corp.", "002-318-774-00000", "117 Dela Rosa Street, Legaspi Village", "Makati City");
        Supplier("SUP-002", "Makati Power Distribution Co.", "000-101-509-00000", "Ortigas Avenue", "Pasig City");
        Supplier("SUP-003", "Metro Fiber Telecom, Inc.", "005-224-916-00000", "Ayala Avenue", "Makati City");
        Supplier("SUP-004", "Manila Print Hub, Inc.", "007-631-208-00000", "1440 Pasong Tamo", "Makati City");
        Supplier("SUP-005", "Bea Lorenzo", "318-220-145-00000", "14 Kalayaan Avenue", "Quezon City");

        void Category(string id, string name)
        {
            data.Categories.Add(new Category { Id = id, Name = name, Type = CategoryType.Expense });
            data.Products.Add(new Product { Id = "PRD-" + id, Name = name, CategoryId = id });
        }

        Category("CAT-PH-01", "Communication");
        Category("CAT-PH-02", "Light and Power");
        Category("CAT-PH-03", "Printing and Supplies");
        Category("CAT-PH-04", "Professional Fees");
        Category("CAT-PH-05", "Rent");
    }

    private static readonly (string Customer, string What, decimal Amount)[][] StudioMonths =
    [
        [("CUS-001", "Brand campaign design, phase 1", 180000m), ("CUS-002", "Packaging design, 6 SKUs", 96000m), ("CUS-004", "Menu and signage design", 28500m)],
        [("CUS-003", "App illustration set", 145000m), ("CUS-001", "Brand campaign design, phase 2", 180000m), ("CUS-002", "Label refresh, 3 SKUs", 42000m)],
        [("CUS-001", "Brand campaign design, phase 3", 180000m), ("CUS-003", "Website illustrations", 118000m), ("CUS-004", "Loyalty card and stickers", 16800m)],
        [("CUS-002", "Packaging design, holiday range", 104000m), ("CUS-003", "Social media templates", 58000m), ("CUS-001", "Showroom wayfinding", 152000m)],
        [("CUS-001", "Brand campaign design, phase 4", 180000m), ("CUS-002", "Trade fair booth graphics", 88000m), ("CUS-004", "Holiday menu design", 14500m)],
        [("CUS-003", "Annual report layout", 220000m), ("CUS-001", "Brand guidelines book", 136000m), ("CUS-002", "Catalogue design", 92000m)],
    ];

    /// <summary>July to December 2026: three service invoices a month, each collected a month later less the tax the customer withholds, and the month's bills.</summary>
    private static void StudioBooks(CompanyData data)
    {
        var number = 129;
        var receipt = 201;
        var invoices = new List<Invoice>();
        for (var m = 0; m < 6; m++)
        {
            var month = new DateTime(2026, 7, 1).AddMonths(m);
            var days = new[] { 3, 12, 21 };
            for (var i = 0; i < 3; i++)
            {
                var (customer, what, amount) = StudioMonths[m][i];
                var issued = month.AddDays(days[i] - 1);
                // The studio voided SI-000146 in December, typed for the wrong client, so the series goes on from 147.
                if (number == 146)
                    number++;
                var invoice = Invoice(data, $"SI-{number++:000000}", customer, issued, 30, "PH:vat", "PHP", (what, 1, amount));
                invoice.BirCwt = BirWithholding.Sale(data, invoice);
                invoice.Balance = invoice.Total - BirBooks.WithheldOn(invoice);
                invoices.Add(invoice);
            }
        }

        foreach (var invoice in invoices.Where(i => i.IssueDate.AddDays(30) <= new DateTime(2026, 12, 31)))
        {
            var paidOn = invoice.IssueDate.AddDays(invoice.IssueDate.Day % 2 == 0 ? 28 : 30);
            var net = invoice.Total - BirBooks.WithheldOn(invoice);
            Pay(data, invoice, net, paidOn, $"CR-{receipt++:000000}");
        }

        for (var m = 0; m < 6; m++)
        {
            var month = new DateTime(2026, 7, 1).AddMonths(m);
            var tag = month.ToString("yyyyMM", CultureInfo.InvariantCulture);
            Purchase(data, $"EXP-PH-RENT-{tag}", "PH:vat", 85000.00m, month.AddDays(4), "PHP", "Office rent", "SUP-001", $"LTL-{tag}", "PRD-CAT-PH-05");
            Purchase(data, $"EXP-PH-POWER-{tag}", "PH:vat", 18400.00m + m * 310m, month.AddDays(13), "PHP", "Electricity", "SUP-002", $"MPD-{tag}", "PRD-CAT-PH-02");
            Purchase(data, $"EXP-PH-NET-{tag}", "PH:vat", 4990.00m, month.AddDays(16), "PHP", "Fiber internet", "SUP-003", $"MFT-{tag}", "PRD-CAT-PH-01");
            Purchase(data, $"EXP-PH-PRINT-{tag}", "PH:vat", 12600.00m + m % 3 * 1850m, month.AddDays(18), "PHP", "Proof prints and mock-ups", "SUP-004", $"MPH-{tag}", "PRD-CAT-PH-03");
            Purchase(data, $"EXP-PH-FREE-{tag}", "PH:exempt", 35000.00m, month.AddDays(24), "PHP", "Freelance illustration", "SUP-005", $"BL-{tag}", "PRD-CAT-PH-04");
        }

        var reg = Registration(data);
        var q3 = new SalesTaxPeriods.Period(new DateTime(2026, 7, 1), new DateTime(2026, 9, 30), new DateTime(2026, 10, 25));
        var filing = SalesTaxReturns.NewFiling(data, reg, q3, Rules);
        filing.Id = "FIL-PH-202607";
        filing.CreatedAt = new DateTime(2026, 10, 22, 14, 10, 0).ToUniversalTime();
        filing.PaidDate = new DateTime(2026, 10, 22);
        filing.ConfirmationNumber = "2550Q-Q3-0871";
        data.SalesTaxFilings.Add(filing);
    }

    /// <summary>December's changes as the audit trail keeps them, with who made each one.</summary>
    private static void StudioEvents(CompanyData data)
    {
        var events = new List<AuditEvent>();
        void Event(DateTime local, AuditAction action, string type, string name, string description, string by, Dictionary<string, FieldChange>? changes = null, string? note = null)
        {
            events.Add(new AuditEvent
            {
                Id = "EVT-" + (events.Count + 1), Timestamp = DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime(), Action = action,
                EntityType = type, EntityName = name, Description = description, By = by, Changes = changes, Note = note, IsSaved = true
            });
        }

        string Money(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);
        var december = new DateTime(2026, 12, 1);
        foreach (var invoice in data.Invoices.Where(i => i.IssueDate >= december))
        {
            var customer = data.GetCustomer(invoice.CustomerId)?.CompanyName ?? string.Empty;
            Event(invoice.IssueDate.AddHours(9).AddMinutes(14), AuditAction.Added, "Invoice", invoice.InvoiceNumber,
                $"Service invoice {invoice.InvoiceNumber} to {customer}, {Money(invoice.Total)}", Bookkeeper);
        }

        Event(new DateTime(2026, 12, 21, 9, 2, 0), AuditAction.Added, "Invoice", "SI-000146", "Service invoice SI-000146 to Luzon Digital Bank, Inc., 103,040.00", Bookkeeper);
        Event(new DateTime(2026, 12, 21, 9, 31, 0), AuditAction.Deleted, "Invoice", "SI-000146", "Voided service invoice SI-000146", Owner,
            note: "Typed for the wrong client. Reissued to Pasig River Foods, Inc. as SI-000147.");

        foreach (var payment in data.Payments.Where(p => p.Date >= december))
        {
            var invoice = data.Invoices.First(i => i.Id == payment.InvoiceId);
            Event(payment.Date.AddHours(15).AddMinutes(payment.Date.Day), AuditAction.Added, "Payment", payment.ReferenceNumber ?? string.Empty,
                $"Collection {payment.ReferenceNumber} on {invoice.InvoiceNumber}, {Money(payment.Amount)}", Bookkeeper);
        }

        foreach (var purchase in data.Expenses.Where(e => e.Date >= december && e.Id != "EXP-PH-POWER-202612"))
        {
            var supplier = data.GetSupplier(purchase.SupplierId ?? string.Empty)?.Name ?? string.Empty;
            Event(purchase.Date.AddDays(1).AddHours(10).AddMinutes(purchase.Date.Day * 3 % 50), AuditAction.Added, "Expense", purchase.ReferenceNumber,
                $"{purchase.Description} from {supplier}, {Money(purchase.Total)}", Bookkeeper);
        }

        // The December electricity bill was keyed from the meter estimate, so it was voided and entered again from the bill.
        var power = data.Expenses.Single(e => e.Id == "EXP-PH-POWER-202612");
        Event(power.Date.AddDays(1).AddHours(10).AddMinutes(42), AuditAction.Added, "Expense", power.ReferenceNumber,
            $"Electricity from Makati Power Distribution Co., {Money(power.Total - 1008m)}", Bookkeeper);
        Event(power.Date.AddDays(2).AddHours(11).AddMinutes(8), AuditAction.Deleted, "Expense", power.ReferenceNumber,
            $"Voided expense {power.ReferenceNumber}", Owner, note: "Keyed from the meter estimate. Entered again from the bill.");
        Event(power.Date.AddDays(2).AddHours(11).AddMinutes(20), AuditAction.Added, "Expense", power.ReferenceNumber,
            $"Electricity from Makati Power Distribution Co., {Money(power.Total)}", Bookkeeper);

        Event(new DateTime(2026, 12, 29, 16, 40, 0), AuditAction.Modified, "Customer", "Luzon Digital Bank, Inc.", "Customer Luzon Digital Bank, Inc.", Bookkeeper,
            new Dictionary<string, FieldChange> { ["Address"] = new() { OldValue = "6766 Ayala Avenue, Makati City", NewValue = "6750 Ayala Avenue, Makati City" } });

        data.EventLog.AddRange(events.OrderBy(e => e.Timestamp));
    }

    #endregion
}
