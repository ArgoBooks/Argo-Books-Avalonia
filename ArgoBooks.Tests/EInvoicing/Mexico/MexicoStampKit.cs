using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;

namespace ArgoBooks.Tests.EInvoicing.Mexico;

/// <summary>Nopal Digital, the made-up Guadalajara company the Mexican screens show, with its customers, products and invoices, and a stand-in for Facturapi.</summary>
internal static class MexicoStampKit
{
    public const string CompanyRfc = "NDI190312K7A";
    public const string LiveKey = "sk_live_sample_nopal_digital_0001";
    public const string TestKey = "sk_test_sample_nopal_digital_0001";
    public const string TequileraId = "CUS-MX-01";
    public const string MueblesId = "CUS-MX-02";
    public const string LuciaId = "CUS-MX-03";
    public const string SoftwareId = "PRD-MX-01";
    public const string LaptopId = "PRD-MX-03";
    public const string LicenceId = "PRD-MX-04";
    public const string FacturapiId = "6a1b2c3d4e5f60718293a4b5";
    public const string Uuid = "5F3A9C21-7B4D-4E8A-9C61-2D7E8F1A4B30";
    public const string SatCertificate = "00001000000509846663";
    public const string VerificationUrl = "https://verificacfdi.facturaelectronica.sat.gob.mx/default.aspx?id=5F3A9C21-7B4D-4E8A-9C61-2D7E8F1A4B30&re=NDI190312K7A&rr=TLA150820QH3&tt=58000.000000&fe=Xk9fQw==";

    public static readonly DateTime IssueDay = new(2027, 3, 10);

    /// <summary>Late in the day in UTC, so the issue day is the same date on the machine's own clock in the Americas and Europe.</summary>
    public static readonly DateTimeOffset Now = new(2027, 3, 10, 18, 0, 0, TimeSpan.Zero);

    private static readonly Lazy<SalesTaxRulesService> Rules = new(() => SalesTaxTestRules.Service("MX"));

    public static EInvoiceBuildOptions Options(decimal? rate = null) => new() { Rules = Rules.Value, TaxCurrencyRate = rate == null ? null : _ => rate };

    public static CompanyData Company(bool live = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Nopal Digital, S.A. de C.V.";
        company.Country = "Mexico";
        company.ProvinceState = "Jalisco";
        company.City = "Guadalajara";
        company.Address = "Av. Chapultepec Sur 480, Col. Americana";
        company.PostalCode = "44160";
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-MX", Country = "MX", AgencyId = "mx-sat", IsHome = true, Number = CompanyRfc });
        data.Settings.Localization.Currency = "MXN";

        var eInvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        eInvoicing.Mexico = new MexicoEInvoiceSettings
        {
            Enabled = true,
            Environment = live ? EInvoiceEnvironment.Production : EInvoiceEnvironment.Test,
            StartDate = new DateTime(2026, 12, 1),
            RegimenFiscal = "601",
            LegalName = "NOPAL DIGITAL",
            PostalCode = "44160",
            OrganizationName = "Nopal Digital"
        };
        eInvoicing.Credentials.FacturapiKey = live ? LiveKey : TestKey;

        data.Customers.Add(new Customer
        {
            Id = TequileraId, Name = "Tequilera Los Altos, S.A. de C.V.", TaxNumber = "TLA150820QH3", Email = "cuentasporpagar@tequileralosaltos.mx",
            Address = new Address { Street = "Carretera Arandas-Atotonilco km 3.5", City = "Arandas", State = "Jalisco", ZipCode = "47180", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, MexicoRegimenFiscal = "601", MexicoUsoCfdi = "G03", MexicoPostalCode = "47180" }
        });
        data.Customers.Add(new Customer
        {
            Id = MueblesId, Name = "Muebles Finos de Tlaquepaque, S. de R.L. de C.V.", TaxNumber = "MFT110405R25", Email = "compras@mueblesfinostlaquepaque.mx",
            Address = new Address { Street = "Calle Independencia 245", City = "San Pedro Tlaquepaque", State = "Jalisco", ZipCode = "45500", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, MexicoRegimenFiscal = "601", MexicoUsoCfdi = "I04", MexicoPostalCode = "45500" }
        });
        data.Customers.Add(new Customer
        {
            Id = LuciaId, Name = "Lucía Herrera Gómez", TaxNumber = "HEGL8506175N6", Email = "lucia.herrera@correo.mx",
            Address = new Address { Street = "Av. Vallarta 3120", City = "Zapopan", State = "Jalisco", ZipCode = "45040", Country = "Mexico" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, MexicoRegimenFiscal = "626", MexicoUsoCfdi = "G03", MexicoPostalCode = "45040" }
        });

        Product Make(string id, string name, string type, decimal price, string unitCode, string? key) => new()
        {
            Id = id, Name = name, Sku = id, ItemType = type, UnitPrice = price, UnitCode = unitCode, SatProductKey = key
        };
        data.Products.Add(Make(SoftwareId, "Desarrollo de software a la medida", "Service", 950m, "HUR", "81111500"));
        data.Products.Add(Make(LaptopId, "Laptop Lenovo ThinkPad E14", "Product", 18_500m, "H87", "43211503"));
        data.Products.Add(Make(LicenceId, "Licencia anual Nopal ERP", "Service", 12_000m, "E48", "81112501"));
        return data;
    }

    /// <summary>A-0041: 40 hours of software work and a yearly licence for Tequilera Los Altos, paid in one go by transfer.</summary>
    public static Invoice PaidInOne(CompanyData data) =>
        Add(data, Invoice("A-0041", TequileraId, "G03", SatCatalogs.PaidInOne, "03",
            (SoftwareId, "Desarrollo de software a la medida", 40m, 950m), (LicenceId, "Licencia anual Nopal ERP", 1m, 12_000m)));

    /// <summary>A-0042: five laptops for Muebles Finos de Tlaquepaque, paid later.</summary>
    public static Invoice PaidLater(CompanyData data) =>
        Add(data, Invoice("A-0042", MueblesId, "I04", SatCatalogs.PaidLater, SatCatalogs.NotYetKnown, (LaptopId, "Laptop Lenovo ThinkPad E14", 5m, 18_500m)));

    public static Invoice Add(CompanyData data, Invoice invoice)
    {
        data.Invoices.Add(invoice);
        return invoice;
    }

    public static Invoice Invoice(string number, string customerId, string? use, string? method, string? form,
        params (string? ProductId, string Description, decimal Quantity, decimal Price)[] lines)
    {
        var items = lines.Select(l => new LineItem
        {
            ProductId = l.ProductId, Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price,
            TaxRate = 16m, TaxCodeId = "MX:iva"
        }).ToList();
        var subtotal = items.Sum(i => i.Quantity * i.UnitPrice);
        var iva = Math.Round(subtotal * 0.16m, 2);
        return new Invoice
        {
            Id = number, InvoiceNumber = number, CustomerId = customerId, IssueDate = IssueDay, DueDate = IssueDay.AddDays(30),
            LineItems = items, Subtotal = subtotal, TaxRate = 16m, TaxAmount = iva, Total = subtotal + iva, Balance = subtotal + iva,
            OriginalCurrency = "MXN", Status = InvoiceStatus.Draft,
            EInvoiceDetails = new InvoiceEInvoiceDetails { MexicoUsoCfdi = use, MexicoMetodoPago = method, MexicoFormaPago = form }
        };
    }

    /// <summary>The invoice built and prepared the way the issuer does it.</summary>
    public static EInvoiceDocument Document(CompanyData data, Invoice invoice, decimal? rate = null)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice, Options(rate));
        new MexicoModule().Prepare(data, document);
        return document;
    }

    /// <summary>The document's record and request file, as the issuer leaves them waiting to send.</summary>
    public static EInvoiceSubmission Submission(CompanyData data, Invoice invoice, EInvoiceEnvironment? environment = null)
    {
        var document = Document(data, invoice);
        var record = new EInvoiceRecord
        {
            Country = EInvoiceCountry.Mexico, Format = EInvoiceFormat.Cfdi40, Route = EInvoiceRouteKind.Provider, Status = EInvoiceStatus.WaitingToSend,
            Environment = environment ?? data.Settings.EInvoicing!.Mexico!.Environment, IssuedAt = Now.UtcDateTime.AddMinutes(-5), FileCount = 1
        };
        var file = new MexicoModule().Write(data, document, record);
        record.File = file.Content;
        record.FileName = file.FileName;
        return new EInvoiceSubmission { Kind = EInvoiceDocumentKind.Invoice, DocumentId = invoice.Id, Record = record, Document = document, File = file };
    }

    public static JsonObject Body(EInvoiceFile file) => JsonNode.Parse(file.Content)!.AsObject();

    public static IEInvoiceRoute Route(CompanyData data, FakeFacturapi fake, TimeProvider clock) =>
        new MexicoModule().CreateRoute(EInvoiceRouteContext.For(data, EInvoiceCountry.Mexico, fake.Client(), clock))!;

    /// <summary>An organization as GET /organizations/me gives it.</summary>
    public static string Organization(string rfc = CompanyRfc, bool ready = true, params string[] pendingSteps) => new JsonObject
    {
        ["id"] = "5f9a2b7c8d1e3f4a5b6c7d8e",
        ["legal"] = new JsonObject
        {
            ["name"] = "Nopal Digital", ["legal_name"] = "NOPAL DIGITAL", ["tax_id"] = rfc, ["tax_system"] = "601",
            ["address"] = new JsonObject { ["zip"] = "44160" }
        },
        ["is_production_ready"] = ready,
        ["pending_steps"] = new JsonArray(pendingSteps.Select(s => (JsonNode)new JsonObject { ["type"] = s, ["description"] = "Paso pendiente: " + s }).ToArray())
    }.ToJsonString();

    /// <summary>An invoice as Facturapi returns it; a pending one has no UUID or stamp yet.</summary>
    public static string Stamp(string status = "valid", string number = "A-0041", string id = FacturapiId, string createdAt = "2027-03-10T17:56:00.000Z")
    {
        var (series, folio) = CfdiPayload.Numbering(number);
        var invoice = new JsonObject
        {
            ["id"] = id, ["livemode"] = true, ["status"] = status, ["external_id"] = number, ["series"] = series, ["folio_number"] = folio,
            ["created_at"] = createdAt
        };
        if (status == "valid")
        {
            invoice["uuid"] = Uuid;
            invoice["verification_url"] = VerificationUrl;
            invoice["stamp"] = new JsonObject { ["date"] = "2027-03-10T17:56:05.000Z", ["sat_cert_number"] = SatCertificate, ["sat_signature"] = "c2VsbG8=", ["signature"] = "c2VsbG8=" };
        }
        return invoice.ToJsonString();
    }

    public static string List(params string[] invoices) => "{\"page\":1,\"total_pages\":1,\"total_results\":" + invoices.Length + ",\"data\":[" + string.Join(',', invoices) + "]}";

    public static string Error(int status, string code, string message, string? path = null, params (string Code, string Path, string Message)[] details) => new JsonObject
    {
        ["ok"] = false, ["message"] = message, ["status"] = status, ["code"] = code, ["path"] = path,
        ["errors"] = new JsonArray(details.Select(d => (JsonNode)new JsonObject { ["code"] = d.Code, ["path"] = d.Path, ["message"] = d.Message }).ToArray())
    }.ToJsonString();

    public const string StampedXml = """<?xml version="1.0" encoding="utf-8"?><cfdi:Comprobante xmlns:cfdi="http://www.sat.gob.mx/cfd/4" Version="4.0" Serie="A" Folio="41"/>""";
}

/// <summary>Stands in for Facturapi: each call, by method and path, answers from a queue the test fills and keeps repeating its last answer.</summary>
internal sealed class FakeFacturapi : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<(HttpStatusCode Status, string Body)>>> _answers = new(StringComparer.Ordinal);

    public List<(string Call, Uri Uri, byte[] Body, string? Authorization)> Requests { get; } = [];

    public HttpClient Client() => new(this) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Queues answers for a call such as "POST /invoices" or "GET /invoices/{id}/xml"; the query is left out of the call.</summary>
    public FakeFacturapi On(string call, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        if (!_answers.TryGetValue(call, out var queue))
            _answers[call] = queue = new Queue<Func<(HttpStatusCode, string)>>();
        queue.Enqueue(() => (status, body));
        return this;
    }

    public FakeFacturapi Fail(string call)
    {
        _answers[call] = new Queue<Func<(HttpStatusCode, string)>>([() => throw new HttpRequestException("Connection refused")]);
        return this;
    }

    public IEnumerable<(string Call, Uri Uri, byte[] Body, string? Authorization)> To(string call) => Requests.Where(r => r.Call == call);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var call = request.Method.Method + " " + request.RequestUri!.AbsolutePath.Replace("/v2", string.Empty, StringComparison.Ordinal);
        Requests.Add((call, request.RequestUri, body, request.Headers.Authorization?.ToString()));
        if (!_answers.TryGetValue(call, out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"ok\":false,\"status\":404,\"message\":\"Not found\"}", Encoding.UTF8, "application/json") };
        var (status, text) = (queue.Count > 1 ? queue.Dequeue() : queue.Peek())();
        var type = text.TrimStart().StartsWith('<') ? "application/xml" : "application/json";
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, type) };
    }
}
