using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Tests.EInvoicing.France;

/// <summary>The design's Lyon plumbing firm with its hotel customer and invoice FA-2027-0305: 3,430 € before VAT at 20 %, 4,116 € with it.</summary>
internal static class FrenchKit
{
    public const string HotelsId = "CUS-FR-01";
    public const string InvoiceId = "FA-2027-0305";
    public const string PlatformInvoiceId = "48213";

    public static CompanyData Company()
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = "Plomberie Fourvière SARL";
        company.Country = "France";
        company.City = "Lyon";
        company.Address = "12 rue des Artisans";
        company.PostalCode = "69007";
        company.Email = "contact@plomberie-fourviere.fr";
        company.SalesTaxRegistrations = [new TaxRegistration { Id = "REG-FR", Country = "FR", AgencyId = "fr-dgfip", IsHome = true, Number = "FR65912345675" }];
        company.EInvoicing = new CompanyEInvoiceIdentity { LegalRegistrationId = "912345675", FranceSiret = "91234567500017" };
        data.Settings.EInvoicing = new EInvoicingSettings
        {
            France = new FranceEInvoiceSettings
            {
                Enabled = true, StartDate = new DateTime(2027, 9, 1), Environment = EInvoiceEnvironment.Production, ClientId = "app_test",
                Verification = FrenchVerification.Verified, Size = FrenchCompanySize.Micro, VatRegime = FrenchVatRegime.MonthlyReal,
                EventsReadAt = new DateTime(2027, 10, 20, 8, 30, 0, DateTimeKind.Utc)
            },
            Credentials = new EInvoiceCredentials { FrenchPlatformSecret = "test-secret" }
        };
        data.Customers.Add(new Customer
        {
            Id = HotelsId, Name = "Margaux Lefèvre", CompanyName = "Hôtels Presqu'île SAS", Email = "compta@hotels-presquile.fr",
            Address = new Address { Street = "31 boulevard Voltaire", ZipCode = "75011", City = "Paris", Country = "France" },
            EInvoicing = new CustomerEInvoiceDetails { IsConsumer = false, LegalId = "534072194" }
        });
        data.Invoices.Add(Invoice());
        return data;
    }

    public static FranceEInvoiceSettings Settings(CompanyData data) => data.Settings.EInvoicing!.France!;

    private static Invoice Invoice() => new()
    {
        Id = InvoiceId, InvoiceNumber = InvoiceId, CustomerId = HotelsId, IssueDate = new DateTime(2027, 10, 4), DueDate = new DateTime(2027, 11, 3),
        TaxRate = 20m, OriginalCurrency = "EUR", Status = InvoiceStatus.Sent, Subtotal = 3430m, TaxAmount = 686m, Total = 4116m, Balance = 4116m,
        LineItems = [new LineItem { Description = "Remplacement ballon eau chaude 300 L, fourniture et pose", Quantity = 1, UnitPrice = 3430m }],
        TaxParts = [new RecordedTaxPart { AgencyId = "fr-dgfip", PartId = "fr-tva-normal", Name = "TVA", Percent = 20m, Taxable = 3430m, Amount = 686m }],
        EInvoiceDetails = new InvoiceEInvoiceDetails { FranceCategory = FrenchOperationCategory.Services }
    };

    /// <summary>Puts the invoice on the platform as delivered: Déposée to Mise à disposition, as screen 07 shows it.</summary>
    public static EInvoiceRecord Delivered(CompanyData data)
    {
        var invoice = data.Invoices.Single(i => i.Id == InvoiceId);
        var at = new DateTime(2027, 10, 4, 9, 12, 0, DateTimeKind.Utc);
        var track = new FrenchInvoiceTrack
        {
            PlatformInvoiceId = PlatformInvoiceId, ProcessingRule = "B2B", RecipientAddress = "0225:534072194",
            Events = [.. new[] { 200, 201, 202, 203 }.Select((code, i) => new FrenchStatusEvent { Code = code, At = at.AddSeconds(i * 20), PlatformEventId = "e" + code })]
        };
        invoice.EInvoice = new EInvoiceRecord
        {
            Country = EInvoiceCountry.France, Format = EInvoiceFormat.FacturX, Route = EInvoiceRouteKind.Provider, Environment = EInvoiceEnvironment.Production,
            Status = EInvoiceStatus.Accepted, IssuedAt = at, SentAt = at, France = track
        };
        return invoice.EInvoice;
    }

    public static Payment Pay(CompanyData data, decimal amount, DateTime on, string id)
    {
        var payment = new Payment { Id = id, InvoiceId = InvoiceId, CustomerId = HotelsId, Amount = amount, Date = on, OriginalCurrency = "EUR", CreatedAt = on };
        data.Payments.Add(payment);
        return payment;
    }
}

/// <summary>A platform that answers what a test sets and remembers every call, standing in behind <see cref="FrenchPlatformApis.Override"/>.</summary>
internal sealed class FakePlatform : IFrenchPlatformApi
{
    public FrenchCall<FrenchPlatformAccount> Account { get; set; } = FrenchCall<FrenchPlatformAccount>.Done(
        new FrenchPlatformAccount("PLOMBERIE FOURVIERE", "912345675", EInvoiceEnvironment.Production, FrenchVerification.Verified, false,
            FrenchVatRegime.MonthlyReal, false));

    public Func<byte[], string, FrenchCall<FrenchPlatformInvoice>> Send { get; set; } =
        (_, tag) => FrenchCall<FrenchPlatformInvoice>.Done(new FrenchPlatformInvoice(FrenchKit.PlatformInvoiceId, tag, DateTime.UtcNow, "B2B", []));

    public FrenchCall<FrenchPlatformInvoice?> Found { get; set; } = FrenchCall<FrenchPlatformInvoice?>.Done(null);

    public List<FrenchPlatformEvent> Feed { get; } = [];

    public FrenchCall<FrenchPlatformEvent>? StatusAnswer { get; set; }

    public FrenchCall<FrenchDeclaration?> Declared { get; set; } = FrenchCall<FrenchDeclaration?>.Done(null);

    public List<string> Calls { get; } = [];
    public List<(string InvoiceId, FrenchStatusEvent Status, string Currency)> Statuses { get; } = [];
    public List<string> SentTags { get; } = [];
    public List<FrenchTransactionReport> Transactions { get; } = [];
    public List<FrenchPaymentReport> Payments { get; } = [];

    public Task<FrenchCall<FrenchPlatformAccount>> AccountAsync(CancellationToken cancellationToken) => Answer(nameof(AccountAsync), Account);

    public FrenchCall<IReadOnlyList<FrenchReceivingAddress>> Receiving { get; set; } = FrenchCall<IReadOnlyList<FrenchReceivingAddress>>.Done(
        [new FrenchReceivingAddress("0225:912345675", new DateTime(2026, 8, 27), true, null)]);

    public FrenchCall<IReadOnlyList<FrenchDirectoryEntry>> Directory { get; set; } = FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>.Done([]);

    public Task<FrenchCall<IReadOnlyList<FrenchReceivingAddress>>> ReceivingAddressesAsync(CancellationToken cancellationToken) =>
        Answer(nameof(ReceivingAddressesAsync), Receiving);

    public Task<FrenchCall<FrenchReceivingAddress>> RegisterReceivingAddressAsync(string siren, DateOnly from, CancellationToken cancellationToken) =>
        Answer(nameof(RegisterReceivingAddressAsync), FrenchCall<FrenchReceivingAddress>.Done(new FrenchReceivingAddress("0225:" + siren, null, false, null)));

    public Task<FrenchCall<bool>> SetVatRegimeAsync(FrenchVatRegime regime, bool vatOnDebits, CancellationToken cancellationToken) =>
        Answer(nameof(SetVatRegimeAsync), FrenchCall<bool>.Done(true));

    public Task<FrenchCall<IReadOnlyList<FrenchDirectoryEntry>>> LookUpAsync(string siren, CancellationToken cancellationToken) =>
        Answer(nameof(LookUpAsync), Directory);

    public Task<FrenchCall<FrenchPlatformInvoice>> SendInvoiceAsync(byte[] file, string externalId, CancellationToken cancellationToken)
    {
        SentTags.Add(externalId);
        return Answer(nameof(SendInvoiceAsync), Send(file, externalId));
    }

    public Task<FrenchCall<FrenchPlatformInvoice?>> FindSentAsync(string externalId, DateTime since, CancellationToken cancellationToken) => Answer(nameof(FindSentAsync), Found);

    public Task<FrenchCall<FrenchEventPage>> EventsAsync(string? invoiceId, string? afterId, CancellationToken cancellationToken)
    {
        var events = Feed.Where(e => invoiceId == null || e.InvoiceId == invoiceId)
            .SkipWhile(e => afterId != null && e.Id != afterId).Skip(afterId == null ? 0 : 1).ToList();
        return Answer(nameof(EventsAsync), FrenchCall<FrenchEventPage>.Done(new FrenchEventPage(events, false)));
    }

    public Task<FrenchCall<FrenchPlatformEvent>> PostStatusAsync(string invoiceId, FrenchStatusEvent status, string currency, CancellationToken cancellationToken)
    {
        Statuses.Add((invoiceId, status, currency));
        return Answer(nameof(PostStatusAsync), StatusAnswer ?? FrenchCall<FrenchPlatformEvent>.Done(
            new FrenchPlatformEvent("s" + Statuses.Count, invoiceId, "fr:" + status.Code, status.Code, status.At, null, status.ReasonCode, status.Note, status.Amount, status.ByRate)));
    }

    public Task<FrenchCall<FrenchInvoicePage>> IncomingAsync(string? afterId, CancellationToken cancellationToken) =>
        Answer(nameof(IncomingAsync), FrenchCall<FrenchInvoicePage>.Done(new FrenchInvoicePage([], false)));

    public Task<FrenchCall<byte[]>> DownloadAsync(string invoiceId, CancellationToken cancellationToken) => Answer(nameof(DownloadAsync), FrenchCall<byte[]>.Done([]));

    public Task<FrenchCall<bool>> ReportTransactionsAsync(FrenchTransactionReport report, FrenchReportContext context, CancellationToken cancellationToken)
    {
        Transactions.Add(report);
        return Answer(nameof(ReportTransactionsAsync), FrenchCall<bool>.Done(true));
    }

    public Task<FrenchCall<bool>> ReportPaymentsAsync(FrenchPaymentReport report, CancellationToken cancellationToken)
    {
        Payments.Add(report);
        return Answer(nameof(ReportPaymentsAsync), FrenchCall<bool>.Done(true));
    }

    public Task<FrenchCall<bool>> WithdrawRejectedAsync(string declarationId, FrenchReportKind kind, CancellationToken cancellationToken) =>
        Answer(nameof(WithdrawRejectedAsync), FrenchCall<bool>.Done(true));

    public Task<FrenchCall<FrenchDeclaration?>> DeclareAsync(FrenchReportPeriod period, CancellationToken cancellationToken) => Answer(nameof(DeclareAsync), Declared);

    public Task<FrenchCall<IReadOnlyList<FrenchDeclaration>>> DeclarationsAsync(CancellationToken cancellationToken) =>
        Answer(nameof(DeclarationsAsync), FrenchCall<IReadOnlyList<FrenchDeclaration>>.Done([]));

    private Task<FrenchCall<T>> Answer<T>(string call, FrenchCall<T> answer)
    {
        Calls.Add(call);
        return Task.FromResult(answer);
    }
}

/// <summary>Super PDP's HTTP side for the client tests: answers by method and path, and keeps each request with its body.</summary>
internal sealed class FakeSuperPdpHttp : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<HttpRequestMessage, HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);

    public List<(HttpMethod Method, Uri Url, string? Auth, string Body)> Requests { get; } = [];

    public void On(string key, HttpStatusCode status, string? json = null) => On(key, _ => Response(status, json));

    public void On(string key, Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        if (!_answers.TryGetValue(key, out var queue))
            _answers[key] = queue = new Queue<Func<HttpRequestMessage, HttpResponseMessage>>();
        queue.Enqueue(answer);
    }

    public static HttpResponseMessage Response(HttpStatusCode status, string? json) => new(status)
    {
        Content = json == null ? new ByteArrayContent([]) : new StringContent(json, Encoding.UTF8, "application/json")
    };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        var key = $"{request.Method} {request.RequestUri!.Host} {request.RequestUri.AbsolutePath}";
        if (!_answers.TryGetValue(key, out var queue) || queue.Count == 0)
            throw new InvalidOperationException("No answer set for " + key);
        // The last answer set keeps answering, so a test sets only what changes.
        return (queue.Count > 1 ? queue.Dequeue() : queue.Peek())(request);
    }
}
