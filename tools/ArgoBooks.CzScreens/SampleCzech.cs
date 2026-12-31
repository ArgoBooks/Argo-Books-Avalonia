using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Czech;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Czech;

namespace ArgoBooks.CzScreens;

/// <summary>Jana Dvořáková, a graphic designer in Brno on the flat tax, as of Monday 15 November 2027.</summary>
internal static class SampleCzech
{
    public const string CompanyName = "Jana Dvořáková";
    public const string Ico = "08763453";
    public const string Dic = "CZ8857121009";
    public const string BankAccount = "19-2000145399/0800";

    public static readonly DateTime Today = new(2027, 11, 15);

    public const string PdfInvoiceId = "INV-CZ-2027041";
    public const string DraftInvoiceId = "INV-CZ-2027042";

    private const string Bakery = "CUS-CZ-1";
    private const string Winery = "CUS-CZ-2";
    private const string Cafe = "CUS-CZ-3";
    private const string Bookshop = "CUS-CZ-4";
    private const string DanceStudio = "CUS-CZ-5";

    // The paid invoices of the year before the one in the screens, by customer, so the year's income comes to CZK 1,184,500.
    private static readonly decimal[] Amounts = [18_200, 24_500, 32_000, 41_800, 12_900, 27_600, 36_500, 23_400, 30_100, 29_600];
    private static readonly string[] Rotation = [Bakery, Winery, Cafe, Bookshop, DanceStudio, Winery, Bakery, Cafe, Bookshop, DanceStudio];
    private const decimal YearIncome = 1_184_500;

    public static void Apply(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = CompanyName;
        company.BusinessType = CompanyInfo.SoleProprietorship;
        company.Country = "Czechia";
        company.ProvinceState = null;
        company.City = "Brno";
        company.Address = "Údolní 53";
        company.PostalCode = "602 00";
        company.Email = "jana@dvorakova-design.cz";
        company.Phone = "604 218 337";
        company.SalesTaxRegistrations = [];
        company.Czech = new CompanyCzech
        {
            Ico = Ico,
            RegisterEntry = CzechIds.TradeRegisterEntry,
            BankAccount = BankAccount,
            FlatTax = new CzechFlatTaxSetup
            {
                Years = [new CzechFlatTaxYearSetup { Year = 2027, Band = 1 }],
                Activity = CzechFlatTaxActivity.MostlySixtyOrEighty,
                Payments = [.. Enumerable.Range(1, 10).Select(month => new CzechFlatTaxPayment
                {
                    Year = 2027, Month = month, PaidOn = CzechFlatTax.Due(2027, month).AddDays(-2), Amount = 9_661
                })]
            }
        };

        // The sample company's logo is someone else's, so the invoices print the name alone.
        foreach (var template in data.InvoiceTemplates)
            template.ShowLogo = false;

        data.Settings.Localization.Currency = "CZK";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        AddContacts(data);
        AddYear(data);
        SetVatPayer(data, false);
    }

    /// <summary>Makes the business a VAT payer or not, and prints invoice 2027041 to match.</summary>
    public static void SetVatPayer(CompanyData data, bool payer)
    {
        var company = data.Settings.Company;
        company.SalesTaxRegistrations.RemoveAll(r => r.AgencyId == CzechIds.VatAgencyId);
        if (payer)
            company.SalesTaxRegistrations.Add(new TaxRegistration
            {
                Id = "REG-CZ", Country = "CZ", AgencyId = CzechIds.VatAgencyId, IsHome = true, Number = Dic,
                Frequency = SalesTaxFrequency.Monthly
            });

        foreach (var invoice in data.Invoices.Where(i => i.Id is PdfInvoiceId or DraftInvoiceId))
            Price(invoice, payer);
    }

    private static void Price(Invoice invoice, bool payer)
    {
        foreach (var line in invoice.LineItems)
        {
            line.TaxCodeId = payer ? "CZ:standard" : "CZ:none";
            line.TaxRate = payer ? 21 : 0;
        }
        var subtotal = invoice.LineItems.Sum(l => l.Quantity * l.UnitPrice);
        var tax = payer ? Math.Round(subtotal * 0.21m, 2) : 0m;
        invoice.Subtotal = subtotal;
        invoice.TaxAmount = tax;
        invoice.TaxRate = payer ? 21 : 0;
        invoice.TaxParts = payer
            ? [new RecordedTaxPart { AgencyId = CzechIds.VatAgencyId, PartId = "cz-vat", Name = "VAT", Percent = 21, Taxable = subtotal, Amount = tax }]
            : [];
        invoice.Total = subtotal + tax;
        invoice.Balance = invoice.Total;
        invoice.TotalUSD = Math.Round(invoice.Total / 22.5m, 2);
    }

    private static void AddContacts(CompanyData data)
    {
        data.Customers.Add(Customer(Bakery, "Pekárna U Mlýna s.r.o.", "27049183", "CZ27049183", "Mlýnská 12", "Brno", "602 00", "objednavky@pekarnaumlyna.cz"));
        data.Customers.Add(Customer(Winery, "Vinařství Horák s.r.o.", "06452213", "CZ06452213", "Sklepní 4", "Mikulov", "692 01", "info@vinarstvihorak.cz"));
        data.Customers.Add(Customer(Cafe, "Kavárna Na Rohu s.r.o.", "25188071", null, "Kounicova 31", "Brno", "602 00", "ahoj@kavarnanarohu.cz"));
        data.Customers.Add(Customer(Bookshop, "Knihkupectví Zlatý Klas s.r.o.", "17345821", null, "Masarykova 8", "Brno", "602 00", "knihy@zlatyklas.cz"));
        data.Customers.Add(Customer(DanceStudio, "Taneční studio Rytmus z.s.", "19603444", null, "Lidická 55", "Brno", "602 00", "studio@rytmus-brno.cz"));

        data.Suppliers.Add(new Supplier { Id = "SUP-CZ-1", Name = "Coworking Brno Střed s.r.o.", Email = "recepce@coworkingbrno.cz", Address = Place("Veveří 9", "Brno", "602 00") });
        data.Suppliers.Add(new Supplier { Id = "SUP-CZ-2", Name = "Adobe Systems Software Ireland Ltd", Email = "billing@adobe.com", Address = new Address { City = "Dublin", Country = "Ireland" } });
        data.Suppliers.Add(new Supplier { Id = "SUP-CZ-3", Name = "O2 Czech Republic a.s.", Email = "faktury@o2.cz", Address = Place("Za Brumlovkou 266/2", "Praha", "140 22") });
        data.Suppliers.Add(new Supplier { Id = "SUP-CZ-4", Name = "Tiskárna Helbich a.s.", Email = "zakazky@helbich.cz", Address = Place("Valchařská 36", "Brno", "614 00") });
    }

    private static Customer Customer(string id, string name, string ico, string? dic, string street, string city, string zip, string email) => new()
    {
        Id = id,
        Name = name,
        Email = email,
        TaxNumber = dic,
        Address = Place(street, city, zip),
        EInvoicing = new CustomerEInvoiceDetails { LegalId = ico }
    };

    private static Address Place(string street, string city, string zip) => new() { Street = street, City = city, ZipCode = zip, Country = "Czechia" };

    /// <summary>Forty paid invoices from January to early November, invoice 2027041 waiting to be paid, a draft, and the year's expenses.</summary>
    private static void AddYear(CompanyData data)
    {
        var amounts = Enumerable.Range(0, 39).Select(i => Amounts[i % Amounts.Length]).ToList();
        amounts.Add(YearIncome - amounts.Sum());
        for (var i = 0; i < amounts.Count; i++)
        {
            var number = 2027001 + i;
            var issued = new DateTime(2027, 1, 4).AddDays(Math.Round(i * 7.6));
            var paid = issued.AddDays(12);
            var customer = i == amounts.Count - 1 ? Winery : Rotation[i % Rotation.Length];
            var id = $"INV-CZ-{number}";
            var invoice = new Invoice
            {
                Id = id,
                InvoiceNumber = number.ToString(),
                CustomerId = customer,
                IssueDate = issued,
                DueDate = issued.AddDays(14),
                OriginalCurrency = "CZK",
                LineItems = [new LineItem { Description = i == amounts.Count - 1 ? "Brand identity and wine labels" : "Graphic design", Quantity = 1, UnitPrice = amounts[i], TaxCodeId = "CZ:none" }],
                Subtotal = amounts[i],
                Total = amounts[i],
                TotalUSD = Math.Round(amounts[i] / 22.5m, 2),
                AmountPaid = amounts[i],
                Balance = 0,
                Status = InvoiceStatus.Paid
            };
            data.Invoices.Add(invoice);
            data.Payments.Add(new Payment
            {
                Id = $"PAY-CZ-{number}", InvoiceId = id, CustomerId = customer, Date = paid, Amount = amounts[i],
                OriginalCurrency = "CZK", PaymentMethod = PaymentMethod.BankTransfer, ReferenceNumber = number.ToString()
            });
            data.Revenues.Add(new Revenue
            {
                Id = $"REV-CZ-{number}", InvoiceId = id, CustomerId = customer, Date = paid, Description = $"Invoice {number}",
                Subtotal = amounts[i], Total = amounts[i], Amount = amounts[i], OriginalCurrency = "CZK", TotalUSD = Math.Round(amounts[i] / 22.5m, 2),
                PaymentMethod = PaymentMethod.BankTransfer
            });
        }

        data.Invoices.Add(new Invoice
        {
            Id = PdfInvoiceId,
            InvoiceNumber = "2027041",
            CustomerId = Bakery,
            IssueDate = new DateTime(2027, 11, 8),
            SupplyDate = new DateTime(2027, 11, 8),
            DueDate = new DateTime(2027, 11, 22),
            OriginalCurrency = "CZK",
            LineItems =
            [
                new LineItem { Description = "Shop front logo", Quantity = 1, UnitPrice = 12_500 },
                new LineItem { Description = "Price card artwork", Quantity = 6, UnitPrice = 950, Unit = "hr" }
            ],
            Status = InvoiceStatus.Sent
        });
        data.Invoices.Add(new Invoice
        {
            Id = DraftInvoiceId,
            InvoiceNumber = "2027042",
            CustomerId = Cafe,
            IssueDate = Today,
            DueDate = Today.AddDays(14),
            OriginalCurrency = "CZK",
            LineItems =
            [
                new LineItem { Description = "Winter menu design", Quantity = 1, UnitPrice = 8_900 },
                new LineItem { Description = "Menu printing, 40 copies", Quantity = 40, UnitPrice = 85 }
            ],
            Status = InvoiceStatus.Draft
        });

        var expense = 0;
        void Spend(DateTime date, string supplier, string description, decimal amount) =>
            data.Expenses.Add(new Expense
            {
                Id = $"EXP-CZ-{++expense:000}", SupplierId = supplier, Date = date, Description = description,
                Amount = amount, Total = amount, OriginalCurrency = "CZK", TotalUSD = Math.Round(amount / 22.5m, 2),
                PaymentMethod = PaymentMethod.BankTransfer
            });
        for (var month = 1; month <= 11; month++)
        {
            Spend(new DateTime(2027, month, 5), "SUP-CZ-1", "Coworking desk", 4_500);
            Spend(new DateTime(2027, month, 8), "SUP-CZ-2", "Adobe Creative Cloud", 1_449);
            if (month < 11)
                Spend(new DateTime(2027, month, 12), "SUP-CZ-3", "Mobile plan", 499);
        }
        foreach (var (month, amount) in new[] { (2, 3_870m), (4, 2_150m), (6, 5_640m), (9, 1_980m), (11, 2_380m) })
            Spend(new DateTime(2027, month, 14), "SUP-CZ-4", "Print proofs", amount);
    }

    /// <summary>November's lines of the business account at Česká spořitelna, as the bank's camt.053 statement gives them.</summary>
    public static List<BankStatementLine> SporitelnaNovember() =>
    [
        Line(new DateTime(2027, 11, 1), "Taneční studio Rytmus z.s. · VS 2027039", 29_600),
        Line(new DateTime(2027, 11, 5), "Coworking Brno Střed s.r.o. · Nájem listopad", -4_500),
        Line(new DateTime(2027, 11, 8), "Adobe Systems Software Ireland Ltd · Creative Cloud", -1_449),
        Line(new DateTime(2027, 11, 11), "Vinařství Horák s.r.o. · VS 2027040", 107_700),
        Line(new DateTime(2027, 11, 12), "O2 Czech Republic a.s. · VS 7740218", -499),
        Line(new DateTime(2027, 11, 14), "Tiskárna Helbich a.s. · VS 271142", -2_380)
    ];

    /// <summary>A reserve account at Fio banka, as the bank's CSV gives it.</summary>
    public static List<BankStatementLine> FioNovember() =>
    [
        Line(new DateTime(2027, 11, 2), "Převod z účtu 19-2000145399/0800 · Rezerva", 15_000),
        Line(new DateTime(2027, 11, 6), "Platba kartou · Alza.cz a.s.", -3_299),
        Line(new DateTime(2027, 11, 9), "Platba kartou · Papírnictví Pavlík", -412),
        Line(new DateTime(2027, 11, 13), "Kreditní úrok", 38.20m)
    ];

    private static BankStatementLine Line(DateTime date, string description, decimal amount) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = date,
        Description = description,
        Amount = amount,
        Debit = amount < 0 ? -amount : null,
        Credit = amount > 0 ? amount : null
    };
}
