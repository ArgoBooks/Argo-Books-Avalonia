using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

[Collection("ExchangeRateSingleton")]
public class SalesTaxSchemesTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA");

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30));
    private static readonly SalesTaxPeriods.Period Q2 = new(new DateTime(2027, 4, 1), new DateTime(2027, 6, 30), new DateTime(2027, 7, 31));

    internal static TaxRegistration Registration(string country, string agencyId, string methodId, string option, DateTime? schemeStart = null) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Country = country, AgencyId = agencyId, Frequency = SalesTaxFrequency.Quarterly,
        IsHome = true, FilingMethodId = methodId, SchemeOption = option, SchemeStart = schemeStart
    };

    internal static CompanyData Company(string country, string? province, string currency, params TaxRegistration[] registrations)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = country;
        data.Settings.Company.ProvinceState = province;
        data.Settings.Localization.Currency = currency;
        data.Settings.Company.SalesTaxRegistrations.AddRange(registrations);
        return data;
    }

    internal static Revenue Sale(CompanyData data, SalesTaxRulesService rules, string codeId, decimal amount, DateTime date, string currency, bool includesTax = false)
    {
        List<RecordedTaxPart> parts = TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve(codeId, date)!, amount, includesTax);
        decimal tax = TaxPartMath.Tax(parts);
        decimal total = includesTax ? amount : amount + tax;
        var sale = new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = currency,
            Subtotal = total - tax, Total = total, TotalUSD = total, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts
        };
        data.Revenues.Add(sale);
        return sale;
    }

    internal static Expense Purchase(CompanyData data, SalesTaxRulesService rules, string codeId, decimal amount, DateTime date, string currency)
    {
        List<RecordedTaxPart> parts = TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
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

    /// <summary>An Ontario services business on the Quick Method with 10,000.00 + 1,300.00 HST of sales in Q1 2027.</summary>
    internal static (CompanyData Data, TaxRegistration Cra) QuickMethodCompany(SalesTaxRulesService rules, string currency = "CAD")
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = Company("Canada", "ON", currency, cra);
        Sale(data, rules, "CA:hst-on", 10000.00m, new DateTime(2027, 2, 15), "CAD");
        return (data, cra);
    }

    [Fact]
    public void QuickMethodOntario()
    {
        (CompanyData data, TaxRegistration cra) = QuickMethodCompany(Rules);

        RegistrationAmounts before = SalesTaxReturns.For(data, cra, Q1, rules: Rules);
        Assert.NotNull(before.Scheme);
        Assert.Equal(994.40m, before.Scheme!.Remittance);
        Assert.Equal(113.00m, before.Scheme.Credit);
        Assert.Equal(881.40m, before.Owed);

        Expense equipment = Purchase(data, Rules, "CA:hst-on", 2000.00m, new DateTime(2027, 3, 1), "CAD");
        ExpenseAssetLink.Apply(data, equipment, null, null, true, AssetType.Equipment, 5m, rules: Rules);
        Expense ordinary = Purchase(data, Rules, "CA:hst-on", 500.00m, new DateTime(2027, 3, 2), "CAD");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);
        Assert.Equal(621.40m, amounts.Owed);
        Assert.Equal(418.60m, amounts.Kept);
        Assert.Equal(260.00m, amounts.Parts.Single(p => p.PartId == "ca-hst-on").ClaimedBack);

        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, Rules);
        Assert.Equal(0m, PurchaseTax.Claimable(ordinary, rule));
        Assert.Equal(565.00m, PurchaseTax.Cost(ordinary, rule));
        Assert.Equal(2000.00m, data.Assets.Single(a => a.ExpenseId == equipment.Id).Cost);
    }

    [Fact]
    public void QuickMethodCreditRunsOut()
    {
        (CompanyData data, TaxRegistration cra) = QuickMethodCompany(Rules);
        Sale(data, Rules, "CA:hst-on", 20000.00m, new DateTime(2027, 5, 10), "CAD");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q2, rules: Rules);

        Assert.Equal(187.00m, amounts.Scheme!.Credit);
        Assert.Equal(1988.80m, amounts.Scheme.Remittance);
        Assert.Equal(1801.80m, amounts.Owed);
    }

    [Fact]
    public void FlatRateFirstYear()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general", new DateTime(2027, 1, 1));
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Sale(data, Rules, "ZZ:standard", 12000.00m, new DateTime(2027, 2, 1), "EUR", includesTax: true);
        Sale(data, Rules, "ZZ:standard", 12000.00m, new DateTime(2028, 2, 1), "EUR", includesTax: true);

        Assert.Equal(1860.00m, SalesTaxReturns.For(data, zz, Q1, rules: Rules).Owed);
        var nextYearQ1 = new SalesTaxPeriods.Period(new DateTime(2028, 1, 1), new DateTime(2028, 3, 31), new DateTime(2028, 5, 7));
        Assert.Equal(1980.00m, SalesTaxReturns.For(data, zz, nextYearQ1, rules: Rules).Owed);
    }

    [Fact]
    public void DeemedShare()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax", "deemed", "retail");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Sale(data, Rules, "ZZ:standard", 50000.00m, new DateTime(2027, 2, 1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, zz, Q1, rules: Rules);

        Assert.Equal(2000.00m, amounts.Owed);
        Assert.Equal(8000.00m, amounts.Kept);

        SchemeSale sale = Assert.Single(SalesTaxSchemes.PerSale(data, zz, Rules));
        Assert.Equal(2000.00m, sale.OwedUSD);
        Assert.Equal(8000.00m, sale.KeptUSD);
    }

    [Fact]
    public void RefundReducesOwedAndKept()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax", "deemed", "retail");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Revenue sale = Sale(data, Rules, "ZZ:standard", 1000.00m, new DateTime(2027, 2, 1), "EUR");
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 3, 1), OriginalCurrency = "EUR",
            Amount = -600.00m, AmountUSD = -600.00m, IsRefund = true, RefundTaxAmount = 100.00m
        });

        RegistrationAmounts amounts = SalesTaxReturns.For(data, zz, Q1, rules: Rules);

        Assert.Equal(20.00m, amounts.Owed);
        Assert.Equal(80.00m, amounts.Kept);
    }

    [Fact]
    public void QuickMethodNinetyPercentRule()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-on", 10000.00m, new DateTime(2027, 2, 15), "CAD");
        Sale(data, Rules, "CA:gst", 500.00m, new DateTime(2027, 2, 16), "CAD");

        // 11,300.00 of 11,825.00 is in Ontario, so the GST-only sale takes the Ontario HST rate: 8.8% of 11,825.00 less 1% of it.
        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);
        Assert.Equal(1040.60m, amounts.Scheme!.Remittance);
        Assert.Equal(118.25m, amounts.Scheme.Credit);

        // Below 90%, each sale keeps its own rate: 8.8% of 11,300.00 and 1.8% of 3,150.00.
        Sale(data, Rules, "CA:gst", 2500.00m, new DateTime(2027, 2, 17), "CAD");
        amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);
        Assert.Equal(1051.10m, amounts.Scheme!.Remittance);
    }

    [Fact]
    public void QuickMethodOntarioGoodsDeductsUncappedCredit()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "quick", "goods");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-on", 1000.00m, new DateTime(2027, 2, 15), "CAD");
        Sale(data, Rules, "CA:gst", 1000.00m, new DateTime(2027, 2, 16), "CAD");

        // 4.4% of 1,130.00 and 0% of 1,050.00 less 2.8% of it, with the 1% credit on both.
        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);
        Assert.Equal(49.72m, amounts.Scheme!.Remittance);
        Assert.Equal(51.20m, amounts.Scheme.Credit);
        Assert.Equal(-1.48m, amounts.Owed);
    }

    [Fact]
    public void QuebecQuickMethodBasePerPart()
    {
        TaxRegistration rq = Registration("CA", "ca-rq", "quick", "services");
        CompanyData data = Company("Canada", "QC", "CAD", rq);
        Sale(data, Rules, "CA:gst-qst", 10000.00m, new DateTime(2027, 2, 15), "CAD");

        // GST: 3.6% of 10,500.00 less 1% of it; QST: 6.6% of 10,997.50 less 1% of it.
        RegistrationAmounts amounts = SalesTaxReturns.For(data, rq, Q1, rules: Rules);
        Assert.Equal(1103.84m, amounts.Scheme!.Remittance);
        Assert.Equal(214.98m, amounts.Scheme.Credit);
    }

    [Fact]
    public void KeptByDay()
    {
        (CompanyData data, _) = QuickMethodCompany(Rules);

        Dictionary<DateTime, decimal> kept = SalesTaxSchemes.KeptByDayUSD(data, Q1.Start, Q1.End, Rules);

        Assert.Equal(418.60m, kept[new DateTime(2027, 2, 15)]);
        Assert.Empty(SalesTaxSchemes.KeptByDayUSD(data, Q2.Start, Q2.End, Rules));
    }

    [Fact]
    public void NetProfitByDayIncludesKept()
    {
        (CompanyData data, _) = QuickMethodCompany(Rules);

        Assert.Equal(10418.60m, ProfitCalculator.CalculateNetProfitUSD(data, Q1.Start, Q1.End, Rules));
        Assert.Equal(0m, ProfitCalculator.CalculateNetProfitUSD(data, Q2.Start, Q2.End, Rules));
        Assert.Equal(10418.60m, ProfitCalculator.CalculateNetProfitByDayUSD(data, Q1.Start, Q1.End, Rules).Values.Sum());
    }

    [Fact]
    public void RegularMethodKeepsNothing()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "regular", "");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-on", 10000.00m, new DateTime(2027, 2, 15), "CAD");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);

        Assert.Null(amounts.Scheme);
        Assert.Equal(0m, amounts.Kept);
        Assert.Empty(SalesTaxSchemes.PerSale(data, cra, Rules));
        Assert.Empty(SalesTaxSchemes.KeptByDayUSD(data, Q1.Start, Q1.End, Rules));
    }
}
