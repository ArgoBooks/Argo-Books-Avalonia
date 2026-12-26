using System.Net;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.CentralBankRates;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services;

/// <summary>
/// The central bank rate a country's tax law converts an invoice's tax with: reading each bank's feed,
/// picking the publication the law names, keeping it, and printing it on the invoice.
/// </summary>
public class CentralBankRateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"argo-central-banks-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    private static Dictionary<string, decimal> Rates(params (string Code, decimal PerUnit)[] rates) =>
        rates.ToDictionary(r => r.Code, r => r.PerUnit, StringComparer.OrdinalIgnoreCase);

    private sealed class FakeFeed(string bank, string currency, params CentralBankPublication[] publications) : ICentralBankFeed
    {
        public int Calls { get; private set; }
        public Exception? Throws { get; set; }
        public (DateTime First, DateTime Last)? Asked { get; private set; }
        public string Bank => bank;
        public string Currency => currency;
        public int LookBackDays => 7;

        public Task<IReadOnlyList<CentralBankPublication>> FetchAsync(HttpClient http, DateTime first, DateTime last, IReadOnlyCollection<string> currencies, CancellationToken cancellationToken)
        {
            Calls++;
            Asked = (first, last);
            if (Throws != null)
                throw Throws;
            return Task.FromResult<IReadOnlyList<CentralBankPublication>>(publications.Where(p => p.Date >= first && p.Date <= last).ToList());
        }
    }

    private CentralBankRateService Service(ICentralBankFeed feed, Func<DateTime>? now = null, bool onDisk = false) =>
        new(onDisk ? new TempPlatform(_folder) : null, new HttpClient(), feedFor: _ => feed, utcNow: now ?? (() => Now));

    private static HomeCurrencyRate Need(string from, string to, DateTime date, string agency = "pl-ksa") => new(from, to, date, agency);

    // ---- Which bank each law names ----

    [Theory]
    [InlineData("pl-ksa", "NBP")]
    [InlineData("cz-fs", "CNB")]
    [InlineData("hu-nav", "MNB")]
    [InlineData("sk-fs", "ECB")]
    [InlineData("hr-pu", "ECB")]
    [InlineData("lt-vmi", "ECB")]
    [InlineData("ro-anaf", "ECB")]
    [InlineData("se-skv", "ECB")]
    [InlineData("ae-fta", "CBUAE")]
    [InlineData("sa-zatca", "SAMA")]
    public void EachLaw_NamesItsBank(string agencyId, string bank)
    {
        Assert.Equal(bank, CentralBankRateService.FeedFor(agencyId)?.Bank);
    }

    [Fact]
    public void ALawThatNamesNoBank_UsesTheAppsOwnRates()
    {
        Assert.Null(CentralBankRateService.FeedFor("gb-hmrc"));
    }

    // ---- Picking the publication ----

    [Fact]
    public async Task TheRate_IsTheLastPublishedOnOrBeforeTheDay()
    {
        var feed = new FakeFeed("NBP", "PLN",
            new CentralBankPublication(new DateTime(2026, 12, 17), "245/A/NBP/2026", Rates(("EUR", 4.4504m))),
            new CentralBankPublication(new DateTime(2026, 12, 18), "246/A/NBP/2026", Rates(("EUR", 4.4612m))),
            new CentralBankPublication(new DateTime(2026, 12, 21), "247/A/NBP/2026", Rates(("EUR", 4.47m))));

        // Saturday the 19th: the bank published nothing, so Friday's table stands.
        var rate = await Service(feed).FetchAsync(Need("EUR", "PLN", new DateTime(2026, 12, 19)));

        Assert.Equal(new CentralBankRate(4.4612m, new DateTime(2026, 12, 18), "NBP", "246/A/NBP/2026"), rate);
        Assert.Equal((new DateTime(2026, 12, 12), new DateTime(2026, 12, 19)), feed.Asked);
    }

    [Fact]
    public async Task TwoForeignCurrencies_CrossThroughTheBanksOwn()
    {
        // The ECB quotes 1.0695 dollars and 11.2340 kronor to the euro.
        var feed = new FakeFeed("ECB", "EUR",
            new CentralBankPublication(new DateTime(2026, 12, 18), null, Rates(("USD", 1m / 1.0695m), ("SEK", 1m / 11.2340m))));

        var rate = await Service(feed).FetchAsync(Need("USD", "SEK", new DateTime(2026, 12, 18), "se-skv"));

        Assert.NotNull(rate);
        Assert.Equal(Math.Round(11.2340m / 1.0695m, 12), Math.Round(rate.Rate, 12));
        Assert.Equal("ECB", rate.Bank);
    }

    [Fact]
    public async Task ACurrencyTheBankDoesNotList_HasNoRate_AndIsNotAskedForAgainAtOnce()
    {
        var feed = new FakeFeed("ECB", "EUR", new CentralBankPublication(new DateTime(2026, 12, 18), null, Rates(("USD", 0.935m))));
        var service = Service(feed);
        var need = Need("KES", "EUR", new DateTime(2026, 12, 18), "sk-fs");

        Assert.False(service.IsSettled(need));
        Assert.Null(await service.FetchAsync(need));
        Assert.True(service.IsSettled(need));
        Assert.Null(await service.FetchAsync(need));
        Assert.Equal(1, feed.Calls);
    }

    [Fact]
    public async Task ABankThatCannotBeReached_GivesNoRate_UntilItIsTriedAgain()
    {
        var feed = new FakeFeed("NBP", "PLN") { Throws = new HttpRequestException("offline") };
        var now = Now;
        var service = Service(feed, () => now);
        var need = Need("EUR", "PLN", new DateTime(2026, 12, 18));

        Assert.Null(await service.FetchAsync(need));
        Assert.True(service.IsSettled(need));

        now += CentralBankRateService.RetryAfter;
        Assert.False(service.IsSettled(need));
    }

    [Fact]
    public async Task AFutureDay_IsNotAskedFor()
    {
        var feed = new FakeFeed("NBP", "PLN");
        var service = Service(feed);
        var need = Need("EUR", "PLN", Now.Date.AddDays(3));

        Assert.Null(await service.FetchAsync(need));
        Assert.True(service.IsSettled(need));
        Assert.Equal(0, feed.Calls);
    }

    [Fact]
    public async Task TomorrowInUtc_IsStillAskedFor_SinceItIsAlreadyTodayEastOfGreenwich()
    {
        var feed = CentralBankRateService.FeedFor("ae-fta")!;

        var rate = await Service(feed).FetchAsync(Need("USD", "AED", Now.Date.AddDays(1), "ae-fta"));

        Assert.Equal(3.6725m, rate?.Rate);
    }

    [Fact]
    public async Task EveryInvoicesRate_IsFetchedOnce_SkippingThoseAlreadyHere()
    {
        var feed = new FakeFeed("NBP", "PLN",
            new CentralBankPublication(new DateTime(2026, 12, 17), "245/A/NBP/2026", Rates(("EUR", 4.4504m))),
            new CentralBankPublication(new DateTime(2026, 12, 18), "246/A/NBP/2026", Rates(("EUR", 4.4612m))));
        var service = Service(feed);
        var first = Need("EUR", "PLN", new DateTime(2026, 12, 17));
        var second = Need("EUR", "PLN", new DateTime(2026, 12, 18));
        await service.FetchAsync(first);

        Assert.True(await service.FetchAllAsync([first, second]));
        Assert.Equal(2, feed.Calls);
        Assert.Equal(4.4612m, service.TryGet(second)?.Rate);
        Assert.False(await service.FetchAllAsync([first, second]));
        Assert.Equal(2, feed.Calls);
    }

    [Fact]
    public void TheCompanysInvoices_NameEachExchangeOnce()
    {
        var (invoice, data) = PolishInvoiceInEuros();
        var again = PolishInvoiceInEuros().Invoice;
        again.Id = "INV-2";
        var inZloty = PolishInvoiceInEuros().Invoice;
        inZloty.Id = "INV-3";
        inZloty.OriginalCurrency = "PLN";
        data.Invoices.AddRange([invoice, again, inZloty]);

        var needs = InvoiceParticulars.HomeCurrencyRates(data, Countries.Value);

        Assert.Equal([new HomeCurrencyRate("EUR", "PLN", new DateTime(2026, 12, 18), "pl-ksa")], needs);
    }

    [Fact]
    public async Task TodaysRateBeforeTheBankPublishesIt_IsAskedForAgainLater()
    {
        var feed = new FakeFeed("CNB", "CZK", new CentralBankPublication(Now.Date.AddDays(-1), null, Rates(("EUR", 24.5m))));
        var now = Now;
        var service = Service(feed, () => now, onDisk: true);
        var need = Need("EUR", "CZK", Now.Date, "cz-fs");

        Assert.Equal(24.5m, (await service.FetchAsync(need))?.Rate);
        Assert.Equal(24.5m, service.TryGet(need)?.Rate);
        Assert.False(File.Exists(Path.Combine(_folder, "central_bank_rates.json")));

        now += CentralBankRateService.RetryAfter;
        Assert.Null(service.TryGet(need));
        Assert.False(service.IsSettled(need));
    }

    [Fact]
    public async Task AFinalRate_IsKeptOnDisk_ForTheNextLaunch()
    {
        var feed = new FakeFeed("MNB", "HUF", new CentralBankPublication(new DateTime(2026, 12, 18), null, Rates(("EUR", 365.98m))));
        var need = Need("EUR", "HUF", new DateTime(2026, 12, 18), "hu-nav");
        await Service(feed, onDisk: true).FetchAsync(need);

        var next = Service(new FakeFeed("MNB", "HUF"), onDisk: true);
        await next.LoadAsync();

        Assert.Equal(new CentralBankRate(365.98m, new DateTime(2026, 12, 18), "MNB", null), next.TryGet(need));
        Assert.True(next.IsSettled(need));
    }

    [Fact]
    public async Task APeggedCurrency_TakesTheBanksFixedDollarRate_OnTheDay()
    {
        var feed = CentralBankRateService.FeedFor("ae-fta")!;
        var rate = await Service(feed).FetchAsync(Need("USD", "AED", new DateTime(2026, 12, 20), "ae-fta"));

        Assert.Equal(new CentralBankRate(3.6725m, new DateTime(2026, 12, 20), "CBUAE", null), rate);
        Assert.Null(await Service(feed).FetchAsync(Need("EUR", "AED", new DateTime(2026, 12, 20), "ae-fta")));
    }

    // ---- Reading each bank's feed ----

    [Fact]
    public void TheEcbFeed_IsReadAsUnitsPerEuro()
    {
        const string csv = """
            KEY,FREQ,CURRENCY,CURRENCY_DENOM,EXR_TYPE,EXR_SUFFIX,TIME_PERIOD,OBS_VALUE
            EXR.D.AUD.EUR.SP00.A,D,AUD,EUR,SP00,A,2026-12-17,1.6631
            EXR.D.AUD.EUR.SP00.A,D,AUD,EUR,SP00,A,2026-12-18,1.6548
            EXR.D.USD.EUR.SP00.A,D,USD,EUR,SP00,A,2026-12-18,1.0695
            """;

        var days = EcbFeed.Parse(csv);

        Assert.Equal([new DateTime(2026, 12, 17), new DateTime(2026, 12, 18)], days.Select(d => d.Date));
        Assert.Equal(1.0695m, days[1].PerUnit["USD"]);
        Assert.True(days[1].QuotedPerBankUnit);
        Assert.False(days[0].PerUnit.ContainsKey("USD"));
    }

    [Fact]
    public void AnEcbRate_IsTakenExactlyAsPublished_SoTheTaxRoundsTheWayTheLawDoes()
    {
        const string csv = """
            KEY,FREQ,CURRENCY,CURRENCY_DENOM,EXR_TYPE,EXR_SUFFIX,TIME_PERIOD,OBS_VALUE
            EXR.D.RON.EUR.SP00.A,D,RON,EUR,SP00,A,2026-12-18,4.2850
            EXR.D.USD.EUR.SP00.A,D,USD,EUR,SP00,A,2026-12-18,1.0695
            """;
        var days = EcbFeed.Parse(csv);
        var feed = new EcbFeed();

        var euros = CentralBankRateService.Pick(feed, days, Need("EUR", "RON", new DateTime(2026, 12, 18), "ro-anaf"))!;
        var dollars = CentralBankRateService.Pick(feed, days, Need("USD", "RON", new DateTime(2026, 12, 18), "ro-anaf"))!;
        var toEuros = CentralBankRateService.Pick(feed, days, Need("USD", "EUR", new DateTime(2026, 12, 18), "sk-fs"))!;

        Assert.Equal(4.2850m, euros.Rate);
        // 1.00 EUR of VAT is exactly 4.285 RON, which rounds up to 4.29.
        Assert.Equal(4.29m, InvoiceParticulars.Convert(1.00m, euros.Rate, "RON"));
        Assert.Equal(4.2850m / 1.0695m, dollars.Rate);
        Assert.Equal(1m / 1.0695m, toEuros.Rate);
    }

    [Fact]
    public void TheNbpFeed_KeepsEachTablesNumber()
    {
        const string json = """
            [{"table":"A","no":"245/A/NBP/2026","effectiveDate":"2026-12-17","rates":[{"currency":"euro","code":"EUR","mid":4.4504},{"currency":"forint (Węgry)","code":"HUF","mid":0.012152}]}]
            """;

        var table = Assert.Single(NbpFeed.Parse(json));

        Assert.Equal("245/A/NBP/2026", table.Table);
        Assert.Equal(4.4504m, table.PerUnit["EUR"]);
        Assert.Equal(0.012152m, table.PerUnit["HUF"]);
    }

    [Fact]
    public void TheCnbFeed_DividesByTheAmountQuoted()
    {
        const string json = """
            {"rates":[{"validFor":"2026-12-18","order":243,"country":"EMU","currency":"euro","amount":1,"currencyCode":"EUR","rate":24.5},
                      {"validFor":"2026-12-18","order":243,"country":"Japan","currency":"yen","amount":100,"currencyCode":"JPY","rate":14.167}]}
            """;

        var day = Assert.Single(CnbFeed.Parse(json));

        Assert.Equal(new DateTime(2026, 12, 18), day.Date);
        Assert.Equal(24.5m, day.PerUnit["EUR"]);
        Assert.Equal(0.14167m, day.PerUnit["JPY"]);
    }

    [Fact]
    public void TheMnbFeed_ReadsTheDocumentInsideTheReply_WithItsDecimalCommas()
    {
        const string soap = """
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"><s:Body><GetExchangeRatesResponse xmlns="http://www.mnb.hu/webservices/"><GetExchangeRatesResult>&lt;MNBExchangeRates&gt;&lt;Day date="2026-12-18"&gt;&lt;Rate unit="1" curr="EUR"&gt;365,98&lt;/Rate&gt;&lt;Rate unit="100" curr="JPY"&gt;211,27&lt;/Rate&gt;&lt;/Day&gt;&lt;Day date="2026-12-17"&gt;&lt;Rate unit="1" curr="EUR"&gt;366,20&lt;/Rate&gt;&lt;/Day&gt;&lt;/MNBExchangeRates&gt;</GetExchangeRatesResult></GetExchangeRatesResponse></s:Body></s:Envelope>
            """;

        var days = MnbFeed.Parse(soap);

        Assert.Equal([new DateTime(2026, 12, 17), new DateTime(2026, 12, 18)], days.Select(d => d.Date));
        Assert.Equal(365.98m, days[1].PerUnit["EUR"]);
        Assert.Equal(2.1127m, days[1].PerUnit["JPY"]);
    }

    [Fact]
    public async Task TheNbpFeed_AsksForTableB_OnlyForACurrencyTableADoesNotList()
    {
        var asked = new List<string>();
        var http = new HttpClient(new FakeHandler(request =>
        {
            var url = request.RequestUri!.ToString();
            asked.Add(url);
            if (url.Contains("/tables/A/"))
                return Json("""[{"table":"A","no":"245/A/NBP/2026","effectiveDate":"2026-12-17","rates":[{"code":"EUR","mid":4.4504}]}]""");
            return url.Contains("/tables/B/")
                ? Json("""[{"table":"B","no":"050/B/NBP/2026","effectiveDate":"2026-12-16","rates":[{"code":"KES","mid":0.0321}]}]""")
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }));
        var feed = new NbpFeed();

        await feed.FetchAsync(http, new DateTime(2026, 12, 4), new DateTime(2026, 12, 18), ["EUR", "PLN"], CancellationToken.None);
        Assert.Single(asked);

        var days = await feed.FetchAsync(http, new DateTime(2026, 12, 4), new DateTime(2026, 12, 18), ["KES", "PLN"], CancellationToken.None);
        Assert.Equal(3, asked.Count);
        Assert.Equal("050/B/NBP/2026", CentralBankRateService.Pick(feed, days, Need("KES", "PLN", new DateTime(2026, 12, 18)))?.Table);
    }

    [Fact]
    public async Task AFeedWithNothingInTheSpan_IsAnEmptyAnswer()
    {
        var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));

        Assert.Empty(await new EcbFeed().FetchAsync(http, new DateTime(2026, 12, 19), new DateTime(2026, 12, 20), ["USD"], CancellationToken.None));
    }

    // ---- On the invoice ----

    private static readonly Lazy<SalesTaxRulesService> Countries = new(() => SalesTaxTestRules.Service("PL"));

    private static (Invoice Invoice, CompanyData Data) PolishInvoiceInEuros()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Northwind";
        data.Settings.Company.Country = "Poland";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "PL", AgencyId = "pl-ksa", IsHome = true, Frequency = SalesTaxFrequency.Quarterly
        });
        var line = new LineItem { Description = "Work", Quantity = 1, UnitPrice = 100m, TaxCodeId = "PL:standard" };
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", IssueDate = new DateTime(2026, 12, 21), DueDate = new DateTime(2027, 1, 21),
            LineItems = [line], Subtotal = 100m, Total = 123m, Balance = 123m, OriginalCurrency = "EUR", TaxAmount = 23m,
            TaxParts = [new RecordedTaxPart { AgencyId = "pl-ksa", PartId = "pl-vat", Name = "VAT", Percent = 23m, Taxable = 100m, Amount = 23m }]
        };
        return (invoice, data);
    }

    private static string Render(Invoice invoice, CompanyData data, Func<HomeCurrencyRate, CentralBankRate?> bank) =>
        System.Net.WebUtility.HtmlDecode(new InvoiceHtmlRenderer(Countries.Value, DefaultTranslationProvider.Instance, (_, _, _) => 4.40m, bank)
            .RenderInvoice(invoice, InvoiceTemplateFactory.CreateProfessionalTemplate(), data, "€"));

    [Fact]
    public void TheInvoice_ConvertsAtTheBanksRate_AndNamesTheBankItsDayAndTable()
    {
        var (invoice, data) = PolishInvoiceInEuros();
        HomeCurrencyRate? asked = null;

        var html = Render(invoice, data, need =>
        {
            asked = need;
            return new CentralBankRate(4.4612m, new DateTime(2026, 12, 18), "NBP", "246/A/NBP/2026");
        });

        // Monday the 21st: the law takes the NBP table of Friday the 18th.
        Assert.Equal(new HomeCurrencyRate("EUR", "PLN", new DateTime(2026, 12, 18), "pl-ksa"), asked);
        Assert.Contains("102.61 PLN", html);
        Assert.Contains("NBP rate on December 18, 2026 (246/A/NBP/2026): 1 EUR = 4.4612 PLN", html);
        Assert.DoesNotContain("Exchange rate on", html);
    }

    [Fact]
    public void WithoutTheBanksRate_TheInvoiceUsesTheAppsOwn_WithoutNamingABank()
    {
        var (invoice, data) = PolishInvoiceInEuros();

        var html = Render(invoice, data, _ => null);

        Assert.Contains("101.20 PLN", html);
        Assert.Contains("Exchange rate on December 18, 2026: 1 EUR = 4.4 PLN", html);
        Assert.DoesNotContain("NBP", html);
    }

    // ---- Helpers ----

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }

    private sealed class TempPlatform(string root) : IPlatformService
    {
        public PlatformType Platform => PlatformType.Linux;
        public string GetAppDataPath() => root;
        public string GetCachePath() => Path.Combine(root, "cache");
        public void EnsureDirectoryExists(string path) => Directory.CreateDirectory(path);
        public bool SupportsFileSystem => true;
        public bool SupportsNativeDialogs => false;
        public bool SupportsBiometrics => false;
        public Task<bool> IsBiometricAvailableAsync() => Task.FromResult(false);
        public Task<string> GetBiometricAvailabilityDetailsAsync() => Task.FromResult("Not supported");
        public Task<bool> AuthenticateWithBiometricAsync(string reason) => Task.FromResult(false);
        public void StorePasswordForBiometric(string fileId, string password) { }
        public string? GetPasswordForBiometric(string fileId) => null;
        public void ClearPasswordForBiometric(string fileId) { }
        public bool SupportsAutoUpdate => false;
        public int MaxRecentCompanies => 10;
        public string NormalizePath(string path) => path;
        public string CombinePaths(params string[] paths) => Path.Combine(paths);
        public string GetMachineId() => "test-machine-id";
        public StringComparer PathComparer => StringComparer.Ordinal;
    }
}
