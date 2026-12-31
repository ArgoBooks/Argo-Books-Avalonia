using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Codes;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Poland;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.EInvoicing.Poland;

/// <summary>A Polish company with made-up NIPs that pass the checksum, its customer and an invoice, built on the real Polish rules file.</summary>
internal static class PolandTestData
{
    public const string SellerNip = "1234563218";
    public const string BuyerNip = "9876543210";
    public const string OriginalKsefNumber = "1234563218-20270301-0100001AF629-AF";

    private static readonly Lazy<SalesTaxRulesService> Service = new(() => SalesTaxTestRules.Service("PL"));

    public static SalesTaxRulesService Rules => Service.Value;

    public static EInvoiceBuildOptions Options => new() { Rules = Service.Value, TaxCurrencyRate = _ => 4.25m };

    public static (CompanyData Data, Invoice Invoice) Company(string currency = "PLN")
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Wisła Usługi Sp. z o.o.";
        company.Address = "ul. Marszałkowska 10";
        company.City = "Warszawa";
        company.PostalCode = "00-590";
        company.Country = "Poland";
        company.Email = "faktury@wisla.example";
        company.Phone = "+48 22 1234567";
        company.EInvoicing = new CompanyEInvoiceIdentity { Iban = "PL61 1090 1014 0000 0712 1981 2874", Bic = "WBKPPLPP" };
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "PL", AgencyId = "pl-ksa", IsHome = true, Number = "PL 123-456-32-18" });

        var settings = (data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Poland);
        settings.Enabled = true;

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Jan Kowalski",
            CompanyName = "Kowalski Sp. z o.o.",
            Email = "ksiegowosc@kowalski.example",
            TaxNumber = BuyerNip,
            Address = new Address { Street = "ul. Długa 5", City = "Kraków", ZipCode = "31-147", Country = "Poland" }
        });

        var invoice = new Invoice
        {
            Id = "INV-12",
            InvoiceNumber = "#FV/2027/03/12",
            CustomerId = "CUS-1",
            IssueDate = new DateTime(2027, 3, 10),
            DueDate = new DateTime(2027, 3, 24),
            OriginalCurrency = currency,
            LineItems =
            [
                new LineItem { Description = "Usługi doradcze", Quantity = 2, UnitPrice = 150m, TaxCodeId = "PL:standard", Unit = "hr" },
                new LineItem { Description = "Książka fachowa", Quantity = 1, UnitPrice = 40m, TaxCodeId = "PL:reduced-8" }
            ]
        };
        data.Invoices.Add(invoice);
        return (data, invoice);
    }

    public static PolandEInvoiceSettings Settings(CompanyData data) => (PolandEInvoiceSettings)data.Settings.EInvoicing!.Ensure(EInvoiceCountry.Poland);

    /// <summary>The invoice's document as Poland's module prepares it before writing.</summary>
    public static EInvoiceDocument Document(CompanyData data, Invoice invoice)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice, Options);
        new PolandModule().Prepare(data, document);
        return document;
    }

    /// <summary>A corrective document for the invoice with its lines changed to <paramref name="linesAfter"/>.</summary>
    public static EInvoiceDocument Correction(CompanyData data, Invoice original, IReadOnlyList<LineItem> linesAfter, string typeCode, string? ksefNumber = OriginalKsefNumber)
    {
        var document = EInvoiceBuilder.FromCorrection(data, original, linesAfter, typeCode, "KOR/2027/03/1", new DateTime(2027, 3, 12), "Błędna cena", ksefNumber, Options);
        new PolandModule().Prepare(data, document);
        return document;
    }

    public static Fa3WriteOptions WriteOptions(CompanyData data, EInvoiceDocument document, EInvoiceDocument? before = null) => new()
    {
        CreatedAt = new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc),
        RateCode = (taxCode, category, rate) =>
            TaxCodeEInvoices.For(data, taxCode, new DateTime(2027, 3, 10), Rules)?.KsefP12 ?? Fa3Codes.RateFor(category, rate),
        Before = before,
        Annex15 = taxCode => taxCode == PolandModule.SplitPaymentCode
    };

    public static byte[] Write(CompanyData data, EInvoiceDocument document, EInvoiceDocument? before = null) =>
        Fa3Writer.Write(document, WriteOptions(data, document, before));

    /// <summary>A self-signed seal certificate for a NIP, the kind KSeF's TEST system takes.</summary>
    public static X509Certificate2 Seal(string nip, bool ecdsa = false)
    {
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCountryOrRegion("PL");
        subject.AddCommonName("Argo Books test seal");
        subject.Add("2.5.4.97", "VATPL-" + nip);
        subject.AddOrganizationName("Argo Books test");
        var name = subject.Build();
        var now = DateTimeOffset.UtcNow;
        if (ecdsa)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return new CertificateRequest(name, key, HashAlgorithmName.SHA256).CreateSelfSigned(now.AddMinutes(-61), now.AddYears(2));
        }
        using var rsa = RSA.Create(2048);
        return new CertificateRequest(name, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pss).CreateSelfSigned(now.AddMinutes(-61), now.AddYears(2));
    }

    /// <summary>The certificate as a password-protected PKCS#12 file, the way the settings page saves it.</summary>
    public static byte[] Pkcs12(X509Certificate2 certificate, string password) => certificate.Export(X509ContentType.Pkcs12, password);

    private static readonly Lazy<XmlSchemaSet> Schema = new(LoadSchema);

    /// <summary>Every way the file breaks the FA(3) schema, empty when it is valid.</summary>
    public static List<string> SchemaErrors(byte[] file)
    {
        var errors = new List<string>();
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = Schema.Value };
        settings.ValidationEventHandler += (_, e) => errors.Add($"{e.Severity}: {e.Message} (line {e.Exception?.LineNumber})");
        using var stream = new MemoryStream(file);
        using var reader = XmlReader.Create(stream, settings);
        while (reader.Read())
        {
        }
        return errors;
    }

    public static XElement Fa(byte[] file) => XDocument.Load(new MemoryStream(file)).Root!.Element(Ns + "Fa")!;

    public static readonly XNamespace Ns = Fa3Codes.Namespace;

    private static XmlSchemaSet LoadSchema()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Schemas", "Ksef");
        var set = new XmlSchemaSet { XmlResolver = new LocalResolver(folder) };
        set.Add(Fa3Codes.Namespace, Path.Combine(folder, "schemat_FA3_v1-0E.xsd"));
        set.Compile();
        return set;
    }

    /// <summary>Points the schema's absolute crd.gov.pl import at the copy kept with the tests.</summary>
    private sealed class LocalResolver(string folder) : XmlUrlResolver
    {
        public override Uri ResolveUri(Uri? baseUri, string? relativeUri)
        {
            var uri = base.ResolveUri(baseUri, relativeUri);
            return uri.IsAbsoluteUri && uri.Host.Equals("crd.gov.pl", StringComparison.OrdinalIgnoreCase)
                ? new Uri(Path.Combine(folder, Path.GetFileName(uri.AbsolutePath)))
                : uri;
        }
    }
}
