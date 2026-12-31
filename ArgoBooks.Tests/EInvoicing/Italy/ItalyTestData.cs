using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Transport;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.EInvoicing.Italian;

/// <summary>An Italian sole trader, a business customer and an invoice, built on the real Italian rules file.</summary>
internal static class ItalyTestData
{
    public const string OwnPartitaIva = "01234567897";
    public const string CustomerPartitaIva = "12345678903";

    private static readonly Lazy<SalesTaxRulesService> Service = new(() => SalesTaxTestRules.Service("IT"));

    public static SalesTaxRulesService Rules => Service.Value;

    public static ItalyModule Module(EInvoiceMailboxConnector? connector = null) => new(Rules, connector);

    public static (CompanyData Data, Invoice Invoice) Company(string taxCode = "IT:standard", bool forfettario = false)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Rossi Design di Marco Rossi";
        company.Address = "Via Roma 10";
        company.City = "Milano";
        company.PostalCode = "20121";
        company.Country = "Italy";
        company.Email = "info@rossidesign.example";
        company.Phone = "+39 02 1234567";
        company.EInvoicing = new CompanyEInvoiceIdentity { NationalTaxId = "RSSMRC80A01F205X", Iban = "IT60 X054 2811 1010 0000 0123 456", Subdivision = "IT-MI" };
        company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "IT", AgencyId = "it-ade", IsHome = true, Number = "IT" + OwnPartitaIva,
            FilingMethodId = forfettario ? "forfettario" : "regular"
        });

        var settings = Settings(data);
        settings.Enabled = true;
        settings.PecAddress = "fatture@pec.rossidesign.it";
        settings.SmtpHost = "smtps.pec.example";
        settings.ImapHost = "imaps.pec.example";
        data.Settings.EInvoicing!.Credentials.PecPassword = "Pec-Pass.2027";

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Giulia Bianchi",
            CompanyName = "Studio Bianchi Architetti Associati",
            Email = "amministrazione@studiobianchi.example",
            TaxNumber = "IT" + CustomerPartitaIva,
            Address = new Address { Street = "Via Garibaldi 3", City = "Torino", ZipCode = "10121", State = "TO", Country = "Italy" },
            EInvoicing = new CustomerEInvoiceDetails { CodiceDestinatario = "M5UXCR1" }
        });

        var invoice = new Invoice
        {
            Id = "INV-41",
            InvoiceNumber = "#41/2026",
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2026, 12, 15),
            DueDate = new DateTime(2027, 1, 14),
            OriginalCurrency = "EUR",
            LineItems =
            [
                new LineItem { Description = "Logo e identità visiva", Quantity = 1, UnitPrice = 1800m, TaxCodeId = taxCode },
                new LineItem { Description = "Impaginazione catalogo, 32 pagine", Quantity = 1, UnitPrice = 1350m, TaxCodeId = taxCode }
            ]
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    public static ItalyEInvoiceSettings Settings(CompanyData data) =>
        (ItalyEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Italy);

    /// <summary>The invoice built and prepared the way the issuer does it.</summary>
    public static EInvoiceDocument Document(CompanyData data, Invoice invoice)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice, new EInvoiceBuildOptions { Rules = Rules });
        Module().Prepare(data, document);
        return document;
    }

    public static string Fixture(string name) => EInvoiceTestData.Fixture("Italy", name);

    public static byte[] FixtureBytes(string name) => File.ReadAllBytes(Fixture(name));

    /// <summary>FatturaPA 1.2.4's schema with its xmldsig import read from the saved copy, so nothing is fetched.</summary>
    public static XmlSchemaSet Schemas(string schema = "Schema_VFPR12_v1.2.4.xsd")
    {
        var schemas = new XmlSchemaSet { XmlResolver = null };
        using (var dsig = XmlReader.Create(Fixture("xmldsig-core-schema.xsd"), new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null }))
            schemas.Add("http://www.w3.org/2000/09/xmldsig#", dsig);
        using (var main = XmlReader.Create(Fixture(schema), new XmlReaderSettings { XmlResolver = null }))
            schemas.Add(null, main);
        schemas.Compile();
        return schemas;
    }

    public static List<string> Validate(byte[] xml, string schema = "Schema_VFPR12_v1.2.4.xsd")
    {
        var errors = new List<string>();
        XDocument.Load(new MemoryStream(xml)).Validate(Schemas(schema), (_, e) => errors.Add(e.Message));
        return errors;
    }
}
