using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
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

    // HMRC FRS7100 and VAT Notice 733 §4.7: the 1% cut runs to the day before the first anniversary of VAT registration, not of joining the scheme.
    [Fact]
    public void FlatRateFirstYear_CountsFromTheVatRegistration_NotTheDayTheSchemeWasJoined()
    {
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general", new DateTime(2021, 3, 1));
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Sale(data, Rules, "ZZ:standard", 12000.00m, new DateTime(2027, 2, 1), "EUR", includesTax: true);

        Assert.Equal(1980.00m, SalesTaxReturns.For(data, zz, Q1, rules: Rules).Owed);
    }

    // CRA's Quick Method rows for Quebec start on 2025-01-01, so a 2024 quarter has no rate and files as under the regular method, sales and purchases alike.
    [Fact]
    public void QuickMethodDateWithNoRate_OwesAllItsTax_AndClaimsItsPurchases()
    {
        TaxRegistration rq = Registration("CA", "ca-rq", "quick", "services");
        CompanyData data = Company("Canada", "QC", "CAD", rq);
        Sale(data, Rules, "CA:gst-qst", 10000.00m, new DateTime(2024, 11, 15), "CAD");
        Expense purchase = Purchase(data, Rules, "CA:gst-qst", 1000.00m, new DateTime(2024, 11, 20), "CAD");
        var q4 = new SalesTaxPeriods.Period(new DateTime(2024, 10, 1), new DateTime(2024, 12, 31), new DateTime(2025, 1, 31));

        RegistrationAmounts amounts = SalesTaxReturns.For(data, rq, q4, rules: Rules);

        decimal collected = amounts.Parts.Sum(p => p.Collected);
        decimal claimed = amounts.Parts.Sum(p => p.ClaimedBack);
        Assert.Equal(TaxPartMath.Tax(purchase.TaxParts.Where(p => p.AgencyId == "ca-rq")), claimed);
        Assert.True(claimed > 0m);
        Assert.Equal(collected - claimed, amounts.Owed);
        Assert.Equal(purchase.TaxAmount, PurchaseTax.Claimable(purchase, PurchaseTax.RuleFor(data, Rules)));

        Expense later = Purchase(data, Rules, "CA:gst-qst", 1000.00m, new DateTime(2027, 2, 20), "CAD");
        Assert.Equal(0m, PurchaseTax.Claimable(later, PurchaseTax.RuleFor(data, Rules)));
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

    [Fact]
    public void UnpaidSaleKeptLeftOutOfProfit()
    {
        (CompanyData data, _) = QuickMethodCompany(Rules);
        data.Revenues[0].PaymentStatus = RevenuePaymentStatus.Unpaid;

        Assert.Equal(0m, ProfitCalculator.CalculateNetProfitUSD(data, Q1.Start, Q1.End, Rules));
        Assert.Empty(SalesTaxSchemes.KeptByDayUSD(data, Q1.Start, Q1.End, Rules, collectedOnly: true));
        Assert.Equal(418.60m, SalesTaxSchemes.KeptByDayUSD(data, Q1.Start, Q1.End, Rules).Values.Sum());
    }

    [Fact]
    public void QuickMethodRefundGivesBackItsCredit()
    {
        (CompanyData data, TaxRegistration cra) = QuickMethodCompany(Rules);
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = data.Revenues[0].Id, Date = new DateTime(2027, 5, 1), OriginalCurrency = "CAD",
            Amount = -5650.00m, AmountUSD = -5650.00m, IsRefund = true, RefundTaxAmount = 650.00m
        });

        // Half the sale comes back: 8.8% of 5,650.00 and its 1% credit are taken back, so 209.30 of the 650.00 refunded was kept.
        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q2, rules: Rules);
        Assert.Equal(-497.20m, amounts.Scheme!.Remittance);
        Assert.Equal(-56.50m, amounts.Scheme.Credit);
        Assert.Equal(-440.70m, amounts.Owed);
        Assert.Equal(-209.30m, amounts.Kept);
    }

    [Fact]
    public void CreditRoomResetsEachTaxYear()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-on", 30000.00m, new DateTime(2027, 2, 15), "CAD");
        Sale(data, Rules, "CA:hst-on", 10000.00m, new DateTime(2027, 11, 15), "CAD");
        Sale(data, Rules, "CA:hst-on", 10000.00m, new DateTime(2028, 2, 15), "CAD");

        Assert.Equal(300.00m, SalesTaxReturns.For(data, cra, Q1, rules: Rules).Scheme!.Credit);
        var q4 = new SalesTaxPeriods.Period(new DateTime(2027, 10, 1), new DateTime(2027, 12, 31), new DateTime(2028, 1, 31));
        Assert.Equal(0m, SalesTaxReturns.For(data, cra, q4, rules: Rules).Scheme!.Credit);
        var nextQ1 = new SalesTaxPeriods.Period(new DateTime(2028, 1, 1), new DateTime(2028, 3, 31), new DateTime(2028, 4, 30));
        Assert.Equal(113.00m, SalesTaxReturns.For(data, cra, nextQ1, rules: Rules).Scheme!.Credit);
    }

    [Fact]
    public void FlatRateOnCashBasisCountsEachPaymentsShare()
    {
        // A copy of ZZ at 13% VAT and an 8.8% flat rate that may be counted when paid, so the figures match a 10,000.00 + 1,300.00 invoice.
        SalesTaxRules zzFile = SalesTaxTestRules.Fixture("ZZ");
        zzFile.Part("zz-vat")!.Rates.ForEach(r => r.Percent = 13m);
        FilingMethodRule flat = zzFile.FilingMethods.Single(m => m.Id == "flat");
        flat.CashBasisAllowed = true;
        flat.Rates.ForEach(r => r.Percent = 8.8m);
        SalesTaxRulesService rules = ServiceWith(zzFile);

        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        zz.CashBasis = true;
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:standard", 10000.00m, new DateTime(2027, 1, 20), "EUR");
        Assert.Equal(11300.00m, invoice.Total);
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", InvoiceId = invoice.Id, Date = new DateTime(2027, 4, 10), OriginalCurrency = "EUR", Amount = 5650.00m, AmountUSD = 5650.00m
        });

        RegistrationAmounts q1 = SalesTaxReturns.For(data, zz, Q1, rules: rules);
        Assert.Equal(0m, q1.Owed);
        Assert.Equal(0m, q1.Kept);

        // Half paid: the base is 5,000.00 + 650.00 = 5,650.00, so 8.8% of it is owed and the rest of the 650.00 is kept.
        RegistrationAmounts q2 = SalesTaxReturns.For(data, zz, Q2, rules: rules);
        Assert.Equal(497.20m, q2.Scheme!.Remittance);
        Assert.Equal(497.20m, q2.Owed);
        Assert.Equal(152.80m, q2.Kept);

        Dictionary<DateTime, decimal> kept = SalesTaxSchemes.KeptByDayUSD(data, Q1.Start, Q2.End, rules);
        Assert.Equal(new DateTime(2027, 4, 10), Assert.Single(kept).Key);
        Assert.Equal(152.80m, kept[new DateTime(2027, 4, 10)]);
    }

    /// <summary>A copy of ZZ with a 5% reduced code and a scheme at 10% on standard sales and 2% on reduced ones, before tax.</summary>
    private static SalesTaxRulesService ZzWithSplitScheme(decimal? dominantShare, bool zeroPart = false)
    {
        SalesTaxRules zzFile = zeroPart ? ZzWithZeroPart() : SalesTaxTestRules.Fixture("ZZ");
        var from = new DateTime(2020, 1, 1);
        zzFile.Parts.Add(new TaxPartRule { Id = "zz-reduced", Name = "Reduced VAT", AgencyId = "zz-tax", Rates = [new DatedRate { From = from, Percent = 5m }] });
        zzFile.Codes.Add(new TaxCodeRule { Id = "reduced", Name = "Reduced", Treatment = TaxTreatment.Reduced, Parts = [new CodePartRule { PartId = "zz-reduced" }] });
        zzFile.FilingMethods.Add(new FilingMethodRule
        {
            Id = "split", Name = "Split scheme", Kind = FilingMethodKind.PercentOfSales, Base = FilingMethodRule.TaxExcluded, DominantShare = dominantShare,
            Rates =
            [
                new SchemeRateRule { Option = "general", Name = "Standard", PartId = "zz-vat", From = from, Percent = 10m },
                new SchemeRateRule { Option = "general", Name = "Reduced", PartId = "zz-reduced", From = from, Percent = 2m }
            ]
        });
        zzFile.Agency("zz-tax")!.FilingMethods.Add("split");
        return ServiceWith(zzFile);
    }

    private static RegistrationAmounts SplitSchemeQ1(decimal? dominantShare)
    {
        SalesTaxRulesService rules = ZzWithSplitScheme(dominantShare);
        TaxRegistration zz = Registration("ZZ", "zz-tax", "split", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Sale(data, rules, "ZZ:standard", 9500.00m, new DateTime(2027, 2, 1), "EUR");
        Sale(data, rules, "ZZ:reduced", 500.00m, new DateTime(2027, 2, 2), "EUR");
        return SalesTaxReturns.For(data, zz, Q1, rules: rules);
    }

    [Fact]
    public void WithoutDominantShare_EachPartTakesItsOwnRow() =>
        Assert.Equal(960.00m, SplitSchemeQ1(dominantShare: null).Scheme!.Remittance);

    [Fact]
    public void DominantShare_GivesEveryPieceTheDominantRow() =>
        Assert.Equal(1000.00m, SplitSchemeQ1(dominantShare: 90m).Scheme!.Remittance);

    [Fact]
    public void QuickMethodSameHstRateClause()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "quick", "services");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-nb", 5000.00m, new DateTime(2027, 2, 15), "CAD");
        Sale(data, Rules, "CA:hst-nl", 5000.00m, new DateTime(2027, 2, 16), "CAD");
        Sale(data, Rules, "CA:hst-on", 1000.00m, new DateTime(2027, 2, 17), "CAD");

        // 11,500.00 of 12,630.00 is at 15% HST, so every sale takes the New Brunswick HST row: 10.4% of 12,630.00 less 1% of it.
        RegistrationAmounts amounts = SalesTaxReturns.For(data, cra, Q1, rules: Rules);
        Assert.Equal(1313.52m, amounts.Scheme!.Remittance);
        Assert.Equal(126.30m, amounts.Scheme.Credit);
    }

    [Fact]
    public void FlatRateClaimsReverseChargeWhenTheMethodSaysSo()
    {
        SalesTaxRules zzFile = SalesTaxTestRules.Fixture("ZZ");
        zzFile.FilingMethods.Single(m => m.Id == "flat").ClaimsReverseCharge = true;
        SalesTaxRulesService claims = ServiceWith(zzFile);

        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Expense service = Purchase(data, claims, "ZZ:reverse-charge-purchase", 1000.00m, new DateTime(2027, 2, 1), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, zz, Q1, rules: claims);
        PartAmounts vat = amounts.Parts.Single(p => p.PartId == "zz-vat");
        Assert.Equal(200.00m, vat.ReverseCharge);
        Assert.Equal(200.00m, vat.ClaimedBack);
        Assert.Equal(0.00m, amounts.Owed);
        Assert.Equal(1000.00m, PurchaseTax.Cost(service, PurchaseTax.RuleFor(data, claims)));

        Assert.Equal(200.00m, SalesTaxReturns.For(data, zz, Q1, rules: Rules).Owed);
        Assert.Equal(1200.00m, PurchaseTax.Cost(service, PurchaseTax.RuleFor(data, Rules)));
    }

    /// <summary>A copy of ZZ whose zero-rated code carries a 0% part, so untaxed sales count in a scheme's base, and whose flat rate may be counted when paid.</summary>
    internal static SalesTaxRules ZzWithZeroPart()
    {
        SalesTaxRules zzFile = SalesTaxTestRules.Fixture("ZZ");
        zzFile.Parts.Add(new TaxPartRule { Id = "zz-zero", Name = "Zero-rated", AgencyId = "zz-tax", Rates = [new DatedRate { From = new DateTime(2020, 1, 1), Percent = 0m }] });
        zzFile.Code("zero")!.Parts.Add(new CodePartRule { PartId = "zz-zero" });
        zzFile.FilingMethods.Single(m => m.Id == "flat").CashBasisAllowed = true;
        return zzFile;
    }

    [Fact]
    public void RefundOfAnUntaxedSaleLowersTheBase()
    {
        SalesTaxRulesService rules = ServiceWith(ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Revenue sale = Sale(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 1), "EUR");
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 2, 20), OriginalCurrency = "EUR",
            Amount = -400.00m, AmountUSD = -400.00m, IsRefund = true
        });

        // 16.5% of the 600.00 left after the refund.
        Assert.Equal(99.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void FullRefundOfAnUntaxedSale_LeavesNothingWhenThePoundMoves()
    {
        SalesTaxRules zzFile = ZzWithZeroPart();
        zzFile.Currency = "GBP";
        zzFile.Agency("zz-tax")!.Currency = "GBP";
        SalesTaxRulesService rules = ServiceWith(zzFile);
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "GBP", zz);
        Revenue sale = Sale(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 1), "GBP");
        sale.TotalUSD = 1300.00m;
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 3, 1), OriginalCurrency = "GBP",
            Amount = -1000.00m, AmountUSD = -1250.00m, IsRefund = true
        });

        // The whole sale came back, so nothing is left in the flat-rate base whatever the pound did against the dollar.
        Assert.Equal(0.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    private static Payment Refund(CompanyData data, decimal amount, DateTime date, string? invoiceId = null, string? revenueId = null, string currency = "EUR",
        decimal? amountUSD = null)
    {
        var refund = new Payment
        {
            Id = "PAY-" + (data.Payments.Count + 1), InvoiceId = invoiceId ?? string.Empty, RevenueId = revenueId ?? string.Empty, Date = date, OriginalCurrency = currency,
            Amount = -amount, AmountUSD = -(amountUSD ?? amount), IsRefund = true
        };
        data.Payments.Add(refund);
        return refund;
    }

    [Fact]
    public void RefundsBeyondTheSale_TakeOffNoMoreThanAllOfIt()
    {
        SalesTaxRulesService rules = ServiceWith(ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Revenue sale = Sale(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 1), "EUR");
        Refund(data, 700.00m, new DateTime(2027, 2, 10), revenueId: sale.Id);
        Refund(data, 400.00m, new DateTime(2027, 2, 20), revenueId: sale.Id);

        Assert.Equal(0.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void RefundsNamingTheInvoiceOrItsRevenue_ShareOneLimit()
    {
        SalesTaxRulesService rules = ServiceWith(ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Invoice invoice = InvoiceWithRevenue(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 1), "EUR");
        Refund(data, 700.00m, new DateTime(2027, 2, 10), invoiceId: invoice.Id);
        Refund(data, 400.00m, new DateTime(2027, 2, 20), revenueId: data.Revenues.Single().Id);

        Assert.Equal(0.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void RefundInAnotherCurrency_TakesItsShareThroughUsd()
    {
        SalesTaxRules zzFile = ZzWithZeroPart();
        zzFile.Currency = "USD";
        zzFile.Agency("zz-tax")!.Currency = "USD";
        SalesTaxRulesService rules = ServiceWith(zzFile);
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "USD", zz);
        Revenue sale = Sale(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 1), "GBP");
        sale.TotalUSD = 1300.00m;
        Refund(data, 650.00m, new DateTime(2027, 2, 20), revenueId: sale.Id, currency: "USD");

        // 650.00 USD is half of the 1,300.00 USD sale, so 650.00 USD of the base is left: 16.5% of it.
        Assert.Equal(107.25m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact]
    public void RefundOfAnUntaxedSaleWaitingForItsRate_MakesTheReturnPending()
    {
        SalesTaxRulesService rules = ServiceWith(ZzWithZeroPart());
        TaxRegistration zz = Registration("ZZ", "zz-tax", "flat", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Revenue sale = Sale(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 1), "EUR");
        data.Payments.Add(new Payment
        {
            Id = "PAY-1", RevenueId = sale.Id, Date = new DateTime(2027, 3, 1), OriginalCurrency = "USD",
            Amount = -400.00m, AmountUSD = -400.00m, IsRefund = true, IsPendingConversion = true
        });

        Assert.True(SalesTaxReturns.For(data, zz, Q1, rules: rules).Pending);
    }

    [Fact]
    public void DominantShare_LeavesZeroRatedSalesOut()
    {
        SalesTaxRulesService rules = ZzWithSplitScheme(dominantShare: 90m, zeroPart: true);
        TaxRegistration zz = Registration("ZZ", "zz-tax", "split", "general");
        CompanyData data = Company("Zedland", null, "EUR", zz);
        Sale(data, rules, "ZZ:standard", 9000.00m, new DateTime(2027, 2, 1), "EUR");
        Sale(data, rules, "ZZ:reduced", 500.00m, new DateTime(2027, 2, 2), "EUR");
        Sale(data, rules, "ZZ:zero", 1000.00m, new DateTime(2027, 2, 3), "EUR");

        // 9,000.00 is 94.7% of the 9,500.00 taxed, so the taxed sales owe 10% of 9,500.00 and the zero-rated sale owes nothing.
        Assert.Equal(950.00m, SalesTaxReturns.For(data, zz, Q1, rules: rules).Scheme!.Remittance);
    }

    /// <summary>An invoice with its linked revenue carrying the same parts, as sending an invoice records it.</summary>
    private static Invoice InvoiceWithRevenue(CompanyData data, SalesTaxRulesService rules, string codeId, decimal amount, DateTime date, string currency)
    {
        List<RecordedTaxPart> parts = TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
        decimal tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = "INV-" + (data.Invoices.Count + 1), IssueDate = date, DueDate = date.AddDays(30), OriginalCurrency = currency,
            Subtotal = amount, TaxAmount = tax, Total = amount + tax, TotalUSD = amount + tax, TaxParts = parts
        };
        data.Invoices.Add(invoice);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = currency, InvoiceId = invoice.Id,
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts.Select(p => p.Clone()).ToList()
        });
        return invoice;
    }

    /// <summary>A rules service holding the changed file in place of its own and the made-up fixtures for every other.</summary>
    internal static SalesTaxRulesService ServiceWith(SalesTaxRules changed)
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        IEnumerable<SalesTaxRules> fixtures = new[] { "ZZ", "ZY", "ZB" }.Where(cc => cc != changed.Country).Select(SalesTaxTestRules.Fixture);
        return new SalesTaxRulesService(new UsCachePlatformService(cache), fixtures.Prepend(changed), builtIn: false);
    }
}
