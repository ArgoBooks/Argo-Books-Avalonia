using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Incoming;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Inventory;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;

namespace ArgoBooks.MxScreens;

/// <summary>A made-up Guadalajara software business, its customers, products and December 2026 invoices. Every RFC here is invented, with a valid check digit.</summary>
internal static class SampleMexico
{
    public const string CompanyName = "Nopal Digital, S.A. de C.V.";
    public const string CompanyRfc = "NDI190312K7A";

    public const string TequileraId = "CUS-MX-01";
    public const string MueblesId = "CUS-MX-02";
    public const string LuciaId = "CUS-MX-03";

    public const string SoftwareId = "PRD-MX-01";
    public const string ConsultingId = "PRD-MX-02";
    public const string LaptopId = "PRD-MX-03";
    public const string LicenceId = "PRD-MX-04";
    public const string HostingId = "PRD-MX-05";

    public const string PaidInOne = "A-0041";
    public const string PaidLater = "A-0042";
    public const string ToCancel = "A-0043";
    public const string Hosting = "A-0044";
    public const string Draft = "A-0045";

    public const string TestKey = "sk_test_sample_nopal_digital_0001";

    public static readonly DateTime Today = new(2026, 12, 31);

    /// <summary>Turns the open sample company into Nopal Digital, keeping the sample's own records for the pages behind the windows.</summary>
    public static void Dress(CompanyData data)
    {
        var company = data.Settings.Company;
        company.Name = CompanyName;
        company.BusinessType = CompanyInfo.Corporation;
        company.Country = "Mexico";
        company.ProvinceState = "Jalisco";
        company.City = "Guadalajara";
        company.Address = "Av. Chapultepec Sur 480, Col. Americana";
        company.PostalCode = "44160";
        company.Email = "facturas@nopaldigital.mx";
        company.Phone = "+52 33 3615 2840";
        company.LogoFileName = null;
        foreach (var template in data.InvoiceTemplates)
            template.ShowLogo = false;
        company.SalesTaxRegistrations =
        [
            new TaxRegistration { Id = "REG-MX", Country = "MX", AgencyId = "mx-sat", IsHome = true, Number = CompanyRfc, Frequency = SalesTaxFrequency.Monthly, CashBasis = true }
        ];
        data.Settings.Localization.Currency = "MXN";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";

        UseLive(data);

        data.Customers.InsertRange(0, Customers());
        data.Products.InsertRange(0, Products(data));
        data.Invoices.Clear();
        data.Payments.Clear();
        data.Invoices.AddRange(Invoices());
        data.Payments.Add(new Payment
        {
            Id = "PAY-MX-01", InvoiceId = PaidLater, CustomerId = MueblesId, Date = new DateTime(2026, 12, 18), Amount = 50_000m,
            PaymentMethod = PaymentMethod.BankTransfer, ReferenceNumber = "SPEI 7781203", OriginalCurrency = "MXN", AmountUSD = 2_780m
        });
        data.Payments.Add(new Payment
        {
            Id = "PAY-MX-02", InvoiceId = PaidInOne, CustomerId = TequileraId, Date = new DateTime(2026, 12, 14), Amount = 58_000m,
            PaymentMethod = PaymentMethod.BankTransfer, ReferenceNumber = "SPEI 7756410", OriginalCurrency = "MXN", AmountUSD = 3_225m
        });
        // The sample invoices carry no series numbers, so the series is told the next number to give.
        DocumentNumbering.ForEInvoicing(data)?.SetNextNumber(DocumentKind.Invoice, Today, 46);
        data.IncomingEInvoices = [Received()];
        data.InvalidateLookupCaches();
        data.MarkAsModified();
    }

    /// <summary>Facturapi live with the organization ready, as the invoice screens show it.</summary>
    public static void UseLive(CompanyData data)
    {
        var eInvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        eInvoicing.Mexico = new MexicoEInvoiceSettings
        {
            Enabled = true,
            Environment = EInvoiceEnvironment.Production,
            StartDate = new DateTime(2026, 12, 1),
            LastConnectedAt = new DateTime(2026, 12, 1, 10, 12, 0),
            LastAcceptedAt = new DateTime(2026, 12, 28, 16, 4, 0),
            RegimenFiscal = "601",
            LegalName = "NOPAL DIGITAL",
            PostalCode = "44160",
            OrganizationName = "Nopal Digital"
        };
        eInvoicing.Credentials.FacturapiKey = "sk_live_sample_nopal_digital_0001";
    }

    /// <summary>The tab before any key is pasted: the company's fiscal details filled in, nothing connected.</summary>
    public static void UseNotConnected(CompanyData data)
    {
        UseLive(data);
        var mexico = data.Settings.EInvoicing!.Mexico!;
        mexico.Enabled = false;
        mexico.Environment = EInvoiceEnvironment.Test;
        mexico.LastConnectedAt = null;
        mexico.LastAcceptedAt = null;
        mexico.OrganizationName = null;
        data.Settings.EInvoicing.Credentials.FacturapiKey = null;
    }

    /// <summary>Connected with the organization's test key, with Facturapi still waiting for the CSD and the Carta Manifiesto.</summary>
    public static void UseTestMode(CompanyData data)
    {
        UseLive(data);
        var mexico = data.Settings.EInvoicing!.Mexico!;
        mexico.Environment = EInvoiceEnvironment.Test;
        mexico.LastConnectedAt = Today.AddHours(9).AddMinutes(20);
        mexico.LastAcceptedAt = null;
        mexico.PendingSteps = ["certificate", "manifiesto"];
        data.Settings.EInvoicing.Credentials.FacturapiKey = TestKey;
    }

    private static List<Customer> Customers() =>
    [
        new()
        {
            Id = TequileraId, Name = "Tequilera Los Altos, S.A. de C.V.", TaxNumber = "TLA150820QH3",
            Email = "cuentasporpagar@tequileralosaltos.mx", Phone = "+52 348 784 0120",
            Address = new Address { Street = "Carretera Arandas–Atotonilco km 3.5", City = "Arandas", State = "Jalisco", ZipCode = "47180", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, MexicoRegimenFiscal = "601", MexicoUsoCfdi = "G03", MexicoPostalCode = "47180" }
        },
        new()
        {
            Id = MueblesId, Name = "Muebles Finos de Tlaquepaque, S. de R.L. de C.V.", TaxNumber = "MFT110405R25",
            Email = "compras@mueblesfinostlaquepaque.mx", Phone = "+52 33 3635 9917",
            Address = new Address { Street = "Calle Independencia 245", City = "San Pedro Tlaquepaque", State = "Jalisco", ZipCode = "45500", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, MexicoRegimenFiscal = "601", MexicoUsoCfdi = "I04", MexicoPostalCode = "45500" }
        },
        new()
        {
            Id = LuciaId, Name = "Lucía Herrera Gómez", TaxNumber = "HEGL8506175N6",
            Email = "lucia.herrera@correo.mx", Phone = "+52 33 1284 5530",
            Address = new Address { Street = "Av. Vallarta 3120", City = "Zapopan", State = "Jalisco", ZipCode = "45040", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, MexicoRegimenFiscal = "626", MexicoUsoCfdi = "G03", MexicoPostalCode = "45040" }
        }
    ];

    private static List<Product> Products(CompanyData data)
    {
        string? Category(string name) =>
            (data.Categories.FirstOrDefault(c => c.Type == CategoryType.Revenue && c.Name == name)
             ?? data.Categories.FirstOrDefault(c => c.Type == CategoryType.Revenue))?.Id;
        Product Make(string id, string name, string type, string category, decimal price, string unit, string unitCode, string key) => new()
        {
            Id = id, Name = name, Sku = id, ItemType = type, Type = CategoryType.Revenue, CategoryId = Category(category), UnitPrice = price,
            UnitOfMeasure = unit, UnitCode = unitCode, SatProductKey = key, TaxKind = null
        };
        return
        [
            Make(SoftwareId, "Desarrollo de software a la medida", "Service", "Consulting", 950m, "hr", "HUR", "81111500"),
            Make(ConsultingId, "Asesoría en tecnologías de la información", "Service", "Consulting", 1_250m, "hr", "HUR", "80101507"),
            Make(LaptopId, "Laptop Lenovo ThinkPad E14", "Product", "Laptops", 18_500m, StockUnits.Each, "H87", "43211503"),
            Make(LicenceId, "Licencia anual Nopal ERP", "Service", "Software", 12_000m, StockUnits.Each, "E48", "81112501"),
            Make(HostingId, "Hosting administrado, mensual", "Service", "Software", 1_800m, StockUnits.Each, "MON", "81112100")
        ];
    }

    private static List<Invoice> Invoices() =>
    [
        Stamped(Invoice(PaidInOne, TequileraId, new DateTime(2026, 12, 14), "G03", SatCatalogs.PaidInOne, "03",
                (SoftwareId, "Desarrollo de software a la medida", 40m, 950m), (LicenceId, "Licencia anual Nopal ERP", 1m, 12_000m)),
            "5F3A9C21-7B4D-4E8A-9C61-2D7E8F1A4B30", "fapi_67b2c4e19d0a8f3e5c71", new DateTime(2026, 12, 14, 11, 32, 8), "TLA150820QH3", paid: 58_000m),
        Stamped(Invoice(PaidLater, MueblesId, new DateTime(2026, 12, 3), "I04", SatCatalogs.PaidLater, SatCatalogs.NotYetKnown,
                (LaptopId, "Laptop Lenovo ThinkPad E14", 5m, 18_500m)),
            "C81D2E6F-4A93-4B7C-8E05-91F3A6D2B7E4", "fapi_67a91f0c3b6d2e8a4f15", new DateTime(2026, 12, 3, 9, 48, 51), "MFT110405R25", paid: 50_000m),
        Stamped(Invoice(ToCancel, TequileraId, new DateTime(2026, 12, 28), "G03", SatCatalogs.PaidInOne, "03",
                (ConsultingId, "Asesoría en tecnologías de la información", 12m, 1_250m)),
            "0E7B4A9D-2C6F-4F1E-A3B8-6D5C9E0F1A27", "fapi_67c1a8d24e9b0f6c3a82", new DateTime(2026, 12, 28, 16, 4, 37), "TLA150820QH3", paid: 0m),
        Stamped(Invoice(Hosting, LuciaId, new DateTime(2026, 12, 29), "G03", SatCatalogs.PaidInOne, "04",
                (HostingId, "Hosting administrado, mensual", 1m, 1_800m)),
            "A4F60C3B-9D27-4E51-B8A6-3C0E7F2D9B15", "fapi_67c2f03a1b7e9d4c6a20", new DateTime(2026, 12, 29, 10, 15, 2), "HEGL8506175N6", paid: 2_088m),
        Invoice(Draft, MueblesId, Today, "I04", SatCatalogs.PaidLater, SatCatalogs.NotYetKnown,
            (LaptopId, "Laptop Lenovo ThinkPad E14", 3m, 18_500m), (SoftwareId, "Desarrollo de software a la medida", 6m, 950m))
    ];

    private static Invoice Invoice(string number, string customerId, DateTime issued, string use, string method, string form,
        params (string ProductId, string Description, decimal Quantity, decimal Price)[] lines)
    {
        var items = lines.Select(l => new LineItem
        {
            ProductId = l.ProductId, Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, TaxRate = 16m, TaxCodeId = "MX:iva"
        }).ToList();
        var subtotal = items.Sum(i => i.Quantity * i.UnitPrice);
        var iva = Math.Round(subtotal * 0.16m, 2);
        return new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(30),
            LineItems = items, Subtotal = subtotal, TaxRate = 16m, TaxAmount = iva, Total = subtotal + iva, Balance = subtotal + iva,
            TaxParts = [new RecordedTaxPart { AgencyId = "mx-sat", PartId = "mx-iva", Name = "IVA", Percent = 16m, Taxable = subtotal, Amount = iva }],
            OriginalCurrency = "MXN", TotalUSD = Math.Round((subtotal + iva) * 0.0556m, 2),
            Status = InvoiceStatus.Draft,
            EInvoiceDetails = new InvoiceEInvoiceDetails { MexicoUsoCfdi = use, MexicoMetodoPago = method, MexicoFormaPago = form }
        };
    }

    private static Invoice Stamped(Invoice invoice, string uuid, string facturapiId, DateTime stamped, string receiverRfc, decimal paid)
    {
        invoice.AmountPaid = paid;
        invoice.Balance = invoice.Total - paid;
        invoice.Status = paid == 0 ? InvoiceStatus.Sent : paid >= invoice.Total ? InvoiceStatus.Paid : InvoiceStatus.Partial;
        var seal = "Xk9fQw==";
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Mexico,
            Format = EInvoiceFormat.Cfdi40,
            Route = EInvoiceRouteKind.Provider,
            Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Accepted,
            IssuedAt = stamped.AddSeconds(-4),
            SentAt = stamped.AddSeconds(-3),
            DecidedAt = stamped,
            FileName = $"{CompanyRfc}_{invoice.InvoiceNumber}_{uuid}.xml",
            File = Encoding.UTF8.GetBytes(CfdiXml(invoice, uuid, stamped, receiverRfc)),
            Ids = new EInvoiceIdentifiers
            {
                Uuid = uuid,
                FacturapiId = facturapiId,
                SatCertificateNumber = "00001000000712345678",
                QrUrl = $"https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id={uuid}&re={CompanyRfc}&rr={receiverRfc}"
                        + $"&tt={invoice.Total:0000000000.000000}&fe={seal}"
            }
        };
        record.Log(stamped.AddSeconds(-3), FacturapiMessages.Stamped);
        record.Log(stamped.AddSeconds(2), FacturapiMessages.EmailedToCustomer);
        if (invoice.InvoiceNumber == PaidLater)
            record.Log(new DateTime(2026, 12, 18, 13, 6, 40), FacturapiMessages.PaymentComplementStamped);
        invoice.EInvoice = record;
        return invoice;
    }

    // A stand-in for the stamped file, enough for the window's Download XML button; phase 2 keeps Facturapi's real one.
    private static string CfdiXml(Invoice invoice, string uuid, DateTime stamped, string receiverRfc) =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" Version="4.0" Serie="A" Folio="{invoice.InvoiceNumber[2..]}" Fecha="{invoice.IssueDate:yyyy-MM-dd}T10:00:00" SubTotal="{invoice.Subtotal:0.00}" Moneda="MXN" Total="{invoice.Total:0.00}" TipoDeComprobante="I" Exportacion="01" MetodoPago="{invoice.EInvoiceDetails!.MexicoMetodoPago}" FormaPago="{invoice.EInvoiceDetails.MexicoFormaPago}" LugarExpedicion="44160">
          <cfdi:Emisor Rfc="{CompanyRfc}" Nombre="NOPAL DIGITAL" RegimenFiscal="601"/>
          <cfdi:Receptor Rfc="{receiverRfc}" UsoCFDI="{invoice.EInvoiceDetails.MexicoUsoCfdi}"/>
          <cfdi:Complemento><tfd:TimbreFiscalDigital xmlns:tfd="http://www.sat.gob.mx/TimbreFiscalDigital" Version="1.1" UUID="{uuid}" FechaTimbrado="{stamped:yyyy-MM-ddTHH:mm:ss}"/></cfdi:Complemento>
        </cfdi:Comprobante>
        """;

    public const string ReceivedUuid = "9B2E4C71-3A5F-4D8E-B1C6-7F0A2E9D5C43";

    private static IncomingEInvoice Received() => new()
    {
        Country = EInvoiceCountry.Mexico,
        Source = IncomingEInvoiceSource.File,
        ReceivedAt = new DateTime(2026, 12, 30, 8, 52, 0),
        SupplierName = "Fibra Occidente, S.A. de C.V.",
        SupplierTaxId = "FOC120115LM2",
        Number = "F-20931",
        IssueDate = new DateTime(2026, 12, 28),
        DueDate = new DateTime(2027, 1, 12),
        Total = 1_682m,
        Currency = "MXN",
        SystemId = ReceivedUuid,
        Format = EInvoiceSourceFormat.Cfdi,
        FileName = "FOC120115LM2_F-20931.xml",
        File = Encoding.UTF8.GetBytes(StandInCfdiReader.Marker + ReceivedUuid),
        Status = IncomingEInvoiceStatus.New
    };

    /// <summary>The received CFDI as the phase 2 reader will give it, so the incoming window has a document to show.</summary>
    public static EInvoiceDocument ReceivedDocument() => new()
    {
        Number = "F-20931",
        IssueDate = new DateOnly(2026, 12, 28),
        DueDate = new DateOnly(2027, 1, 12),
        Currency = "MXN",
        PaymentTerms = "PUE, transferencia (03)",
        Seller = new EInvoiceParty { Name = "Fibra Occidente, S.A. de C.V.", VatId = "FOC120115LM2" },
        Buyer = new EInvoiceParty { Name = "NOPAL DIGITAL", VatId = CompanyRfc },
        Lines =
        [
            new EInvoiceLine
            {
                Id = "1", Name = "Servicio de internet empresarial 200 Mbps, diciembre", Quantity = 1m, UnitCode = "E48",
                NetPrice = 1_450m, NetAmount = 1_450m, VatCategory = EInvoiceVatCategories.Standard, VatRate = 16m,
                Classifications = [new EInvoiceId("81112100", "SAT")]
            }
        ],
        Totals = new EInvoiceTotals { LineNetTotal = 1_450m, TaxExclusive = 1_450m, TaxTotal = 232m, TaxInclusive = 1_682m, Payable = 1_682m },
        VatBreakdown = [new EInvoiceVatBreakdown { TaxableAmount = 1_450m, TaxAmount = 232m, Category = EInvoiceVatCategories.Standard, Rate = 16m }]
    };
}

/// <summary>Reads the sample's received CFDI for the incoming window. Phase 2 replaces it with the real CFDI 4.0 reader.</summary>
internal sealed class StandInCfdiReader : IEInvoiceReader
{
    public const string Marker = "sample-cfdi:";

    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Cfdi;

    public bool CanRead(byte[] content, string? fileName) => Encoding.UTF8.GetString(content).StartsWith(Marker, StringComparison.Ordinal);

    public EInvoiceDocument Read(byte[] content) => SampleMexico.ReceivedDocument();

    /// <summary>Puts the stand-in first among the app's readers for this run.</summary>
    public static void Install()
    {
        var readers = (List<IEInvoiceReader>)EInvoiceModules.Readers;
        if (!readers.Any(r => r is StandInCfdiReader))
            readers.Insert(0, new StandInCfdiReader());
    }
}
