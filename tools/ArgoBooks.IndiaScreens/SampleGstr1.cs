using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>
/// The shop's December 2026 sales as design section 3 gives them (S15 and S16): nine invoices to businesses, Ravi Menon's in table 5,
/// 53 counter sales, a credit note to Kothari Developers and INV/26-27/0420 cancelled.
/// </summary>
internal static class SampleGstr1
{
    private const string Table = "PRD-TABLE", Chair = "PRD-CHAIR", Stool = "PRD-STOOL", Lamp = "PRD-LAMP", Curtain = "PRD-CURTAIN", Fitting = "PRD-FIT";
    private const string Cafe = "CUS-CAFE", Goa = "CUS-GOA", Ravi = "CUS-RAVI", Kothari = "CUS-KOTHARI", WalkIn = "CUS-WALKIN",
        GoaHome = "CUS-GOA-HOME", Surat = "CUS-SURAT", Sharma = "CUS-SHARMA";

    /// <summary>The GSTR-1 window on December, or on the IFF for November when <paramref name="iff"/> is set and the shop files quarterly.</summary>
    public static Gstr1ModalViewModel Window(bool iff = false, Action<CompanyData>? change = null)
    {
        var data = December();
        var reg = IndiaCompany.GstRegistration(data)!;
        if (iff)
        {
            reg.Frequency = SalesTaxFrequency.Quarterly;
            foreach (var number in new[] { 405, 412, 416 })
                data.Invoices.Single(i => i.Series?.Number == number).IssueDate = new DateTime(2026, 11, 10 + number % 10);
            data.GstNotes!.Clear();
            data.Expenses[0].Date = new DateTime(2026, 11, 2);
        }

        change?.Invoke(data);
        var entry = GstReturnList.For(data, reg, new DateTime(2026, 4, 1), IndiaSampleViewModel.Today, SalesTaxRulesService.Shared, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == (iff ? Gstr1.IffId : Gstr1.ReturnId) && e.Return.PeriodStart == new DateTime(2026, iff ? 11 : 12, 1));
        var window = new Gstr1ModalViewModel(() => data, SalesTaxRulesService.Shared, () => true, _ => Task.FromResult<string?>(null), _ => { }, _ => { });
        window.Open(entry);
        return window;
    }

    /// <summary>
    /// The changes window on December once its GSTR-1 was filed on 10 January (S17): INV/26-27/0430, a ₹16,000 counter sale on 14 December,
    /// has since been given to Sharma Interiors with its GSTIN; <paramref name="change"/> makes any further change to the books.
    /// </summary>
    public static Gstr1ChangesModalViewModel Changes(Action<CompanyData>? change = null)
    {
        var data = December();
        var reg = IndiaCompany.GstRegistration(data)!;
        var target = InvoiceNumbered(data, 430);
        var chairAndStools = InvoiceNumbered(data, 413);
        var fitting = InvoiceNumbered(data, 461);
        // INV/26-27/0430 takes over a chair, two stools and a fitting so it comes to ₹16,000 at 18% while December's totals stay section 3's.
        var curtains = target.LineItems.ToList();
        Relines(target, [.. chairAndStools.LineItems, .. fitting.LineItems]);
        Relines(chairAndStools, curtains);
        target.IssueDate = new DateTime(2026, 12, 14);
        fitting.Status = InvoiceStatus.Cancelled;
        Customer(data, Sharma, "Sharma Interiors Pvt Ltd", "27AAQCS5512K1ZW", "Pune", "MH");

        var filing = Entry(data, reg, Gstr1.ReturnId, new DateTime(2027, 1, 11));
        var (filed, _) = GstFilings.Record(data, reg, filing.Return, filing.Figures, new GstFilingDetails(IndiaSampleViewModel.GstR1Filed, "AA2712260012345"));
        GstFilings.Add(data, filed, null);
        target.CustomerId = Sharma;
        change?.Invoke(data);

        var window = new Gstr1ChangesModalViewModel(() => data, SalesTaxRulesService.Shared, () => IndiaSampleViewModel.Today, _ => Task.FromResult<string?>(null), _ => { });
        window.Open(Entry(data, reg, Gstr1.ReturnId, IndiaSampleViewModel.Today));
        return window;
    }

    /// <summary>Marks December's GSTR-3B filed on the books, which closes GSTR-1A.</summary>
    public static void FileGstr3b(CompanyData data)
    {
        var reg = IndiaCompany.GstRegistration(data)!;
        var entry = Entry(data, reg, "gstr-3b", IndiaSampleViewModel.Today);
        var (filed, payment) = GstFilings.Record(data, reg, entry.Return, entry.Figures, new GstFilingDetails(new DateTime(2027, 1, 14)));
        GstFilings.Add(data, filed, payment);
    }

    /// <summary>Puts a lamp on Café Mocha's INV/26-27/0438, an amount GSTR-1A can take.</summary>
    public static void AddLampForCafe(CompanyData data) => InvoiceNumbered(data, 438).LineItems.Add(Line(data, Lamp, 1));

    private static GstReturnEntry Entry(CompanyData data, TaxRegistration reg, string returnId, DateTime today) =>
        GstReturnList.For(data, reg, new DateTime(2026, 4, 1), today, SalesTaxRulesService.Shared, new GstReturnBooks())
            .Single(e => e.Return.Rule.Id == returnId && e.Return.PeriodStart == new DateTime(2026, 12, 1));

    private static Invoice InvoiceNumbered(CompanyData data, int number) => data.Invoices.Single(i => i.Series?.Number == number);

    private static void Relines(Invoice invoice, List<LineItem> lines)
    {
        invoice.LineItems = lines;
        invoice.Subtotal = lines.Sum(l => l.Subtotal);
        invoice.Total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        invoice.Balance = invoice.Total;
    }

    private static CompanyData December()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = IndiaSampleViewModel.CompanyName;
        company.City = "Pune";
        company.ProvinceState = "MH";
        company.Country = "India";
        company.India = new CompanyIndia { Pan = "AKXPD4821M", TurnoverLastYear = 2_40_00_000m };
        data.Settings.Localization.Currency = "INR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-GST", Country = "IN", AgencyId = IndiaCompany.GstAgencyId, IsHome = true, Number = IndiaSampleViewModel.Gstin,
            FilingMethodId = "regular", YearStartMonth = 4
        });

        Product(data, Table, "Teak dining table, 6-seater", 38_000m, "9403", "NOS", 18m);
        Product(data, Chair, "Office chair, high back", 6_400m, "9401", "NOS", 18m);
        Product(data, Stool, "Bar stool, sheesham", 4_500m, "9401", "NOS", 18m);
        Product(data, Lamp, "Pendant lamp, brass", 3_200m, "9405", "NOS", 18m);
        Product(data, Curtain, "Cotton curtain panel", 1_450m, "6303", "NOS", 5m);
        Product(data, Fitting, "Fitting and installation", 0m, "9987", null, 18m, service: true);

        Customer(data, Cafe, "Café Mocha Hospitality LLP", "27AAJFC8821P1ZT", "Pune", "MH");
        Customer(data, Goa, "Goa Coastal Resorts Pvt Ltd", "30AACCG4410H1ZB", "Bardez", "GA");
        Customer(data, Ravi, "Ravi Menon", null, "Bengaluru", "KA");
        Customer(data, Kothari, "Kothari Developers LLP", "27AAKFK3302L1ZA", "Pune", "MH");
        Customer(data, WalkIn, "Walk-in customer", null, "Pune", "MH");
        Customer(data, GoaHome, "Anita Fernandes", null, "Panaji", "GA");
        Customer(data, Surat, "Harsh Patel", null, "Surat", "GJ");

        Sale(data, 399, 1, Kothari, Line(data, Table, 1), Line(data, Chair, 4), Line(data, Fitting, 1, 4_400m));
        Sale(data, 405, 5, Cafe, Line(data, Chair, 7), Line(data, Fitting, 1, 2_800m));
        Sale(data, 412, 9, Kothari, Line(data, Chair, 8), Line(data, Fitting, 1, 8_800m));
        Sale(data, 416, 11, Goa, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Fitting, 1, 4_000m, "IN:igst-18"));
        Sale(data, 425, 15, Kothari, Line(data, Table, 1), Line(data, Chair, 1), Line(data, Fitting, 1, 1_600m));
        Sale(data, 438, 21, Cafe, Line(data, Stool, 6), Line(data, Lamp, 2), Line(data, Fitting, 1, 2_600m));
        Sale(data, 444, 23, Kothari, Line(data, Chair, 10), Line(data, Lamp, 5), Line(data, Fitting, 1, 400m));
        Sale(data, 449, 26, Goa, Line(data, Stool, 6, code: "IN:igst-18"), Line(data, Fitting, 1, 3_000m, "IN:igst-18"));
        Sale(data, 457, 29, Kothari, Line(data, Table, 1));
        Sale(data, 451, 27, Ravi, Line(data, Table, 2, code: "IN:igst-18"), Line(data, Chair, 6, code: "IN:igst-18"),
            Line(data, Fitting, 1, 5_600m, "IN:igst-18"));

        // Counter sales fill every other number from 0398 to 0461, leaving out the cancelled 0420.
        var counter = new Queue<int>(Enumerable.Range(398, 64).Where(n => n is not (399 or 405 or 412 or 416 or 425 or 438 or 444 or 449 or 457 or 451 or 420)));
        void Counter(string customer, params LineItem[] lines)
        {
            int number = counter.Dequeue();
            Sale(data, number, Math.Min(31, 1 + (number - 398) / 2), customer, lines);
        }

        Counter(GoaHome, Line(data, Chair, 2, code: "IN:igst-18"), Line(data, Stool, 2, 3_600m, "IN:igst-18"));
        Counter(Surat, Line(data, Chair, 2, 6_000m, "IN:igst-18"));
        for (int i = 0; i < 10; i++) Counter(WalkIn, Line(data, Chair, 2), Line(data, Lamp, 3));
        for (int i = 0; i < 5; i++) Counter(WalkIn, Line(data, Chair, 1), Line(data, Stool, 2, 4_000m));
        for (int i = 0; i < 20; i++) Counter(WalkIn, Line(data, Curtain, 5, code: "IN:cgst-sgst-5"));
        for (int i = 0; i < 6; i++) Counter(WalkIn, Line(data, Table, 1));
        for (int i = 0; i < 10; i++) Counter(WalkIn, Line(data, Fitting, 1, 1_600m));
        Sale(data, 420, 13, WalkIn, Line(data, Lamp, 1)).Status = InvoiceStatus.Cancelled;

        data.GstNotes =
        [
            new GstNote
            {
                Id = "CN/26-27/0009", Number = "CN/26-27/0009", Kind = IndiaDocumentKind.CreditNote, Date = new DateTime(2026, 12, 18),
                InvoiceId = "INV/26-27/0412", CustomerId = Kothari, Status = GstNoteStatus.Issued,
                Series = new SeriesNumber { Kind = IndiaDocumentKind.CreditNote, Year = 2026, Number = 9 },
                Lines =
                [
                    new GstNoteLine { LineIndex = 0, Hsn = "9401", GstUnit = "NOS", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Quantity = 2, Taxable = 12_800m },
                    new GstNoteLine { LineIndex = 1, Hsn = "9987", GstRate = 18m, TaxCodeId = "IN:cgst-sgst-18", Taxable = 5_200m }
                ],
                Taxable = 18_000m, Tax = 3_240m, Total = 21_240m
            }
        ];

        Voucher(data, "EXP-SI-1", 10, new DateTime(2026, 12, 1));
        Voucher(data, "EXP-SI-2", 11, new DateTime(2026, 12, 15));
        return data;
    }

    private static void Product(CompanyData data, string id, string name, decimal price, string hsn, string? unit, decimal rate, bool service = false) =>
        data.Products.Add(new Product
        {
            Id = id, Name = name, UnitPrice = price, ItemType = service ? "Service" : "Product",
            India = new ProductIndia { HsnCode = hsn, GstUnit = unit, GstRate = rate }
        });

    private static void Customer(CompanyData data, string id, string name, string? gstin, string city, string state) =>
        data.Customers.Add(new Customer { Id = id, Name = name, TaxNumber = gstin, Address = new Address { City = city, State = state, Country = "India" } });

    private static LineItem Line(CompanyData data, string productId, decimal quantity, decimal? price = null, string code = "IN:cgst-sgst-18")
    {
        var product = data.GetProduct(productId)!;
        return new LineItem
        {
            ProductId = productId, Description = product.Name, Quantity = quantity, UnitPrice = price ?? product.UnitPrice,
            TaxCodeId = code, HsnCode = product.India!.HsnCode, GstUnit = product.India.GstUnit, GstRate = product.India.GstRate
        };
    }

    private static Invoice Sale(CompanyData data, int number, int day, string customerId, params LineItem[] lines)
    {
        string printed = $"INV/26-27/{number:D4}";
        decimal total = lines.Sum(l => Math.Round(l.Subtotal * (1m + (IndiaInvoices.RateInCode(l.TaxCodeId) ?? 0m) / 100m), 2));
        var invoice = new Invoice
        {
            Id = printed, InvoiceNumber = printed, CustomerId = customerId, IssueDate = new DateTime(2026, 12, day), DueDate = new DateTime(2027, 1, 5),
            LineItems = [.. lines], Subtotal = lines.Sum(l => l.Subtotal), Total = total, Balance = total, OriginalCurrency = "INR",
            Status = InvoiceStatus.Sent, Series = new SeriesNumber { Kind = IndiaDocumentKind.TaxInvoice, Year = 2026, Number = number }
        };
        data.Invoices.Add(invoice);
        return invoice;
    }

    private static void Voucher(CompanyData data, string id, int number, DateTime date) =>
        data.Expenses.Add(new Expense
        {
            Id = id, Date = date, OriginalCurrency = "INR", Total = 10_000m, TotalUSD = 10_000m,
            Gst = new ExpenseGst
            {
                SelfInvoice = new GstDocument
                {
                    Number = $"SI/26-27/{number:D4}", Date = date, Series = new SeriesNumber { Kind = IndiaDocumentKind.SelfInvoice, Year = 2026, Number = number }
                },
                PaymentVoucher = new GstDocument
                {
                    Number = $"PV/26-27/{number:D4}", Date = date, Series = new SeriesNumber { Kind = IndiaDocumentKind.PaymentVoucher, Year = 2026, Number = number }
                }
            }
        });
}
