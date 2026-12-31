using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Schema;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Building;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Greek;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Greece;

/// <summary>A Greek company with the sandbox test supplier's ΑΦΜ, AADE's myDATA schemas, and a stand-in for Invopop and myDATA that answers as their documentation shows.</summary>
internal static class GreeceTestKit
{
    public const string SellerAfm = "177472438";
    public const string BuyerAfm = "841442160";
    public const string ApiKey = "invopop-test-key";
    public const string UserId = "argo-user";
    public const string SubscriptionKey = "mydata-test-key";
    public const string WorkflowId = "186522a6-e697-4e34-8498-eee961bcb845";
    public const string Mark = "400001929816893";

    public static readonly DateTime IssueDay = new(2027, 3, 10);

    private static readonly Lazy<SalesTaxRulesService> Service = new(() => SalesTaxTestRules.Service("GR"));

    public static EInvoiceBuildOptions Options => new() { Rules = Service.Value };

    public static string Fixture(params string[] parts) => EInvoiceTestData.Fixture(["Greece", .. parts]);

    public static string Text(params string[] parts) => File.ReadAllText(Fixture(parts), Encoding.UTF8);

    private static readonly Lazy<XmlSchemaSet> Set = new(() =>
    {
        var set = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        foreach (var name in new[] { "InvoicesDoc-v2.0.2.xsd", "incomeClassification-v2.0.2.xsd", "expensesClassification-v2.0.2.xsd" })
        {
            using var reader = XmlReader.Create(Fixture("Schemas", name), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = new XmlUrlResolver() });
            set.Add(null, reader);
        }
        set.Compile();
        return set;
    });

    /// <summary>Every way the bytes break AADE's myDATA schemas, or none when they are valid.</summary>
    public static List<string> SchemaErrors(byte[] xml)
    {
        var errors = new List<string>();
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = Set.Value, DtdProcessing = DtdProcessing.Prohibit };
        settings.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, e) => errors.Add($"{e.Severity}: {e.Message} (line {e.Exception?.LineNumber})");
        using var reader = XmlReader.Create(new MemoryStream(xml), settings);
        while (reader.Read())
        {
        }
        return errors;
    }

    public static void AssertValid(byte[] xml)
    {
        var errors = SchemaErrors(xml);
        Assert.True(errors.Count == 0, string.Join("\n", errors) + "\n" + Encoding.UTF8.GetString(xml));
    }

    /// <summary>A Greek company sending through Invopop in the test environment, with a Greek business customer.</summary>
    public static CompanyData Company(bool keys = true, bool myData = true, EInvoiceRouteChoice route = EInvoiceRouteChoice.Live)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Ελληνικά Τρόφιμα Α.Ε.";
        company.Address = "Οδός Εγνατίας 45";
        company.City = "Θεσσαλονίκη";
        company.PostalCode = "54625";
        company.Country = "Greece";
        company.EInvoicing = new CompanyEInvoiceIdentity { Iban = "GR1601101250000000012300695" };
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "GR", AgencyId = "gr-aade", IsHome = true, Number = "EL" + SellerAfm });

        data.Customers.Add(new Customer
        {
            Id = "CUS-1", Name = "Γιώργος Παπαδόπουλος", CompanyName = "Αιγαίο Λιανική Α.Ε.", Email = "logistirio@aigaio.example", TaxNumber = BuyerAfm,
            Address = new Address { Street = "Οδός Πανεπιστημίου 15", City = "Αθήνα", ZipCode = "10671", Country = "Greece" }
        });
        data.Products.Add(new Product { Id = "PRD-1", Name = "Ελαιόλαδο", ItemType = "Product" });
        data.Products.Add(new Product { Id = "PRD-2", Name = "Υπηρεσίες Ανάπτυξης", ItemType = "Service" });

        var settings = (GreeceEInvoiceSettings)(data.Settings.EInvoicing ??= new EInvoicingSettings()).Ensure(EInvoiceCountry.Greece);
        settings.Enabled = true;
        settings.Environment = EInvoiceEnvironment.Test;
        settings.Route = route;
        if (keys)
        {
            settings.WorkflowId = WorkflowId;
            data.Settings.EInvoicing.Credentials.InvopopApiKey = ApiKey;
        }
        if (myData)
        {
            settings.MyDataUserId = UserId;
            data.Settings.EInvoicing.Credentials.MyDataSubscriptionKey = SubscriptionKey;
        }
        return data;
    }

    /// <summary>A euro invoice for two lines of olive oil at 13% and a 24% line, numbered INV-0042.</summary>
    public static Invoice Invoice(CompanyData data, string id = "INV-1", string number = "INV-0042", string? productId = "PRD-1")
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = number,
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            DueDate = IssueDay.AddDays(30),
            OriginalCurrency = "EUR",
            Status = InvoiceStatus.Draft,
            LineItems =
            [
                new LineItem { Description = "Ελαιόλαδο 5L", Quantity = 2, UnitPrice = 40m, TaxCodeId = "GR:reduced-13", ProductId = productId },
                new LineItem { Description = "Συσκευασία δώρου", Quantity = 1, UnitPrice = 10m, TaxCodeId = "GR:standard", ProductId = productId }
            ]
        };
        invoice.Subtotal = 90m;
        invoice.TaxAmount = 12.80m;
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    /// <summary>The invoice built and prepared the way the issuer does it.</summary>
    public static EInvoiceDocument Prepared(CompanyData data, Invoice invoice)
    {
        var document = EInvoiceBuilder.FromInvoice(data, invoice, Options);
        new GreeceModule().Prepare(data, document);
        return document;
    }

    public static EInvoiceRouteContext Context(CompanyData data, FakeGreece fake, TimeProvider? clock = null) =>
        EInvoiceRouteContext.For(data, EInvoiceCountry.Greece, fake.Client(), clock ?? new ManualClock(new DateTimeOffset(2027, 3, 10, 9, 0, 0, TimeSpan.Zero)));

    public static JsonObject Gobl(byte[] file) => JsonNode.Parse(file)!.AsObject();
}

/// <summary>Stands in for Invopop and AADE: each call, by method and path, answers from a queue the test fills, and every request is kept.</summary>
internal sealed class FakeGreece : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<(HttpStatusCode Status, string Body)>> _answers = new(StringComparer.Ordinal);

    public List<(HttpMethod Method, Uri Uri, string Body, HttpRequestMessage Message)> Requests { get; } = [];

    public HttpClient Client() => new(this) { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Queues an answer for a call such as "PUT /silo/v1/entries" or "POST /SendIncomeClassification"; ids at the end of the path are left out.</summary>
    public FakeGreece On(string call, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        if (!_answers.TryGetValue(call, out var queue))
            _answers[call] = queue = new Queue<(HttpStatusCode, string)>();
        queue.Enqueue((status, body));
        return this;
    }

    public IEnumerable<(HttpMethod Method, Uri Uri, string Body, HttpRequestMessage Message)> To(string call) => Requests.Where(r => Key(r.Method, r.Uri) == call);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!, body, request));
        var key = Key(request.Method, request.RequestUri!);
        if (!_answers.TryGetValue(key, out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{\"key\":\"not-found\",\"message\":\"no answer queued for " + key + "\"}") };
        var (status, text) = queue.Dequeue();
        var type = text.TrimStart().StartsWith('<') ? "application/xml" : "application/json";
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, type) };
    }

    public static string Key(HttpMethod method, Uri uri)
    {
        var path = uri.AbsolutePath;
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (parts.Count > 0 && Guid.TryParse(parts[^1], out _))
            parts.RemoveAt(parts.Count - 1);
        if (uri.Host != "api.invopop.com" && parts.Count > 0)
            parts = [parts[^1]];
        return method.Method + " /" + string.Join('/', parts);
    }
}
