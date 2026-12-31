using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>A German company, its customer and an invoice, built on the real German, Croatian and Romanian rules files.</summary>
internal static class EInvoiceTestData
{
    private static readonly Lazy<SalesTaxRulesService> Service = new(() => SalesTaxTestRules.Service("DE", "HR", "RO"));

    public static EInvoiceBuildOptions Options => new() { Rules = Service.Value, TaxCurrencyRate = _ => 4.97m };

    public static string Fixture(params string[] parts) => Path.Combine([AppContext.BaseDirectory, "Fixtures", "EInvoicing", .. parts]);

    public static IEnumerable<string> Fixtures(string folder) =>
        Directory.EnumerateFiles(Fixture(folder)).Where(f => f.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal);

    public static (CompanyData Data, Invoice Invoice) German()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Nordwind GmbH";
        company.Address = "Hauptstraße 1";
        company.City = "Berlin";
        company.PostalCode = "10115";
        company.Country = "Germany";
        company.Email = "rechnung@nordwind.example";
        company.Phone = "+49 30 1234567";
        company.EInvoicing = new CompanyEInvoiceIdentity { Iban = "DE89 3704 0044 0532 0130 00", Bic = "COBADEFFXXX" };
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "DE", AgencyId = "de-fa", IsHome = true, Number = "DE 123 456 789" });

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Max Muster",
            CompanyName = "Kunde AG",
            Email = "einkauf@kunde.example",
            TaxNumber = "DE 987 654 321",
            Address = new Address { Street = "Marktplatz 5", City = "München", ZipCode = "80331", Country = "Germany" },
            EInvoicing = new CustomerEInvoiceDetails { BuyerReference = "04011000-12345-34" }
        });

        var invoice = new Invoice
        {
            Id = "INV-7",
            InvoiceNumber = "#INV-7",
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2026, 12, 1),
            DueDate = new DateTime(2026, 12, 31),
            OriginalCurrency = "EUR",
            LineItems =
            [
                new LineItem { Description = "Beratung", Quantity = 2, UnitPrice = 50m, Discount = 10m, TaxCodeId = "DE:standard", Unit = "hr" },
                new LineItem { Description = "Fachbuch", Quantity = 1, UnitPrice = 20m, TaxCodeId = "DE:reduced" }
            ],
            DiscountAmount = 10m,
            ShippingAmount = 5m
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    public static EInvoiceDocument GermanDocument()
    {
        var (data, invoice) = German();
        return EInvoiceBuilder.FromInvoice(data, invoice, Options);
    }
}
