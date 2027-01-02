using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Brazilian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Tests.Services.EInvoicing;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>Turns Brazil's release switch on for a test and puts it back after.</summary>
internal sealed class BrazilScope : IDisposable
{
    private readonly EInvoicingScope _scope = new();
    private readonly bool _was = BrazilRelease.Ready;

    public BrazilScope(bool on = true) => EInvoicingRelease.Set(EInvoiceCountry.Brazil, on);

    public ManualClock Clock => _scope.Clock;

    public void Dispose()
    {
        EInvoicingRelease.Set(EInvoiceCountry.Brazil, _was);
        _scope.Dispose();
    }
}

/// <summary>One call the fake Sefin Nacional received.</summary>
internal sealed record SefinCall(HttpMethod Method, string Path, string? Document);

/// <summary>
/// Stands in for the Sefin Nacional: POST /nfse answers with the NFS-e for the DPS, or with the errors a test queues; GET /dps and
/// GET /nfse find what it issued; events are registered.
/// </summary>
internal sealed class FakeSefin : HttpMessageHandler
{
    public List<SefinCall> Calls { get; } = [];

    /// <summary>Errors to answer the next DPS with, such as E0015.</summary>
    public Queue<(string Code, string Text)> Refusals { get; } = new();

    /// <summary>Sends that get no answer, as a timeout does, before the DPS is kept.</summary>
    public int Timeouts { get; set; }

    /// <summary>The NFS-e issued, by DPS id without its prefix, with their keys.</summary>
    public Dictionary<string, (string Key, string Xml)> Issued { get; } = [];

    private long _next = 22;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var json = body == null ? null : JsonNode.Parse(body) as JsonObject;
        var document = json?.FirstOrDefault().Value?.GetValue<string>() is { } packed ? NfseClient.Unpack(packed) : null;
        Calls.Add(new SefinCall(request.Method, path, document));

        if (request.Method == HttpMethod.Post && path.EndsWith("/nfse", StringComparison.Ordinal))
        {
            var dps = XDocument.Parse(document!);
            var dpsId = dps.Root!.Element(NfseXml.Ns + "infDPS")!.Attribute("Id")!.Value;
            if (Timeouts > 0)
            {
                Timeouts--;
                Keep(dpsId, document!);
                throw new TaskCanceledException("The request timed out.");
            }
            if (Refusals.Count > 0)
            {
                var (code, text) = Refusals.Dequeue();
                return Json(HttpStatusCode.BadRequest, new JsonObject
                {
                    ["idDPS"] = dpsId,
                    ["erros"] = new JsonArray(new JsonObject { ["Codigo"] = code, ["Descricao"] = text })
                });
            }
            var (key, xml) = Keep(dpsId, document!);
            return Json(HttpStatusCode.Created, new JsonObject { ["chaveAcesso"] = key, ["idDps"] = dpsId, ["nfseXmlGZipB64"] = Pack(xml) });
        }
        if (request.Method == HttpMethod.Get && path.Contains("/dps/", StringComparison.Ordinal))
        {
            var id = path[(path.LastIndexOf('/') + 1)..];
            return Issued.TryGetValue(id, out var found)
                ? Json(HttpStatusCode.OK, new JsonObject { ["chaveAcesso"] = found.Key })
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        if (request.Method == HttpMethod.Get && path.Contains("/nfse/", StringComparison.Ordinal))
        {
            var key = path[(path.LastIndexOf('/') + 1)..];
            var found = Issued.Values.FirstOrDefault(i => i.Key == key);
            return found.Key == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : Json(HttpStatusCode.OK, new JsonObject { ["chaveAcesso"] = key, ["nfseXmlGZipB64"] = Pack(found.Xml) });
        }
        if (request.Method == HttpMethod.Post && path.EndsWith("/eventos", StringComparison.Ordinal))
            return Json(HttpStatusCode.Created, new JsonObject { ["eventoXmlGZipB64"] = Pack("<evento xmlns=\"http://www.sped.fazenda.gov.br/nfse\" />") });
        if (path.Contains("/parametros_municipais/", StringComparison.Ordinal))
            return Json(HttpStatusCode.OK, new JsonObject { ["codigoMunicipio"] = BrazilCities.SaoPaulo });
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private (string Key, string Xml) Keep(string dpsId, string dps)
    {
        var id = dpsId[3..];
        if (Issued.TryGetValue(id, out var kept))
            return kept;
        var number = _next++;
        var key = NfseKeys.AccessKey(BrazilCities.SaoPaulo, BrazilTestKit.Cnpj, number, new DateTime(2027, 4, 14), "00001", id);
        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <NFSe versao="1.02" xmlns="http://www.sped.fazenda.gov.br/nfse"><infNFSe Id="NFS{key}"><xLocEmi>São Paulo</xLocEmi><nNFSe>{number}</nNFSe><cStat>100</cStat><dhProc>2027-04-14T09:12:05-03:00</dhProc>{XDocument.Parse(dps).Root}</infNFSe></NFSe>
            """;
        Issued[id] = (key, xml);
        return (key, xml);
    }

    private static string Pack(string xml) => NfseClient.Pack(xml);

    private static HttpResponseMessage Json(HttpStatusCode status, JsonObject body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}

/// <summary>Lume Comunicação, a São Paulo agency in the Simples Nacional, with its e-CNPJ and two customers, as the design's screens show it.</summary>
internal static class BrazilTestKit
{
    public const string Cnpj = "34812576000175";
    public const string Password = "amostra";
    public const string Padaria = "CUS-BR-01";
    public const string Agromaquinas = "CUS-BR-05";
    public static readonly DateTime IssueDay = new(2027, 4, 14);

    public static byte[] Certificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN=LUME COMUNICACAO LTDA:{Cnpj}, OU=AC SOLUTI Multipla v5, O=ICP-Brasil, C=BR", key,
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2028, 6, 1, 0, 0, 0, TimeSpan.Zero));
        return certificate.Export(X509ContentType.Pkcs12, Password);
    }

    public static CompanyData Company(BrazilSimplesOption regime = BrazilSimplesOption.MeEpp)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Lume Comunicação Ltda.";
        company.Country = "Brazil";
        company.City = "São Paulo";
        company.Address = "Rua dos Pinheiros, 870, conj. 42 - Pinheiros";
        company.PostalCode = "05422-001";
        company.Email = "financeiro@lumecomunicacao.com.br";
        company.SalesTaxRegistrations =
        [
            new TaxRegistration { Id = "REG-BR", Country = "BR", AgencyId = "br-rfb", IsHome = true, Number = "34.812.576/0001-75" }
        ];
        company.Brazil = new CompanyBrazil { SimplesSince = new DateTime(2025, 11, 1) };
        data.Settings.Localization.Currency = "BRL";
        InvoiceTemplateFactory.EnsureDefaults(data);
        var einvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var brazil = (BrazilEInvoiceSettings)einvoicing.Ensure(EInvoiceCountry.Brazil);
        brazil.Enabled = true;
        brazil.StartDate = new DateTime(2026, 11, 1);
        brazil.Environment = EInvoiceEnvironment.Test;
        brazil.LegalName = "LUME COMUNICAÇÃO LTDA";
        brazil.MunicipalRegistration = "7.118.432-5";
        brazil.MunicipalityCode = BrazilCities.SaoPaulo;
        brazil.Simples = regime;
        brazil.MainServiceCode = BrazilServices.Advertising;
        einvoicing.Credentials.IcpCertificate = Certificate();
        einvoicing.Credentials.IcpCertificatePassword = Password;

        Customer(data, Padaria, "Padaria Vila Madalena Ltda.", "21.587.394/0001-04", "Rua Harmonia, 412 - Vila Madalena", "05435-000", BrazilCities.SaoPaulo);
        Customer(data, Agromaquinas, "Agromáquinas Vale do Atibaia Ltda.", "45.209.318/0001-15", "Av. John Boyd Dunlop, 3900 - Jardim Ipaussurama",
            "13060-905", BrazilCities.Campinas, "8.734.210");
        return data;
    }

    public static void Customer(CompanyData data, string id, string name, string cnpj, string street, string cep, string city, string? im = null) =>
        data.Customers.Add(new Customer
        {
            Id = id, Name = name, CompanyName = name, TaxNumber = cnpj,
            Address = new Address { Street = street, ZipCode = cep, City = BrazilCities.Find(city)!.Name, Country = "Brazil" },
            Brazil = new CustomerBrazil { MunicipalityCode = city, MunicipalRegistration = im }
        });

    /// <summary>An invoice for a monthly retainer, its ISS paid in the DAS, or for a fair stand whose ISS the customer withholds at 3.02%.</summary>
    public static Invoice Invoice(CompanyData data, string number, string customerId, DateTime issued, decimal amount, bool fair = false)
    {
        var invoice = new Invoice
        {
            Id = "INV-" + number, InvoiceNumber = number, CustomerId = customerId, IssueDate = issued, DueDate = issued.AddDays(15),
            LineItems = [new LineItem { Description = fair ? "Estande na Agrishow Campinas" : "Gestão de redes sociais - abril", Quantity = 1, UnitPrice = amount }],
            Subtotal = amount, Total = amount, Balance = amount, OriginalCurrency = "BRL", Status = InvoiceStatus.Sent, CreatedAt = issued, UpdatedAt = issued
        };
        invoice.Brazil = new InvoiceBrazil
        {
            ServiceCode = fair ? BrazilServices.Fairs : BrazilServices.Advertising,
            Nbs = fair ? "118066300" : "114061100",
            PlaceCode = fair ? BrazilCities.Campinas : BrazilCities.SaoPaulo,
            IssCityCode = fair ? BrazilCities.Campinas : BrazilCities.SaoPaulo,
            IssWithheld = fair,
            IssRate = fair ? 3.02m : null,
            IssAmount = fair ? Math.Round(amount * 0.0302m, 2, MidpointRounding.AwayFromZero) : 0m,
            Competence = new DateTime(issued.Year, issued.Month, 1)
        };
        data.Invoices.Add(invoice);
        return invoice;
    }

    public static EInvoiceRouteContext Context(CompanyData data, HttpMessageHandler fake, TimeProvider clock) =>
        EInvoiceRouteContext.For(data, EInvoiceCountry.Brazil, new HttpClient(fake), clock);

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, XmlSchemaSet> Sets = [];

    /// <summary>The errors the official layout 1.02 schema finds in a document, whose root names the schema file.</summary>
    public static List<string> SchemaErrors(string xml, string schema)
    {
        var errors = new List<string>();
        var document = XDocument.Parse(xml, LoadOptions.SetLineInfo);
        lock (Gate)
        {
            if (!Sets.TryGetValue(schema, out var set))
            {
                // The includes are files beside the schema, so nothing is fetched from the network.
                set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
                set.Add(null, EInvoiceTestData.Fixture("Brazil", "Schemas", schema));
                set.Compile();
                Sets[schema] = set;
            }
            document.Validate(set, (sender, e) =>
            {
                if (e.Severity == XmlSeverityType.Error)
                    errors.Add(sender is IXmlLineInfo line && line.HasLineInfo() ? $"line {line.LineNumber}: {e.Message}" : e.Message);
            });
        }
        return errors;
    }

    /// <summary>The text of the first element with this local name.</summary>
    public static string? Value(string xml, string name) =>
        XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    public static bool Has(string xml, string name) => XDocument.Parse(xml).Descendants().Any(e => e.Name.LocalName == name);
}
