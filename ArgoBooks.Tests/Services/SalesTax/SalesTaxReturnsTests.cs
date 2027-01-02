using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

[Collection("ExchangeRateSingleton")]
public class SalesTaxReturnsTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30));

    private static TaxRegistration Registration(string country, string agencyId, bool isHome = true) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly, IsHome = isHome };

    private static CompanyData Company(string country, string? province, string currency, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = currency;
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    private static List<RecordedTaxPart> Parts(CompanyData data, string codeId, decimal amount, DateTime date) =>
        TaxPartMath.Compute(new TaxCodeCatalog(data, Rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);

    private static Revenue Sale(CompanyData data, string codeId, decimal amount, DateTime date, string currency = "CAD")
    {
        List<RecordedTaxPart> parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        var sale = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = currency,
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts
        };
        data.Revenues.Add(sale);
        return sale;
    }

    private static Expense Purchase(CompanyData data, string codeId, decimal amount, DateTime date, string currency = "CAD")
    {
        List<RecordedTaxPart> parts = Parts(data, codeId, amount, date);
        decimal tax = TaxPartMath.Tax(parts);
        var purchase = new Expense
        {
            Id = "EXP-" + (data.Expenses.Count + 1), Date = date, OriginalCurrency = currency,
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts
        };
        data.Expenses.Add(purchase);
        return purchase;
    }

    private static PartAmounts Part(RegistrationAmounts amounts, string partId) =>
        amounts.Parts.Single(p => p.PartId == partId);

    [Fact]
    public void OntarioQuarter()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Revenue sale = Sale(data, "CA:hst-on", 1000.00m, new DateTime(2027, 1, 15));
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 2, 10), OriginalCurrency = "CAD",
            Amount = -113.00m, AmountUSD = -113.00m, IsRefund = true, RefundTaxAmount = 13.00m
        });
        Purchase(data, "CA:hst-on", 200.00m, new DateTime(2027, 2, 1));
        Purchase(data, "CA:meals-hst-on", 100.00m, new DateTime(2027, 3, 1));

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);

        PartAmounts hst = Part(amounts, "ca-hst-on");
        Assert.Equal("CAD", amounts.Currency);
        Assert.Equal(130.00m, hst.Collected);
        Assert.Equal(13.00m, hst.Refunded);
        Assert.Equal(32.50m, hst.ClaimedBack);
        Assert.Equal(84.50m, amounts.Owed);
        Assert.False(amounts.Pending);
    }

    [Fact]
    public void BritishColumbiaQuarter_TwoRegistrations()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        TaxRegistration bc = Registration("CA", "ca-bc");
        CompanyData data = Company("Canada", "BC", "CAD", cra, bc);
        Sale(data, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15));

        Assert.Equal(5.00m, SalesTaxReturns.For(data, cra, Q1, rules: Rules).Owed);
        Assert.Equal(7.00m, SalesTaxReturns.For(data, bc, Q1, rules: Rules).Owed);

        Purchase(data, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 2, 1));

        Assert.Equal(5.00m, Part(SalesTaxReturns.For(data, cra, Q1, rules: Rules), "ca-gst").ClaimedBack);
        Assert.Equal(0.00m, Part(SalesTaxReturns.For(data, bc, Q1, rules: Rules), "ca-pst-bc").ClaimedBack);
        Assert.Equal(7.00m, SalesTaxReturns.For(data, bc, Q1, rules: Rules).Owed);
    }

    [Fact]
    public void AReturnedCashSale_RefundsEachPartOnItsOwnAgencysReturn()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        TaxRegistration bc = Registration("CA", "ca-bc");
        CompanyData data = Company("Canada", "BC", "CAD", cra, bc);
        Revenue sale = Sale(data, "CA:gst-pst-bc", 100.00m, new DateTime(2027, 1, 15));
        sale.Amount = 100.00m;
        sale.CustomerId = "CUS-1";
        sale.PaymentStatus = RevenuePaymentStatus.Paid;
        sale.LineItems = [new LineItem { Description = "Chair", Quantity = 1, UnitPrice = 100.00m }];
        var returned = new Return
        {
            Id = "RET-1", OriginalTransactionId = sale.Id, ReturnType = "Customer", ReturnDate = new DateTime(2027, 2, 10),
            RefundAmount = 112.00m, Status = ReturnStatus.Completed
        };
        data.Returns.Add(returned);

        Payment refund = ReturnRefunds.Record(data, returned)!.Payment!;

        Assert.Empty(refund.InvoiceId);
        Assert.Empty(refund.RevenueId);
        Assert.Equal(5.00m, Part(SalesTaxReturns.For(data, cra, Q1, rules: Rules), "ca-gst").Refunded);
        Assert.Equal(7.00m, Part(SalesTaxReturns.For(data, bc, Q1, rules: Rules), "ca-pst-bc").Refunded);
        Assert.Equal(0.00m, SalesTaxReturns.For(data, cra, Q1, rules: Rules).Owed);
        Assert.Equal(0.00m, SalesTaxReturns.For(data, bc, Q1, rules: Rules).Owed);
        Assert.True(SalesTaxReturns.TaxWithoutParts(data, cra, Q1, SalesTaxReturns.WithoutPartsTaker(data, Rules), (usd, _) => usd, Rules).IsEmpty);
    }

    [Fact]
    public void RefundSplitsByParts()
    {
        TaxRegistration rq = Registration("CA", "ca-rq");
        CompanyData data = Company("Canada", "QC", "CAD", rq);
        var invoice = new Invoice
        {
            Id = "INV-1", IssueDate = new DateTime(2027, 1, 15), OriginalCurrency = "CAD", Total = 114.98m, TaxAmount = 14.98m,
            TaxParts = Parts(data, "CA:gst-qst", 100.00m, new DateTime(2027, 1, 15))
        };
        data.Invoices.Add(invoice);
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = invoice.Id, Date = new DateTime(2027, 2, 10), OriginalCurrency = "CAD",
            Amount = -57.49m, AmountUSD = -57.49m, IsRefund = true
        });

        RegistrationAmounts amounts = SalesTaxReturns.For(data, rq, Q1, rules: Rules);

        Assert.Equal(2.50m, Part(amounts, "ca-gst").Refunded);
        Assert.Equal(4.99m, Part(amounts, "ca-qst").Refunded);
    }

    [Fact]
    public void ReverseChargePurchase()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Expense service = Purchase(data, "ZZ:reverse-charge-purchase", 1000.00m, new DateTime(2027, 2, 1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, zz, Q1, rules: Rules);

        Assert.Equal(0m, service.TaxAmount);
        PartAmounts vat = Part(amounts, "zz-vat");
        Assert.Equal(200.00m, vat.ReverseCharge);
        Assert.Equal(200.00m, vat.ClaimedBack);
        Assert.Equal(0.00m, amounts.Owed);
        Assert.Equal(1000.00m, PurchaseTax.Cost(service, PurchaseTax.RuleFor(data, Rules)));
    }

    [Fact]
    public void ForeignRegistrationCurrency()
    {
        // Rates exist only for past dates, so this sale falls in the last quarter of 2026.
        var date = new DateTime(2026, 11, 16);
        var q4 = new SalesTaxPeriods.Period(new DateTime(2026, 10, 1), new DateTime(2026, 12, 31), new DateTime(2027, 1, 31));
        TaxRegistration zz = Registration("ZZ", "zz-tax", isHome: false);
        CompanyData data = Company("Canada", "ON", "CAD", Registration("CA", "ca-cra"), zz);
        Sale(data, "ZZ:standard", 1000.00m, date, "EUR");

        RegistrationAmounts inEuros = SalesTaxReturns.For(data, zz, q4, rules: Rules);

        Assert.Equal("EUR", inEuros.Currency);
        Assert.Equal(200.00m, Part(inEuros, "zz-vat").Collected);

        data.Revenues.Clear();
        Revenue inDollars = Sale(data, "ZZ:standard", 1571.43m, date);
        Assert.Equal(314.29m, inDollars.TaxAmount);
        inDollars.TotalUSD = inDollars.Total * 0.70m;
        inDollars.TaxAmountUSD = inDollars.TaxAmount * 0.70m;

        ExchangeRateService? prior = SetRates(date);
        try
        {
            RegistrationAmounts converted = SalesTaxReturns.For(data, zz, q4, rules: Rules);

            Assert.Equal(200.00m, Part(converted, "zz-vat").Collected);
            Assert.False(converted.Pending);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void AnInvoiceSuppliedBeforeItIsIssued_CountsOnItsTaxPoint_AtTheRateItPrinted()
    {
        SalesTaxRules zedland = SalesTaxTestRules.Fixture("ZZ");
        zedland.Agencies[0].HomeCurrencyTax = new HomeCurrencyTaxRule { RateDay = HomeCurrencyTaxRule.DayBefore };
        SalesTaxRulesService rules = SalesTaxTestRules.With(zedland);
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        var invoice = new Invoice
        {
            Id = "INV-1", InvoiceNumber = "INV-1", IssueDate = new DateTime(2027, 4, 5), SupplyDate = new DateTime(2027, 3, 26),
            OriginalCurrency = "USD", Subtotal = 1000m, TaxAmount = 200m, Total = 1200m,
            LineItems = [new LineItem { Description = "Work", Quantity = 1, UnitPrice = 1000m, TaxCodeId = "ZZ:standard" }]
        };
        data.Invoices.Add(invoice);
        List<RecordedTaxPart> parts = TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve("ZZ:standard", invoice.SupplyDate.Value)!, 1000m, amountIncludesTax: false);
        invoice.TaxParts = parts;
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", InvoiceId = "INV-1", Date = invoice.IssueDate, OriginalCurrency = "USD",
            Total = 1200m, TotalUSD = 1200m, TaxAmount = 200m, TaxAmountUSD = 200m, TaxCodeId = "ZZ:standard", TaxParts = parts
        });

        string cache = Path.Combine(Path.GetTempPath(), "argo-rates-" + Guid.NewGuid().ToString("N"));
        var service = new ExchangeRateService(new UsCachePlatformService(cache), new HttpClient(new TestRatesHandler()));
        var rates = (ExchangeRateCache)typeof(ExchangeRateService).GetField("_cache", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(service)!;
        rates.SetRate("USD", "EUR", new DateTime(2027, 3, 25), 0.80m);
        rates.SetRate("USD", "EUR", new DateTime(2027, 3, 26), 0.85m);
        rates.SetRate("USD", "EUR", new DateTime(2027, 4, 5), 0.90m);
        ExchangeRateService? prior = SetInstance(service);
        try
        {
            RegistrationAmounts march = SalesTaxReturns.For(data, zz, Q1, rules: rules);
            RegistrationAmounts april = SalesTaxReturns.For(data, zz, new SalesTaxPeriods.Period(new DateTime(2027, 4, 1), new DateTime(2027, 6, 30), new DateTime(2027, 7, 31)), rules: rules);

            Assert.Equal(160.00m, Part(march, "zz-vat").Collected);
            Assert.Empty(april.Parts);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    [Fact]
    public void PendingRate()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Revenue sale = Sale(data, "CA:hst-on", 1000.00m, new DateTime(2027, 1, 15), "USD");
        sale.IsPendingConversion = true;

        Assert.True(SalesTaxReturns.For(data, cra, Q1, rules: Rules).Pending);
    }

    [Fact]
    public void OneStopShop_OwesEachMemberCountrysParts()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax");
        TaxRegistration oss = new() { Id = "oss", Country = "ZZ", AgencyId = "zz-oss", IsOss = true, Frequency = SalesTaxFrequency.Quarterly };
        CompanyData data = Company("Zedland", null, "EUR", zz, oss);
        Sale(data, "ZY:standard", 100.00m, new DateTime(2027, 1, 15), "EUR");
        Sale(data, "ZZ:standard", 100.00m, new DateTime(2027, 1, 15), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, oss, Q1, rules: Rules);

        Assert.Equal("EUR", amounts.Currency);
        Assert.Equal(25.00m, Part(amounts, "zy-vat").Collected);
        Assert.Equal(25.00m, amounts.Owed);
        Assert.Equal(20.00m, SalesTaxReturns.For(data, zz, Q1, rules: Rules).Owed);
    }

    [Fact]
    public void RecordsWithoutParts_AreCountedNotDropped()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, "CA:hst-on", 1000.00m, new DateTime(2027, 1, 15));
        data.Revenues.Add(new Revenue
        {
            Id = "REV-OLD", Date = new DateTime(2027, 2, 1), OriginalCurrency = "CAD",
            Total = 113.00m, TotalUSD = 113.00m, TaxAmount = 13.00m, TaxAmountUSD = 13.00m
        });
        data.Expenses.Add(new Expense
        {
            Id = "EXP-OLD", Date = new DateTime(2027, 2, 1), OriginalCurrency = "CAD",
            Total = 50.00m, TotalUSD = 50.00m
        });

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);

        Assert.Equal(130.00m, amounts.Owed);
        WithoutPartsAmounts loose = SalesTaxReturns.TaxWithoutParts(data, cra, Q1, SalesTaxReturns.WithoutPartsTaker(data, Rules), (usd, _) => usd, Rules);
        Assert.Equal(13.00m, loose.Collected);
    }

    // CRA RC4058: the Quick Method gives no input tax credit on ordinary purchases, with or without parts.
    [Fact]
    public void APurchaseWithoutParts_UnderTheQuickMethod_ClaimsNothing()
    {
        TaxRegistration cra = SalesTaxSchemesTests.Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        data.Expenses.Add(new Expense
        {
            Id = "EXP-OLD", Date = new DateTime(2027, 2, 1), OriginalCurrency = "CAD",
            Total = 113.00m, TotalUSD = 113.00m, TaxAmount = 13.00m, TaxAmountUSD = 13.00m
        });

        WithoutPartsAmounts loose = SalesTaxReturns.TaxWithoutParts(data, cra, Q1, SalesTaxReturns.WithoutPartsTaker(data, Rules), (usd, _) => usd, Rules);

        Assert.Equal(0m, loose.ClaimedBack);
        Assert.Equal(113.00m, PurchaseTax.Cost(data.Expenses[0], PurchaseTax.RuleFor(data, Rules)));
    }

    [Fact]
    public void ASaleWithoutPartsWaitingForItsRate_MakesTheReturnPending()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-EUR", Date = new DateTime(2027, 2, 1), OriginalCurrency = "EUR",
            Total = 113.00m, TaxAmount = 13.00m, IsPendingConversion = true
        });

        WithoutPartsAmounts loose = SalesTaxReturns.TaxWithoutParts(data, cra, Q1, SalesTaxReturns.WithoutPartsTaker(data, Rules), (usd, _) => usd, Rules);

        Assert.True(loose.Pending);
        Assert.Equal(0m, loose.Collected);
    }

    // The Sales Tax page and the phone read a period's books through SalesTaxPeriodBooks, so the return waits there too.
    [Fact]
    public void ASaleWithoutPartsWaitingForItsRate_MakesThePeriodsBooksWait()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-EUR", Date = new DateTime(2027, 2, 1), OriginalCurrency = "EUR",
            Total = 113.00m, TaxAmount = 13.00m, IsPendingConversion = true
        });

        SalesTaxPeriodBooks books = SalesTaxPeriodBooks.For(data, cra, Q1, "CAD", SalesTaxReturns.WithoutPartsTaker(data, Rules), Rules);

        Assert.True(books.RateMissing);
        Assert.Equal(0m, books.Collected);
    }

    [Fact]
    public void AnExportWithoutParts_GoesOnTheHomeReturn_EvenWithARegistrationWhereTheCustomerIs()
    {
        TaxRegistration cra = Registration("CA", "ca-cra");
        TaxRegistration florida = Registration("US", "us-fl", isHome: false);
        CompanyData data = Company("Canada", "ON", "CAD", cra, florida);

        var taker = SalesTaxReturns.WithoutPartsTaker(data, Rules);

        Assert.Same(cra, taker("CA:export", new SupplyPlace { Country = "US", Region = "FL" }));
        Assert.Same(florida, taker("custom:US", new SupplyPlace { Country = "US", Region = "FL" }));
    }

    [Fact]
    public void AServiceOutsideTheScope_GoesOnTheHomeReturn_EvenWithARegistrationWhereTheCustomerIs()
    {
        TaxRegistration hmrc = Registration("GB", "gb-hmrc");
        TaxRegistration cra = Registration("CA", "ca-cra", isHome: false);
        CompanyData data = Company("United Kingdom", null, "GBP", hmrc, cra);

        var taker = SalesTaxReturns.WithoutPartsTaker(data, SalesTaxTestRules.Service("GB", "CA"));

        Assert.Same(hmrc, taker("GB:outside-scope-services", new SupplyPlace { Country = "CA", Region = "BC" }));
    }

    private static ExchangeRateService? SetRates(DateTime date)
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-rates-" + Guid.NewGuid().ToString("N"));
        var service = new ExchangeRateService(new UsCachePlatformService(cache), new HttpClient(new TestRatesHandler()));
        ExchangeRateService? prior = SetInstance(service);
        Assert.True(service.GetExchangeRateAsync("USD", "EUR", date).GetAwaiter().GetResult() > 0);
        return prior;
    }

    private static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        PropertyInfo prop = typeof(ExchangeRateService).GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    // 1 CAD = 0.70 USD and 1 EUR = 1.10 USD, given as units per US dollar.
    private sealed class TestRatesHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "CAD": 1.4285714285714285714285714286, "EUR": 0.9090909090909090909090909091 } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }
}
