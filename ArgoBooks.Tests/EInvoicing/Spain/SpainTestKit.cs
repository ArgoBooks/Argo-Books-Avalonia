using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.EInvoicing.Spanish;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Services.Spain;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>One message the fake AEAT received: its records in order and whether the header marked an incident.</summary>
internal sealed record AeatCall(string Url, string Body, IReadOnlyList<XElement> Records, bool Incident);

/// <summary>
/// Stands in for the AEAT's VERI*FACTU service. It answers every record of a send with a RespuestaLinea in the layout of
/// RespuestaSuministro.xsd, Correcto unless a test gives an invoice number another state, and answers queries with RespuestaConsultaLR.
/// </summary>
internal sealed class FakeAeat : HttpMessageHandler
{
    private const string Ws = "https://www2.agenciatributaria.gob.es/static_files/common/internet/dep/aplicaciones/es/aeat/tike/cont/ws/";
    public const string Csv = "A-YDSW8NLFLANWPM";

    public List<AeatCall> Calls { get; } = [];

    /// <summary>The state, code and text to answer for an invoice number, and for a cancellation when the key ends in "/A".</summary>
    public Dictionary<string, (string State, string? Code, string? Text, string? Duplicate)> States { get; } = [];

    /// <summary>A whole answer to give instead, such as a SOAP fault, or an exception to throw; each is used once, in turn.</summary>
    public Queue<Func<string>> Overrides { get; } = new();

    public int WaitSeconds { get; set; } = 60;

    /// <summary>Records the query answer lists, as (number, fingerprint, system code).</summary>
    public List<(string Number, string Huella, string SystemId)> Held { get; } = [];

    public static string Fault(bool server, string text) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <env:Envelope xmlns:env="http://schemas.xmlsoap.org/soap/envelope/"><env:Body><env:Fault>
        <faultcode>env:{(server ? "Server" : "Client")}</faultcode><faultstring>{text}</faultstring>
        <detail><callstack>WSExcepcion [faultcode=null, detailMap=null, version=0]</callstack></detail>
        </env:Fault></env:Body></env:Envelope>
        """;

    public IEnumerable<XElement> SentRecords => Calls.SelectMany(c => c.Records);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        var document = XDocument.Parse(body);
        var records = document.Descendants().Where(e => e.Name.LocalName == "RegistroFactura").Select(e => e.Elements().Single()).ToList();
        var incident = document.Descendants().Any(e => e.Name.LocalName == "Incidencia" && e.Value == "S");
        Calls.Add(new AeatCall(request.RequestUri!.ToString(), body, records, incident));
        if (Overrides.Count > 0)
            return Answer(Overrides.Dequeue()());
        if (document.Descendants().Any(e => e.Name.LocalName == "ConsultaFactuSistemaFacturacion"))
            return Answer(QueryAnswer());
        return Answer(SendAnswer(records));
    }

    private static HttpResponseMessage Answer(string xml) =>
        new(HttpStatusCode.OK) { Content = new StringContent(xml, Encoding.UTF8, "text/xml") };

    private string SendAnswer(List<XElement> records)
    {
        var lines = new StringBuilder();
        var states = new List<string>();
        foreach (var record in records)
        {
            var cancellation = record.Name.LocalName == "RegistroAnulacion";
            var suffix = cancellation ? "Anulada" : "";
            string Value(string name) => record.Descendants().First(e => e.Name.LocalName == name + suffix).Value;
            var number = Value("NumSerieFactura");
            var (state, code, text, duplicate) = States.GetValueOrDefault(number + (cancellation ? "/A" : ""), ("Correcto", null, null, null));
            states.Add(state);
            lines.Append($"""
                <tikR:RespuestaLinea><tikR:IDFactura><tik:IDEmisorFactura>{Value("IDEmisorFactura")}</tik:IDEmisorFactura><tik:NumSerieFactura>{number}</tik:NumSerieFactura><tik:FechaExpedicionFactura>{Value("FechaExpedicionFactura")}</tik:FechaExpedicionFactura></tikR:IDFactura>
                <tikR:Operacion><tik:TipoOperacion>{(cancellation ? "Anulacion" : "Alta")}</tik:TipoOperacion></tikR:Operacion><tikR:EstadoRegistro>{state}</tikR:EstadoRegistro>
                {(code == null ? "" : $"<tikR:CodigoErrorRegistro>{code}</tikR:CodigoErrorRegistro><tikR:DescripcionErrorRegistro>{text}</tikR:DescripcionErrorRegistro>")}
                {(duplicate == null ? "" : $"<tikR:RegistroDuplicado><tik:IdPeticionRegistroDuplicado>202401011234567</tik:IdPeticionRegistroDuplicado><tik:EstadoRegistroDuplicado>{duplicate}</tik:EstadoRegistroDuplicado></tikR:RegistroDuplicado>")}
                </tikR:RespuestaLinea>
                """);
        }
        var sendState = states.All(s => s == "Correcto") ? "Correcto" : states.All(s => s == "Incorrecto") ? "Incorrecto" : "ParcialmenteCorrecto";
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <env:Envelope xmlns:env="http://schemas.xmlsoap.org/soap/envelope/"><env:Body>
            <tikR:RespuestaRegFactuSistemaFacturacion xmlns:tikR="{Ws}RespuestaSuministro.xsd" xmlns:tik="{Ws}SuministroInformacion.xsd">
            <tikR:CSV>{Csv}</tikR:CSV>
            <tikR:DatosPresentacion><tik:NIFPresentador>{SpainTestKit.Nif}</tik:NIFPresentador><tik:TimestampPresentacion>2027-03-10T10:00:05+01:00</tik:TimestampPresentacion></tikR:DatosPresentacion>
            <tikR:Cabecera><tik:ObligadoEmision><tik:NombreRazon>TOSTADORES DEL RASTRO SL</tik:NombreRazon><tik:NIF>{SpainTestKit.Nif}</tik:NIF></tik:ObligadoEmision></tikR:Cabecera>
            <tikR:TiempoEsperaEnvio>{WaitSeconds}</tikR:TiempoEsperaEnvio><tikR:EstadoEnvio>{sendState}</tikR:EstadoEnvio>
            {lines}
            </tikR:RespuestaRegFactuSistemaFacturacion></env:Body></env:Envelope>
            """;
    }

    private string QueryAnswer()
    {
        var records = string.Concat(Held.Select(h => $"""
            <tikLRRC:RegistroRespuestaConsultaFactuSistemaFacturacion>
            <tikLRRC:IDFactura><tik:IDEmisorFactura>{SpainTestKit.Nif}</tik:IDEmisorFactura><tik:NumSerieFactura>{h.Number}</tik:NumSerieFactura><tik:FechaExpedicionFactura>10-03-2027</tik:FechaExpedicionFactura></tikLRRC:IDFactura>
            <tikLRRC:DatosRegistroFacturacion><tikLRRC:TipoFactura>F1</tikLRRC:TipoFactura>
            <tikLRRC:SistemaInformatico><tik:NombreRazon>Evan Di Placido</tik:NombreRazon><tik:NombreSistemaInformatico>Argo Books</tik:NombreSistemaInformatico><tik:IdSistemaInformatico>{h.SystemId}</tik:IdSistemaInformatico></tikLRRC:SistemaInformatico>
            <tikLRRC:Huella>{h.Huella}</tikLRRC:Huella></tikLRRC:DatosRegistroFacturacion>
            <tikLRRC:EstadoRegistro><tikLRRC:TimestampUltimaModificacion>2027-03-10T10:00:05+01:00</tikLRRC:TimestampUltimaModificacion><tikLRRC:EstadoRegistro>Correcto</tikLRRC:EstadoRegistro></tikLRRC:EstadoRegistro>
            </tikLRRC:RegistroRespuestaConsultaFactuSistemaFacturacion>
            """));
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <env:Envelope xmlns:env="http://schemas.xmlsoap.org/soap/envelope/"><env:Body>
            <tikLRRC:RespuestaConsultaFactuSistemaFacturacion xmlns:tikLRRC="{Ws}RespuestaConsultaLR.xsd" xmlns:tik="{Ws}SuministroInformacion.xsd">
            <tikLRRC:Cabecera><tik:IDVersion>1.0</tik:IDVersion><tik:ObligadoEmision><tik:NombreRazon>TOSTADORES DEL RASTRO SL</tik:NombreRazon><tik:NIF>{SpainTestKit.Nif}</tik:NIF></tik:ObligadoEmision></tikLRRC:Cabecera>
            <tikLRRC:PeriodoImputacion><tikLRRC:Ejercicio>2027</tikLRRC:Ejercicio><tikLRRC:Periodo>03</tikLRRC:Periodo></tikLRRC:PeriodoImputacion>
            <tikLRRC:IndicadorPaginacion>N</tikLRRC:IndicadorPaginacion><tikLRRC:ResultadoConsulta>{(Held.Count == 0 ? "SinDatos" : "ConDatos")}</tikLRRC:ResultadoConsulta>
            {records}
            </tikLRRC:RespuestaConsultaFactuSistemaFacturacion></env:Body></env:Envelope>
            """;
    }
}

/// <summary>Switches Spain on with a stand-in producer passport number and the e-invoicing scope's clock, and puts everything back when disposed.</summary>
internal sealed class SpainScope : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly string? _producer = VerifactuDeclaration.ProducerIdNumber;

    public SpainScope(bool producer = true)
    {
        EInvoicingRelease.Set(EInvoiceCountry.Spain, true);
        VerifactuDeclaration.ProducerIdNumber = producer ? SpainTestKit.BusinessNumber : null;
    }

    public ManualClock Clock => _scope.Clock;

    public void Dispose()
    {
        VerifactuDeclaration.ProducerIdNumber = _producer;
        _scope.Dispose();
    }
}

/// <summary>A Madrid coffee shop that sells to cafés, with VERI*FACTU on, its own certificate and the AEAT's test service.</summary>
internal static class SpainTestKit
{
    public const string Nif = "B82417692";
    public const string BusinessNumber = "123456789";
    public const string Password = "prueba";
    public const string Botanico = "CUS-ES-11";
    public const string Tostada = "CUS-ES-12";
    public static readonly DateTime IssueDay = new(2027, 3, 10);

    public static byte[] Certificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={Nif} TOSTADORES DEL RASTRO SL (R: 50394127T), SERIALNUMBER=IDCES-50394127T, C=ES", key,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero));
        return certificate.Export(X509ContentType.Pkcs12, Password);
    }

    public static CompanyData Company(bool certificate = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Tostadores del Rastro S.L.";
        company.Country = "Spain";
        company.City = "Madrid";
        company.Address = "Calle de Embajadores, 61";
        company.PostalCode = "28012";
        company.SalesTaxRegistrations = [Registration(Nif)];
        company.Spain = new CompanySpain { IncomeTax = SpainIncomeTax.Company };
        data.Settings.Localization.Currency = "EUR";
        InvoiceTemplateFactory.EnsureDefaults(data);
        var einvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var spain = (SpainEInvoiceSettings)einvoicing.Ensure(EInvoiceCountry.Spain);
        spain.Enabled = true;
        spain.StartDate = new DateTime(2027, 1, 1);
        spain.LegalName = "TOSTADORES DEL RASTRO SL";
        spain.InstallationNumber = "01";
        if (certificate)
        {
            einvoicing.Credentials.AeatCertificate = Certificate();
            einvoicing.Credentials.AeatCertificatePassword = Password;
        }
        Customer(data, Botanico, "Café Botánico S.L.", "B87520938", "Calle de Alfonso XII, 38", "28014");
        Customer(data, Tostada, "La Tostada de Lavapiés S.L.", "B86120375", "Calle del Ave María, 15", "28012");
        return data;
    }

    public static TaxRegistration Registration(string nif) => new()
    {
        Id = "REG-ES", Country = "ES", AgencyId = "es-aeat", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular", Number = nif
    };

    public static void Customer(CompanyData data, string id, string company, string nif, string street, string postal, bool withholds = false) =>
        data.Customers.Add(new Customer
        {
            Id = id, Name = company, CompanyName = company, TaxNumber = nif,
            Address = new Address { Street = street, City = "Madrid", ZipCode = postal, Country = "Spain" },
            Spain = withholds ? new CustomerSpain { WithholdsIrpf = true } : null
        });

    public static LineItem Line(string description, decimal quantity, decimal unitPrice, string codeId) =>
        new() { Description = description, Quantity = quantity, UnitPrice = unitPrice, TaxCodeId = codeId };

    /// <summary>A draft invoice worked out the way the invoice window works it out, numbered by the issuer when it goes out.</summary>
    public static Invoice Draft(CompanyData data, string id, string customerId, DateTime issued, params LineItem[] lines)
    {
        var catalog = new TaxCodeCatalog(data, SalesTaxRulesService.Shared);
        var subtotal = InvoiceMath.Subtotal(lines);
        var parts = InvoiceMath.TaxParts(lines, 0m, 0m, 0m, code => catalog.Resolve(code, issued), pricesIncludeTax: false);
        var tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = id, InvoiceNumber = string.Empty, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(30), LineItems = [.. lines],
            Subtotal = subtotal, TaxAmount = tax, TaxParts = parts, Total = subtotal + tax, TotalUSD = subtotal + tax, Balance = subtotal + tax,
            OriginalCurrency = "EUR", TemplateId = InvoiceTemplateFactory.DefaultFor(data)?.Id ?? string.Empty, Status = InvoiceStatus.Draft,
            CreatedAt = issued, UpdatedAt = issued
        };
        invoice.Spain = SpainCompany.Withholding(data, invoice);
        return invoice;
    }

    /// <summary>Issues a draft as the invoice window does and books it as sent.</summary>
    public static EInvoiceIssue Issue(CompanyData data, Invoice invoice)
    {
        var issue = EInvoiceIssuer.Begin(data, invoice) ?? throw new InvalidOperationException("VERI*FACTU did not apply.");
        Assert.False(issue.Stopped, string.Join(", ", issue.Problems.Select(p => p.Code)));
        invoice.Status = InvoiceStatus.Sent;
        data.Invoices.Add(invoice);
        issue.Complete();
        return issue;
    }

    /// <summary>A sale of coffee to Café Botánico: 62 kg at €20 with IVA at 10%, €1,364 in all.</summary>
    public static Invoice Coffee(CompanyData data, string id = "INV-1", decimal kilos = 62m, string customer = Botanico) =>
        Draft(data, id, customer, IssueDay, Line("Café Embajadores", kilos, 20m, "ES:reduced"));

    public static EInvoiceRouteContext Context(CompanyData data, FakeAeat fake, TimeProvider clock) =>
        EInvoiceRouteContext.For(data, EInvoiceCountry.Spain, new HttpClient(fake), clock);

    /// <summary>The text of the first element with this local name.</summary>
    public static string? Value(XElement element, string localName) =>
        element.Descendants().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
}

/// <summary>The AEAT's VERI*FACTU schemas, with the xmldsig import read from the saved copy so nothing is fetched.</summary>
internal static class VerifactuSchemas
{
    private static readonly Lazy<System.Xml.Schema.XmlSchemaSet> Set = new(Load);
    private static readonly Lock Gate = new();

    public static List<string> Validate(XElement element)
    {
        var errors = new List<string>();
        var document = new XDocument(new XElement(element));
        lock (Gate)
            document.Validate(Set.Value, (_, e) => errors.Add(e.Message));
        return errors;
    }

    private static System.Xml.Schema.XmlSchemaSet Load()
    {
        var set = new System.Xml.Schema.XmlSchemaSet { XmlResolver = null };
        using (var dsig = System.Xml.XmlReader.Create(EInvoiceTestData.Fixture("Italy", "xmldsig-core-schema.xsd"),
                   new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Parse, XmlResolver = null }))
            set.Add("http://www.w3.org/2000/09/xmldsig#", dsig);
        foreach (var name in new[] { "SuministroInformacion.xsd", "SuministroLR.xsd", "ConsultaLR.xsd" })
        {
            using var reader = System.Xml.XmlReader.Create(EInvoiceTestData.Fixture("Spain", name), new System.Xml.XmlReaderSettings { XmlResolver = null });
            set.Add(null, reader);
        }
        set.Compile();
        return set;
    }
}
