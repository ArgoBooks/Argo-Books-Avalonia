using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.EInvoicing.Slovakia;

/// <summary>One call the fake B2Brouter received, with the headers that matter and the body.</summary>
internal sealed record B2BrouterCall(HttpMethod Method, string Path, string Query, string? Key, string? Version, string? ContentType, byte[] Body)
{
    public string Text => Encoding.UTF8.GetString(Body);
}

/// <summary>Stands in for B2Brouter's API with the samples of its API reference (2026-06-26), error codes and sandbox guides; each path answers in turn, repeating the last.</summary>
internal sealed class FakeB2Brouter : HttpMessageHandler
{
    public const string InvoiceId = "4053100";
    public const string AccountId = "12345";
    private readonly Dictionary<string, Queue<(HttpStatusCode Status, string? Body)>> _answers = [];
    public List<B2BrouterCall> Calls { get; } = [];
    public bool Down { get; set; }

    public static string Account(string id = AccountId, string tin = "SK" + SlovakiaTestKit.SellerDic, string cin = SlovakiaTestKit.SellerIco, int used = 3, int limit = 24) => $$"""
        {"id":{{id}},"tin_value":"{{tin}}","tin_scheme":"9950","cin_value":"{{cin}}","cin_scheme":"0158","name":"Príklad s.r.o.","address":"Testovacia 1",
         "city":"Bratislava","postalcode":"81101","country":"sk","currency":"EUR","transport_type_code":"peppol","document_type_code":"xml.ubl.invoice.bis3",
         "transactions_count":{{used}},"transactions_count_previous_period":0,"transactions_limit":{{limit}},"created_at":"2026-11-09T10:42:19Z","updated_at":"2026-11-09T10:42:19Z"}
        """;

    public static string Accounts(params string[] accounts) =>
        $$"""{"accounts":[{{string.Join(",", accounts)}}],"meta":{"total_count":{{accounts.Length}},"offset":0,"limit":500} }""";

    /// <summary>An issued invoice as GET /invoices/{id} returns it.</summary>
    public static string Invoice(string state, string extra = "", string id = InvoiceId) => $$"""
        {"invoice":{"id":{{id}},"type":"IssuedInvoice","number":"FA/2027/0001","state":"{{state}}","date":"2027-03-10","currency":"EUR","total":246.0,
         "to_net":"peppol","contact":{"name":"Odberateľ a.s.","tin_value":"SK{{SlovakiaTestKit.BuyerDic}}","tin_scheme":"9950"},
         "state_reasons":[],"errors":[],"tax_report_ids":[],"created_at":"2027-03-10T09:00:00Z","updated_at":"2027-03-10T09:01:00Z",
         "state_updated_at":"2027-03-10T09:01:00Z"{{extra}} } }
        """;

    public const string Unauthorized = """
        {"error":{"code":"unauthorized","message":"Invalid API Key provided, or the API key might not have the necessary permissions for this action.","type":"invalid_request_error"}}
        """;

    public const string NotAllowed = """
        {"error":{"code":"unauthorized","message":"This API Key has insufficient permissions for this action.","type":"invalid_request_error"}}
        """;

    public const string NotFound = """{"error":"Not found"}""";

    public const string Taken = """
        {"error":{"code":"parameter_taken","message":"Number has already been taken","param":"number","request_log_url":"https://api.b2brouter.net/api_requests/123456","type":"invalid_request_error"}}
        """;

    public static string TaxReport(string state, string errors = "[]") =>
        $$"""{"tax_report":{"id":901,"type":"SkTdd","invoice_id":{{InvoiceId}},"state":"{{state}}","errors":{{errors}} } }""";

    public static string Received(params (string Id, string Number)[] invoices) =>
        "{\"invoices\":[" + string.Join(",", invoices.Select(i => $$"""
            {"id":{{i.Id}},"type":"ReceivedInvoice","number":"{{i.Number}}","date":"2027-03-08","due_date":"2027-03-22","state":"received","total":178.5,
             "currency":"EUR","from_net":"peppol","contact":{"name":"Dodávateľ s.r.o.","tin_value":"SK2099999902","tin_scheme":"9950"} }
            """)) + $"],\"meta\":{{\"total_count\":{invoices.Length},\"offset\":0,\"limit\":100}}}}";

    public FakeB2Brouter()
    {
        On("GET /accounts", Accounts(Account()));
        On("GET /accounts/" + AccountId, "{\"account\":" + Account() + "}");
        On("POST /accounts/" + AccountId + "/invoices/import", (HttpStatusCode.Created, Invoice("new")));
        On("POST /invoices/send_invoice/" + InvoiceId, (HttpStatusCode.NoContent, null));
        On("GET /invoices/" + InvoiceId, Invoice("sent"));
        On("DELETE /invoices/" + InvoiceId, Invoice("error"));
        On("GET /accounts/" + AccountId + "/invoices", Received());
    }

    public void On(string key, params string[] bodies) => On(key, bodies.Select(b => (HttpStatusCode.OK, (string?)b)).ToArray());

    public void On(string key, params (HttpStatusCode Status, string? Body)[] answers) => _answers[key] = new Queue<(HttpStatusCode, string?)>(answers);

    public IEnumerable<B2BrouterCall> To(string key) => Calls.Where(c => $"{c.Method} {c.Path}" == key);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var uri = request.RequestUri!;
        Calls.Add(new B2BrouterCall(request.Method, uri.AbsolutePath, uri.Query, Header(request, "X-B2B-API-Key"), Header(request, "X-B2B-API-Version"),
            request.Content?.Headers.ContentType?.MediaType, body));
        if (Down)
            throw new HttpRequestException("Connection refused");
        if (!_answers.TryGetValue($"{request.Method} {uri.AbsolutePath}", out var queue) || queue.Count == 0)
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent(NotFound, Encoding.UTF8, "application/json") };
        var (status, text) = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        var response = new HttpResponseMessage(status);
        if (text != null)
            response.Content = text.StartsWith('{') ? new StringContent(text, Encoding.UTF8, "application/json") : new StringContent(text, Encoding.UTF8, "application/xml");
        return response;
    }

    private static string? Header(HttpRequestMessage request, string name) => request.Headers.TryGetValues(name, out var values) ? values.First() : null;
}

internal static class SlovakiaTestKit
{
    public static readonly DateTime IssueDay = new(2027, 3, 10);
    public const string SellerDic = "2023456787";
    public const string SellerIco = "50123459";
    public const string BuyerDic = "2099999902";
    public const string SandboxKey = "test_1a2b3c4d5e6f";
    public const string LiveKey = "prod_9f8e7d6c5b4a";

    /// <summary>A Slovak VAT payer in Bratislava with eFaktúra on through B2Brouter's sandbox, and a VAT-paying customer in Košice.</summary>
    public static CompanyData Company(string? key = SandboxKey, EInvoiceEnvironment environment = EInvoiceEnvironment.Test)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Príklad s.r.o.";
        company.Address = "Testovacia 1";
        company.City = "Bratislava";
        company.PostalCode = "81101";
        company.Country = "Slovakia";
        company.Email = "faktury@priklad.example";
        company.EInvoicing = new CompanyEInvoiceIdentity { LegalRegistrationId = SellerIco, NationalTaxId = SellerDic, Iban = "SK3112000000198742637541" };
        company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "SK", AgencyId = "sk-fs", IsHome = true, Number = "SK" + SellerDic });

        data.Customers.Add(new Customer
        {
            Id = "CUS-1",
            Name = "Ján Novák",
            CompanyName = "Odberateľ a.s.",
            Email = "uctovnictvo@odberatel.example",
            TaxNumber = "SK" + BuyerDic,
            Address = new Address { Street = "Hlavná 10", City = "Košice", ZipCode = "04001", Country = "Slovakia" }
        });

        var einvoicing = data.Settings.EInvoicing ??= new EInvoicingSettings();
        var settings = (SlovakiaEInvoiceSettings)einvoicing.Ensure(EInvoiceCountry.Slovakia);
        settings.Enabled = true;
        settings.Environment = environment;
        settings.Route = EInvoiceRouteChoice.Live;
        einvoicing.Credentials.B2BrouterApiKey = key;
        return data;
    }

    /// <summary>A euro invoice with two lines at 23 %, still a draft.</summary>
    public static Invoice Invoice(CompanyData data, string id = "INV-1", string notes = "")
    {
        var invoice = new Invoice
        {
            Id = id,
            InvoiceNumber = "#" + id,
            CustomerId = "CUS-1",
            IssueDate = IssueDay,
            DueDate = IssueDay.AddDays(14),
            OriginalCurrency = "EUR",
            Status = InvoiceStatus.Draft,
            Notes = notes,
            LineItems =
            [
                new LineItem { Description = "Konzultácie", Quantity = 1, UnitPrice = 150m, TaxCodeId = "SK:standard" },
                new LineItem { Description = "Licencia", Quantity = 1, UnitPrice = 50m, TaxCodeId = "SK:standard" }
            ]
        };
        invoice.Subtotal = 200m;
        invoice.TaxAmount = 46m;
        invoice.Total = 246m;
        invoice.Balance = invoice.Total;
        return invoice;
    }

    public static EInvoiceRouteContext Context(CompanyData data, FakeB2Brouter fake, TimeProvider? clock = null) =>
        EInvoiceRouteContext.For(data, EInvoiceCountry.Slovakia, new HttpClient(fake), clock);

    /// <summary>A built document for FA/2027/0001: two lines at 23 % VAT, 200.00 net, 46.00 VAT, 246.00 in all.</summary>
    public static EInvoiceDocument Document(string buyerCountry = "SK", bool consumer = false)
    {
        return new EInvoiceDocument
        {
            Number = "FA/2027/0001",
            IssueDate = DateOnly.FromDateTime(IssueDay),
            TypeCode = EInvoiceTypeCodes.Invoice,
            Currency = "EUR",
            DueDate = DateOnly.FromDateTime(IssueDay.AddDays(14)),
            Seller = new EInvoiceParty
            {
                Name = "Príklad s.r.o.", VatId = "SK" + SellerDic, TaxRegistrationId = SellerDic, LegalRegistrationId = new EInvoiceId(SellerIco),
                ElectronicAddress = new EInvoiceId("faktury@priklad.example", "EM"),
                Address = new EInvoiceAddress { Line1 = "Testovacia 1", City = "Bratislava", PostCode = "81101", CountryCode = "SK" }
            },
            Buyer = consumer
                ? new EInvoiceParty { Name = "Ján Novák", IsConsumer = true, Address = new EInvoiceAddress { CountryCode = "SK" } }
                : new EInvoiceParty
                {
                    Name = "Odberateľ a.s.", VatId = buyerCountry == "SK" ? "SK" + BuyerDic : buyerCountry + "123456789",
                    ElectronicAddress = new EInvoiceId("uctovnictvo@odberatel.example", "EM"),
                    Address = new EInvoiceAddress { Line1 = "Hlavná 10", City = "Košice", PostCode = "04001", CountryCode = buyerCountry }
                },
            Totals = new EInvoiceTotals { LineNetTotal = 200m, TaxExclusive = 200m, TaxTotal = 46m, TaxInclusive = 246m, Payable = 246m },
            VatBreakdown = [new EInvoiceVatBreakdown { Category = EInvoiceVatCategories.Standard, Rate = 23m, TaxableAmount = 200m, TaxAmount = 46m }],
            Lines =
            [
                new EInvoiceLine { Id = "1", Quantity = 1, UnitCode = "C62", NetPrice = 150m, NetAmount = 150m, Name = "Konzultácie", VatCategory = "S", VatRate = 23m },
                new EInvoiceLine { Id = "2", Quantity = 1, UnitCode = "C62", NetPrice = 50m, NetAmount = 50m, Name = "Licencia", VatCategory = "S", VatRate = 23m }
            ],
            PaymentInstructions = [new EInvoicePaymentInstruction { MeansCode = "58", CreditTransfers = [new EInvoiceCreditTransfer { AccountId = "SK3112000000198742637541" }] }]
        };
    }

    public static EInvoiceRecord Record(EInvoiceEnvironment environment = EInvoiceEnvironment.Test) => new()
    {
        Country = EInvoiceCountry.Slovakia, Status = EInvoiceStatus.WaitingToSend, Environment = environment, Route = EInvoiceRouteKind.Provider,
        Format = EInvoiceFormat.UblPeppol, IssuedAt = new DateTime(2027, 3, 10, 9, 0, 0, DateTimeKind.Utc)
    };

    /// <summary>The text of the first element with this local name, whatever prefix it was written with.</summary>
    public static string? Value(string xml, string localName) =>
        System.Xml.Linq.XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
}
