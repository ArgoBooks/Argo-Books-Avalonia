using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Printing;

/// <summary>Canadian and US invoices, quotes and email text print byte for byte as the 2.0.28 code before e-invoicing (e87b78c27) printed them into Fixtures/EInvoicing/Unchanged.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class UnchangedPrintTests : IDisposable
{
    private readonly EInvoicingScope _scope = new();

    public UnchangedPrintTests()
    {
        foreach (var country in EInvoiceCountries.All)
            _scope.Use(country);
    }

    public void Dispose() => _scope.Dispose();

    public static TheoryData<string, InvoiceTemplateType> Documents()
    {
        var data = new TheoryData<string, InvoiceTemplateType>();
        foreach (var country in new[] { "canada", "us" })
            foreach (var type in Enum.GetValues<InvoiceTemplateType>())
                data.Add(country, type);
        return data;
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void TheInvoiceQuoteAndEmailText_PrintAsBeforeEInvoicing(string country, InvoiceTemplateType type)
    {
        var (data, invoice) = country == "canada" ? Canadian() : American();
        Plant(data, invoice);
        var renderer = new InvoiceHtmlRenderer();
        var template = Template(type);

        Assert.Equal(Golden($"{country}-{type}.html"), Lf(renderer.RenderInvoice(invoice, template, data, "$")));
        Assert.Equal(Golden($"{country}-{type}.txt"), Lf(renderer.RenderPlainText(invoice, template, data, "$")));
        Assert.Equal(Golden($"{country}-{type}-quote.html"), Lf(renderer.RenderQuote(Quote(invoice), template, data, "$")));
    }

    private static string Golden(string name) => Lf(File.ReadAllText(EInvoiceTestData.Fixture("Unchanged", name)));

    // Git may check the fixtures out with Windows line endings.
    private static string Lf(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    // Details a company could hold from an earlier e-invoicing country, or from another file, which must never print here.
    private static void Plant(CompanyData data, Invoice invoice)
    {
        data.Settings.Company.EInvoicing = new CompanyEInvoiceIdentity { Iban = "DE89370400440532013000", Bic = "COBADEFFXXX", LegalRegistrationId = "HRB 1" };
        data.Customers[0].EInvoicing = new CustomerEInvoiceDetails { BuyerReference = "04011000-12345-34", ElectronicAddress = "ap@client.test", ElectronicAddressScheme = "EM" };
        invoice.EInvoiceDetails = new InvoiceEInvoiceDetails { BuyerReference = "PO-1", PaymentReference = "HR00 123" };
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Poland, Status = EInvoiceStatus.Accepted, Format = EInvoiceFormat.KsefFa3,
            Ids = new EInvoiceIdentifiers { KsefNumber = "5265877635-20270310-0100A0B1C2D3-4F", QrUrl = "https://qr.ksef.mf.gov.pl/invoice/x", Jir = "JIR", Zki = "ZKI", Mark = "400001951234567" }
        };
    }

    private static InvoiceTemplate Template(InvoiceTemplateType type) => type switch
    {
        InvoiceTemplateType.Modern => InvoiceTemplateFactory.CreateModernTemplate(),
        InvoiceTemplateType.Classic => InvoiceTemplateFactory.CreateClassicTemplate(),
        InvoiceTemplateType.Elegant => InvoiceTemplateFactory.CreateElegantTemplate(),
        InvoiceTemplateType.Ribbon => InvoiceTemplateFactory.CreateRibbonTemplate(),
        _ => InvoiceTemplateFactory.CreateProfessionalTemplate()
    };

    private static Quote Quote(Invoice invoice) => new()
    {
        Id = "QUO-1", QuoteNumber = "Q-1", CustomerId = invoice.CustomerId, IssueDate = invoice.IssueDate, ValidUntil = invoice.DueDate,
        LineItems = invoice.LineItems, Subtotal = invoice.Subtotal, TaxRate = invoice.TaxRate, TaxAmount = invoice.TaxAmount,
        TaxParts = invoice.TaxParts, Total = invoice.Total, OriginalCurrency = invoice.OriginalCurrency
    };

    private static (CompanyData, Invoice) Canadian()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Maple Works";
        data.Settings.Company.Address = "1 Rue Principale";
        data.Settings.Company.City = "Montréal";
        data.Settings.Company.PostalCode = "H2X 1Y4";
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = "QC";
        data.Settings.Company.Email = "billing@maple.test";
        data.Settings.Company.Phone = "+1 514 555 0100";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-rq", IsHome = true, Frequency = SalesTaxFrequency.Quarterly, Number = "1234567890TQ0001"
        });
        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Client Inc.", Email = "ap@client.test", TaxNumber = "123456789RT0001",
            Address = new Address { Street = "200 Rue Sainte-Catherine", City = "Montréal", State = "QC", ZipCode = "H3B 1A1", Country = "Canada" }
        });
        var invoice = new Invoice
        {
            Id = "INV-2027-00001", InvoiceNumber = "#INV-2027-00001", CustomerId = "CUS-1", IssueDate = new DateTime(2027, 3, 10), DueDate = new DateTime(2027, 4, 9),
            OriginalCurrency = "CAD", Notes = "Merci!",
            LineItems =
            [
                new LineItem { Description = "Consulting", Quantity = 2, UnitPrice = 100m, Unit = "hr", TaxCodeId = "CA:gst-qst" },
                new LineItem { Description = "Report binding", Quantity = 3, UnitPrice = 12.5m, TaxCodeId = "CA:gst-qst" }
            ],
            DiscountAmount = 10m, ShippingAmount = 15m,
            Subtotal = 237.5m, TaxAmount = 36.69m, Total = 279.19m, Balance = 279.19m,
            TaxParts =
            [
                new RecordedTaxPart { AgencyId = "ca-cra", PartId = "ca-gst", Name = "GST", Percent = 5m, Taxable = 242.5m, Amount = 12.13m },
                new RecordedTaxPart { AgencyId = "ca-rq", PartId = "ca-qst", Name = "QST", Percent = 9.975m, Taxable = 242.5m, Amount = 24.19m }
            ]
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    private static (CompanyData, Invoice) American()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Lone Star Supply";
        data.Settings.Company.Address = "100 Main St";
        data.Settings.Company.City = "Austin";
        data.Settings.Company.PostalCode = "78701";
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = "TX";
        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Buyer LLC", Email = "ap@buyer.test",
            Address = new Address { Street = "5 Elm St", City = "Austin", State = "TX", ZipCode = "78702", Country = "United States" }
        });
        var invoice = new Invoice
        {
            Id = "INV-2027-00002", InvoiceNumber = "#INV-2027-00002", CustomerId = "CUS-1", IssueDate = new DateTime(2027, 3, 10), DueDate = new DateTime(2027, 4, 9),
            OriginalCurrency = "USD", Notes = "Thanks for your business.",
            LineItems =
            [
                new LineItem { Description = "Widgets", Quantity = 4, UnitPrice = 25m, Unit = "Box" },
                new LineItem { Description = "Install", Quantity = 1, UnitPrice = 60m }
            ],
            ShippingAmount = 12m, Subtotal = 160m, TaxRate = 8.25m, TaxAmount = 13.2m, Total = 185.2m, Balance = 185.2m
        };
        data.Invoices.Add(invoice);
        data.Payments.Add(new Payment { Id = "PAY-1", InvoiceId = invoice.Id, CustomerId = "CUS-1", Amount = 50m, Date = new DateTime(2027, 3, 15) });
        return (data, invoice);
    }
}
