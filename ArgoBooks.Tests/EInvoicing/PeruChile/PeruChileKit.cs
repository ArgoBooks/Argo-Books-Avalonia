using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.PeruChile;

/// <summary>The design doc's two businesses: the cevichería in Miraflores on Nubefact and the consultancy in Providencia on SimpleAPI.</summary>
internal static class PeruChileKit
{
    public const string Ruc = "20607814539";
    public const string Rut = "77482915-6";
    public const string Ruta = "https://api.nubefact.com/api/v1/6e3b1f0a-27c4-4d9e-b85a-f41c02d7a913";
    public const string NubefactToken = "sample-nubefact-token-for-tests";
    public const string SimpleApiKey = "sample-simpleapi-key-for-tests";
    public const string AndinaId = "CUS-PE-01";
    public const string ParedesId = "CUS-PE-05";
    public const string AndesId = "CUS-CL-01";
    public const string FuentesId = "CUS-CL-06";

    /// <summary>Wednesday 20 January 2027 at 16:20 in Lima and Santiago's afternoon, the same date on the machine's clock in the Americas and Europe.</summary>
    public static readonly DateTimeOffset Now = new(2027, 1, 20, 19, 20, 0, TimeSpan.Zero);

    public static readonly DateTime Today = new(2027, 1, 20);

    public static CompanyData Peru(bool hospitality = true)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Cevichería Mar de Alcanfores";
        company.Country = "Peru";
        company.City = "Miraflores";
        company.Address = "Calle Alcanfores 455";
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-PE", Country = "PE", AgencyId = "pe-sunat", IsHome = true, Number = Ruc });
        data.Settings.Localization.Currency = "PEN";
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Peru = new PeruEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2027, 1, 2), Environment = EInvoiceEnvironment.Production, Ruta = Ruta,
                LegalName = "MAR DE ALCANFORES S.A.C.", Regime = "RMT", HospitalityRate = hospitality, OseRegistered = true, BoletaTicket = true,
                Series =
                [
                    new PeruSeries { Type = PeruDocumentType.Factura, Serie = "F001", NextNumber = 482 },
                    new PeruSeries { Type = PeruDocumentType.Boleta, Serie = "B001", NextNumber = 3918 },
                    new PeruSeries { Type = PeruDocumentType.CreditNote, Modifies = PeruDocumentType.Factura, Serie = "FC01", NextNumber = 24 },
                    new PeruSeries { Type = PeruDocumentType.CreditNote, Modifies = PeruDocumentType.Boleta, Serie = "BC01", NextNumber = 6 }
                ]
            },
            Credentials = new EInvoiceCredentials { NubefactToken = NubefactToken }
        };
        data.Customers.Add(new Customer
        {
            Id = AndinaId, Name = "Rosa Huamán Torres", CompanyName = "Consultora Andina de Proyectos S.A.C.", TaxNumber = "20549138277",
            Email = "facturas@consultoraandina.pe",
            Address = new Address { Street = "Av. José Larco 1232, Of. 602", City = "Miraflores", State = "Lima", Country = "Peru" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, PeruIdentityType = PeruDocuments.Ruc }
        });
        data.Customers.Add(new Customer
        {
            Id = ParedesId, Name = "Lucía Paredes Quispe", TaxNumber = "45871236",
            Address = new Address { Street = "Jr. Tarata 266", City = "Miraflores", State = "Lima", Country = "Peru" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true, PeruIdentityType = PeruDocuments.Dni }
        });
        return data;
    }

    /// <summary>A draft priced with the restaurant's 15% (IGV 12% and IPM 3%) included, as the design doc's sales are.</summary>
    public static Invoice PeruSale(CompanyData data, string id, string customerId, PeruDocumentType type, params (int Quantity, string Dish, decimal Price)[] lines)
    {
        var total = lines.Sum(l => l.Quantity * l.Price);
        var net = lines.Sum(l => Math.Round(l.Quantity * l.Price / 1.15m, 2, MidpointRounding.AwayFromZero));
        var invoice = new Invoice
        {
            Id = id, InvoiceNumber = id, CustomerId = customerId, IssueDate = Today, DueDate = Today,
            LineItems = [.. lines.Select(l => new LineItem
            {
                Description = l.Dish, Quantity = l.Quantity, UnitPrice = l.Price, TaxCodeId = "PE:mype-hospitality", TaxRate = 15m, UnitCode = "NIU"
            })],
            PricesIncludeTax = true, TaxRate = 15m, Subtotal = net, TaxAmount = total - net, Total = total, Balance = total,
            OriginalCurrency = "PEN", Status = InvoiceStatus.Draft,
            EInvoiceDetails = new InvoiceEInvoiceDetails { Peru = new PeruInvoiceChoices { Type = type, PaidWith = "Transferencia bancaria" } }
        };
        data.Invoices.Add(invoice);
        return invoice;
    }

    /// <summary>F001-482's lines: 14 menús, 4 jarras de chicha and 14 pisco sours, S/ 1,299.50.</summary>
    public static Invoice Accepted482(CompanyData data, string id = "DRAFT-PE-1") =>
        PeruSale(data, id, AndinaId, PeruDocumentType.Factura, (14, "Menú ejecutivo corporativo", 57.50m), (4, "Chicha morada (jarra)", 23.00m), (14, "Pisco sour", 28.75m));

    public static CompanyData Chile()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Nodo Austral Consultores";
        company.Country = "Chile";
        company.City = "Santiago";
        company.Address = "Av. Nueva Providencia 2155, oficina 804";
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-CL", Country = "CL", AgencyId = "cl-sii", IsHome = true, Number = Rut });
        data.Settings.Localization.Currency = "CLP";
        var chile = new ChileEInvoiceSettings
        {
            Enabled = true, StartDate = new DateTime(2026, 10, 1), Environment = EInvoiceEnvironment.Production,
            LegalName = "NODO AUSTRAL CONSULTORES SPA", Giro = "Consultoría informática y desarrollo de software", Actecos = ["620200", "620100"],
            Comuna = "Providencia", SiiUnit = "SANTIAGO ORIENTE", ResolutionNumber = 80, ResolutionDate = new DateTime(2014, 8, 22), SignerRut = "13567204-1"
        };
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            Chile = chile,
            Credentials = new EInvoiceCredentials { SimpleApiKey = SimpleApiKey, ChileCertificate = [0x30, 0x82, 0x01], ChileCertificatePassword = "sample-password" }
        };
        foreach (var (type, from, to, authorised, next) in new[]
                 {
                     (DteTypes.Factura, 1201, 1400, new DateTime(2026, 10, 5), 1249), (DteTypes.FacturaExenta, 1, 50, new DateTime(2026, 10, 5), 13),
                     (DteTypes.Boleta, 301, 400, new DateTime(2026, 9, 14), 313), (DteTypes.CreditNote, 51, 100, new DateTime(2026, 7, 28), 58)
                 })
        {
            Assert.Equal(ChileCafProblem.None, ChileCafFile.Add(chile, data.Settings.EInvoicing.Credentials, Rut, $"FoliosSII{type}{from}.xml",
                Encoding.Latin1.GetBytes(CafXml(type, from, to, authorised))));
            chile.Cafs[^1].NextFolio = next;
        }
        data.Customers.Add(new Customer
        {
            Id = AndesId, Name = "Francisca Morales Díaz", CompanyName = "Constructora Los Andes Sur Limitada", TaxNumber = "76215843-4",
            Address = new Address { Street = "Av. Apoquindo 4499, piso 9", City = "Santiago", State = "Región Metropolitana", Country = "Chile" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, ChileGiro = "Construcción de edificios", ChileComuna = "Las Condes" }
        });
        data.Customers.Add(new Customer
        {
            Id = FuentesId, Name = "Ignacia Fuentes Bravo",
            Address = new Address { City = "Santiago", State = "Región Metropolitana", Country = "Chile" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = true }
        });
        return data;
    }

    /// <summary>A CAF as the SII gives it, with the DA block Argo reads.</summary>
    public static string CafXml(int type, int from, int to, DateTime authorised) =>
        $"<AUTORIZACION><CAF version=\"1.0\"><DA><RE>{Rut}</RE><RS>NODO AUSTRAL CONSULTORES SPA</RS><TD>{type}</TD><RNG><D>{from}</D><H>{to}</H></RNG>" +
        $"<FA>{authorised:yyyy-MM-dd}</FA><RSAPK><M>AAAA</M><E>Aw==</E></RSAPK><IDK>300</IDK></DA><FRMA algoritmo=\"SHA1withRSA\">AAAA</FRMA></CAF></AUTORIZACION>";

    /// <summary>A draft DTE: a boleta's prices include IVA, every other type's are before it.</summary>
    public static Invoice ChileSale(CompanyData data, string id, string customerId, int type, params (string Description, decimal Quantity, decimal Price)[] lines)
    {
        var exempt = DteTypes.IsExempt(type);
        var boleta = DteTypes.IsBoleta(type);
        var gross = lines.Sum(l => l.Quantity * l.Price);
        var net = exempt ? gross : boleta ? Math.Round(gross / 1.19m, 0, MidpointRounding.AwayFromZero) : gross;
        var iva = exempt ? 0 : boleta ? gross - net : Math.Round(net * 0.19m, 0, MidpointRounding.AwayFromZero);
        var invoice = new Invoice
        {
            Id = id, InvoiceNumber = id, CustomerId = customerId, IssueDate = Today, DueDate = Today.AddDays(30),
            LineItems = [.. lines.Select(l => new LineItem
            {
                Description = l.Description, Quantity = l.Quantity, UnitPrice = l.Price, TaxCodeId = exempt ? "CL:exempt" : "CL:standard", TaxRate = exempt ? 0 : 19m
            })],
            PricesIncludeTax = boleta, TaxRate = exempt ? 0 : 19m, Subtotal = net, TaxAmount = iva, Total = net + iva, Balance = net + iva,
            OriginalCurrency = "CLP", Status = InvoiceStatus.Draft,
            EInvoiceDetails = new InvoiceEInvoiceDetails { Chile = new ChileInvoiceChoices { DteType = type, PaymentForm = 2 } }
        };
        data.Invoices.Add(invoice);
        return invoice;
    }

    /// <summary>FE 1248's lines for Constructora Los Andes Sur: 3,330,000 pesos before IVA, 3,962,700 with it.</summary>
    public static Invoice Main1248(CompanyData data, string id = "DRAFT-CL-1") =>
        ChileSale(data, id, AndesId, DteTypes.Factura, ("Desarrollo módulo de cotizaciones, enero 2027", 1, 2_850_000m), ("Soporte y mantención plataforma, enero 2027", 1, 480_000m));

    /// <summary>Begins an issue and returns it with what the outbox would hand the route.</summary>
    public static (EInvoiceIssue Issue, EInvoiceSubmission Submission) Issue(CompanyData data, Invoice invoice)
    {
        var issue = EInvoiceIssuer.Begin(data, invoice)!;
        Assert.False(issue.Stopped, string.Join(" ", issue.Problems.Select(p => p.Code)));
        return (issue, Submission(invoice.Id, issue));
    }

    public static EInvoiceSubmission Submission(string documentId, EInvoiceIssue issue) => new()
    {
        Kind = issue.Note == null ? EInvoiceDocumentKind.Invoice : EInvoiceDocumentKind.CorrectionNote, DocumentId = documentId,
        Record = issue.Record!, Document = issue.Document!, File = issue.File!
    };

    public static JsonObject Body(byte[] content) => JsonNode.Parse(content)!.AsObject();

    public static IEInvoiceRoute Route(CompanyData data, EInvoiceCountry country, FakeProvider fake, TimeProvider clock) =>
        EInvoiceModules.For(country)!.CreateRoute(EInvoiceRouteContext.For(data, country, fake.Client(), clock))!;
}

/// <summary>Stands in for Nubefact or SimpleAPI: answers each call with what a test queued and keeps every request.</summary>
internal sealed class FakeProvider : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<(HttpStatusCode Status, byte[] Body, string Type)>>> _answers = new(StringComparer.Ordinal);

    public List<(string Call, byte[] Body, string? Authorization, string? ContentType)> Requests { get; } = [];

    public HttpClient Client() => new(this) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Queues an answer for a call: a Nubefact operation such as "generar_comprobante", a path such as "/api/v1/dte/generar", or "GET" and a download's path.</summary>
    public FakeProvider On(string call, string body, HttpStatusCode status = HttpStatusCode.OK) =>
        On(call, Encoding.UTF8.GetBytes(body), status, body.TrimStart().StartsWith('<') ? "application/xml" : "application/json");

    public FakeProvider On(string call, byte[] body, HttpStatusCode status, string type)
    {
        if (!_answers.TryGetValue(call, out var queue))
            _answers[call] = queue = new Queue<Func<(HttpStatusCode, byte[], string)>>();
        queue.Enqueue(() => (status, body, type));
        return this;
    }

    public FakeProvider Fail(string call)
    {
        _answers[call] = new Queue<Func<(HttpStatusCode, byte[], string)>>([() => throw new HttpRequestException("Connection refused")]);
        return this;
    }

    public IEnumerable<(string Call, byte[] Body, string? Authorization, string? ContentType)> To(string call) => Requests.Where(r => r.Call == call);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var call = request.Method == HttpMethod.Get ? "GET " + request.RequestUri!.AbsolutePath : Operation(request, body);
        Requests.Add((call, body, request.Headers.TryGetValues("Authorization", out var auth) ? auth.FirstOrDefault() : null,
            request.Content?.Headers.ContentType?.MediaType));
        if (!_answers.TryGetValue(call, out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"errors\":\"No answer queued\"}", Encoding.UTF8, "application/json") };
        var (status, text, type) = (queue.Count > 1 ? queue.Dequeue() : queue.Peek())();
        var content = new ByteArrayContent(text);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
        return new HttpResponseMessage(status) { Content = content };
    }

    // Nubefact takes every operation at the ruta itself, so its call is named by the operación in the body.
    private static string Operation(HttpRequestMessage request, byte[] body)
    {
        if (request.Content?.Headers.ContentType?.MediaType == "application/json"
            && JsonNode.Parse(body) is JsonObject json && json["operacion"]?.GetValue<string>() is { } operation)
            return operation;
        return request.RequestUri!.AbsolutePath;
    }

    /// <summary>The "input" field of a SimpleAPI multipart request.</summary>
    public static JsonObject Input(byte[] multipart)
    {
        var text = Encoding.UTF8.GetString(multipart);
        var start = text.IndexOf("name=input", StringComparison.Ordinal);
        if (start < 0)
            start = text.IndexOf("name=\"input\"", StringComparison.Ordinal);
        var json = text.IndexOf('{', start);
        var depth = 0;
        for (var i = json; i < text.Length; i++)
        {
            depth += text[i] == '{' ? 1 : text[i] == '}' ? -1 : 0;
            if (depth == 0)
                return JsonNode.Parse(text[json..(i + 1)])!.AsObject();
        }
        throw new InvalidOperationException("No input field.");
    }
}
