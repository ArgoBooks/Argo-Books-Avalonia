using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;
using static ArgoBooks.Tests.Services.SalesTax.SalesTaxSchemesTests;

namespace ArgoBooks.Tests.Services.SalesTax;

[Collection("ExchangeRateSingleton")]
public class SalesTaxFormsTests
{
    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA", "AU", "NZ", "GB");

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30));

    private static readonly DateTime InQ1 = new(2027, 2, 15);

    private static SalesTaxForm Form(CompanyData data, TaxRegistration reg) => SalesTaxForms.For(data, reg, Q1, Rules)!;

    private static decimal Line(SalesTaxForm form, string number) => form.Sections.SelectMany(s => s.Lines).Single(l => l.Number == number).Amount;

    private static Payment Refund(CompanyData data, Revenue sale, decimal amount, decimal tax, bool badDebt = false)
    {
        var refund = new Payment
        {
            Id = "PAY-" + (data.Payments.Count + 1), RevenueId = sale.Id, InvoiceId = string.Empty, Date = InQ1.AddDays(10),
            OriginalCurrency = sale.OriginalCurrency, Amount = -amount, AmountUSD = -amount, RefundTaxAmount = tax, IsRefund = true,
            IsCreditNote = badDebt, IsBadDebt = badDebt
        };
        data.Payments.Add(refund);
        return refund;
    }

    [Theory]
    [InlineData("ca-cra", false, SalesTaxFormKind.CanadaGstHst)]
    [InlineData("ca-rq", false, SalesTaxFormKind.QuebecGstHstQst)]
    [InlineData("au-ato", false, SalesTaxFormKind.AustraliaBas)]
    [InlineData("nz-ird", false, SalesTaxFormKind.NewZealandGst)]
    [InlineData("gb-hmrc", false, null)]
    [InlineData("ca-bc", false, null)]
    [InlineData("us-ca", false, null)]
    [InlineData("ca-cra", true, null)]
    public void FormShowsOnlyForCanadaAustraliaAndNewZealand(string agencyId, bool oss, SalesTaxFormKind? expected)
    {
        var reg = new TaxRegistration { AgencyId = agencyId, IsOss = oss };

        Assert.Equal(expected, SalesTaxForms.KindFor(reg));
    }

    [Fact]
    public void CanadaRegular_LinesAddUpToWhatThePageOwes()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "regular", string.Empty);
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Revenue sale = Sale(data, Rules, "CA:hst-on", 10000.00m, InQ1, "CAD");
        Revenue unpaid = Sale(data, Rules, "CA:hst-on", 500.00m, InQ1, "CAD");
        Sale(data, Rules, "CA:exempt", 250.40m, InQ1, "CAD");
        Purchase(data, Rules, "CA:hst-on", 2000.00m, InQ1, "CAD");
        Refund(data, sale, 1130.00m, 130.00m);
        Refund(data, unpaid, 565.00m, 65.00m, badDebt: true);

        SalesTaxForm form = Form(data, cra);

        Assert.Equal(9750m, Line(form, "101"));
        Assert.Equal(1235.00m, Line(form, "103"));
        Assert.Equal(1235.00m, Line(form, "105"));
        Assert.Equal(260.00m, Line(form, "106"));
        Assert.Equal(65.00m, Line(form, "107"));
        Assert.Equal(325.00m, Line(form, "108"));
        Assert.Equal(910.00m, Line(form, "109"));
        Assert.Equal(910.00m, Line(form, "113 A"));
        Assert.Equal(0m, Line(form, "114"));
        Assert.Equal(910.00m, Line(form, "115"));
        Assert.Equal(910.00m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, cra, Q1, rules: Rules).Owed, form.Result);
        Assert.DoesNotContain(form.Sections.SelectMany(s => s.Lines), l => l.Number == "405");
    }

    [Fact]
    public void CanadaRegular_LineOneHundredOneRoundsToTheNearestDollar()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "regular", string.Empty);
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-on", 1000.49m, InQ1, "CAD");
        Sale(data, Rules, "CA:zero", 200.02m, InQ1, "CAD");

        Assert.Equal(1201m, Line(Form(data, cra), "101"));
    }

    // CRA guide RC4058, Al and Bob's Lumber Yard: a goods business in Ontario with $9,000 of GST sales and $36,000 of HST sales in its first quarter.
    [Fact]
    public void QuickMethod_MatchesTheCraExample()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "quick", "goods");
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:gst", 9000.00m, InQ1, "CAD", includesTax: true);
        Sale(data, Rules, "CA:hst-on", 36000.00m, InQ1, "CAD", includesTax: true);

        SalesTaxForm form = Form(data, cra);

        Assert.True(form.QuickMethod);
        Assert.Equal(45000m, Line(form, "101"));
        Assert.Equal(1584.00m, Line(form, "103"));
        Assert.Equal(252.00m, Line(form, "106"));
        Assert.Equal(300.00m, Line(form, "107"));
        Assert.Equal(1032.00m, Line(form, "109"));
        Assert.Equal(1032.00m, Line(form, "115"));
        Assert.Equal(SalesTaxReturns.For(data, cra, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void Quebec_GstAndQstEachHaveTheirOwnLines()
    {
        TaxRegistration rq = Registration("CA", "ca-rq", "regular", string.Empty);
        CompanyData data = Company("Canada", "QC", "CAD", rq);
        Sale(data, Rules, "CA:gst-qst", 10000.00m, InQ1, "CAD");
        Purchase(data, Rules, "CA:gst-qst", 1000.00m, InQ1, "CAD");

        SalesTaxForm form = Form(data, rq);

        Assert.Equal(SalesTaxFormKind.QuebecGstHstQst, form.Kind);
        Assert.Equal(["GST/HST", "QST"], form.Sections.Select(s => s.Title));
        Assert.Equal(10000m, Line(form, "101"));
        Assert.Equal(500.00m, Line(form, "103"));
        Assert.Equal(50.00m, Line(form, "106"));
        Assert.Equal(450.00m, Line(form, "113 A"));
        Assert.Equal(997.50m, Line(form, "203"));
        Assert.Equal(997.50m, Line(form, "205"));
        Assert.Equal(99.75m, Line(form, "206"));
        Assert.Equal(99.75m, Line(form, "208"));
        Assert.Equal(897.75m, Line(form, "209"));
        Assert.Equal(897.75m, Line(form, "213 A"));
        Assert.Equal(1347.75m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, rq, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void QuebecQuickMethod_TakesEachTaxsOnePercentCreditOnItsOwnLine()
    {
        TaxRegistration rq = Registration("CA", "ca-rq", "quick", "services");
        CompanyData data = Company("Canada", "QC", "CAD", rq);
        Sale(data, Rules, "CA:gst-qst", 10000.00m, InQ1, "CAD");

        SalesTaxForm form = Form(data, rq);

        // 3.6% and 1% of 10,500.00 with GST; 6.6% and 1% of 10,997.50 with QST.
        Assert.Equal(10500m, Line(form, "101"));
        Assert.Equal(378.00m, Line(form, "103"));
        Assert.Equal(105.00m, Line(form, "107"));
        Assert.Equal(725.84m, Line(form, "203"));
        Assert.Equal(109.98m, Line(form, "207"));
        Assert.Equal(form.Result, Line(form, "113 A") + Line(form, "213 A"));
    }

    [Fact]
    public void Australia_RoundsDownToWholeDollarsWithGstInG1()
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        CompanyData data = Company("Australia", null, "AUD", ato);
        Sale(data, Rules, "AU:gst", 1234.56m, InQ1, "AUD");
        Sale(data, Rules, "AU:gst-free", 500.50m, InQ1, "AUD");
        Sale(data, Rules, "AU:none", 99.00m, InQ1, "AUD");
        Purchase(data, Rules, "AU:gst", 300.99m, InQ1, "AUD");

        SalesTaxForm form = Form(data, ato);
        List<SalesTaxFormLine> lines = form.Sections.SelectMany(s => s.Lines).ToList();

        // G1 is 1,234.56 + 123.46 GST + 500.50, with the cents dropped.
        Assert.Equal(1858m, Line(form, "G1"));
        Assert.Equal("Yes", lines.Single(l => l.Label == "Does the amount shown at G1 include GST?").Answer);
        Assert.Equal(123m, Line(form, "1A"));
        Assert.Equal(30m, Line(form, "1B"));
        Assert.Equal(93m, form.Result);
        Assert.All(lines.Where(l => l.Answer == null), l => Assert.True(l.WholeDollars));
    }

    [Fact]
    public void NewZealand_WorksGstOutAsThreeTwentyThirdsOfTheTotals()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Sale(data, Rules, "NZ:gst", 1000.00m, InQ1, "NZD");
        Sale(data, Rules, "NZ:export", 200.00m, InQ1, "NZD");
        Sale(data, Rules, "NZ:exempt", 80.00m, InQ1, "NZD");
        Purchase(data, Rules, "NZ:gst", 460.00m, InQ1, "NZD");
        Purchase(data, Rules, "NZ:entertainment-gst", 100.00m, InQ1, "NZD");

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(1350.00m, Line(form, "5"));
        Assert.Equal(200.00m, Line(form, "6"));
        Assert.Equal(1150.00m, Line(form, "7"));
        Assert.Equal(150.00m, Line(form, "8"));
        Assert.Equal(7.50m, Line(form, "9"));
        Assert.Equal(157.50m, Line(form, "10"));
        Assert.Equal(644.00m, Line(form, "11"));
        Assert.Equal(84.00m, Line(form, "12"));
        Assert.Equal(0m, Line(form, "13"));
        Assert.Equal(84.00m, Line(form, "14"));
        Assert.Equal(73.50m, Line(form, "15"));
        Assert.Equal(73.50m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void NewZealand_ARefundShowsAsAPositiveBoxFifteen()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Sale(data, Rules, "NZ:gst", 100.00m, InQ1, "NZD");
        Purchase(data, Rules, "NZ:gst", 1000.00m, InQ1, "NZD");

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(135.00m, Line(form, "15"));
        Assert.Equal(-135.00m, form.Result);
    }

    [Fact]
    public void UkRegular_FillsTheNineBoxes()
    {
        TaxRegistration hmrc = Registration("GB", "gb-hmrc", "regular", string.Empty);
        CompanyData data = Company("United Kingdom", null, "GBP", hmrc);
        Sale(data, Rules, "GB:standard", 1000.99m, InQ1, "GBP");
        Sale(data, Rules, "GB:zero", 300.00m, InQ1, "GBP");
        Purchase(data, Rules, "GB:standard", 400.00m, InQ1, "GBP");
        Purchase(data, Rules, "GB:reverse-charge-purchase", 500.00m, InQ1, "GBP");
        Purchase(data, Rules, "GB:construction-reverse-charge-purchase", 250.00m, InQ1, "GBP");

        UkVatReturn vat = UkVatReturn.For(data, hmrc, Q1, Rules)!;

        Assert.Equal(200.20m + 100.00m + 50.00m, vat.Box1);
        Assert.Equal(0m, vat.Box2);
        Assert.Equal(vat.Box1, vat.Box3);
        Assert.Equal(80.00m + 100.00m + 50.00m, vat.Box4);
        Assert.Equal(120.20m, vat.Box5);
        Assert.False(vat.IsRepayment);
        // Services from abroad count in box 6 as well as box 7, building work bought under the domestic reverse charge only in box 7.
        Assert.Equal(1800m, vat.Box6);
        Assert.Equal(1150m, vat.Box7);
        Assert.Equal(0m, vat.Box8);
        Assert.Equal(0m, vat.Box9);
        Assert.Equal(SalesTaxReturns.For(data, hmrc, Q1, rules: Rules).Owed, vat.Box3 - vat.Box4);
    }

    [Fact]
    public void UkRepayment_KeepsBoxFivePositive()
    {
        TaxRegistration hmrc = Registration("GB", "gb-hmrc", "regular", string.Empty);
        CompanyData data = Company("United Kingdom", null, "GBP", hmrc);
        Sale(data, Rules, "GB:standard", 100.00m, InQ1, "GBP");
        Purchase(data, Rules, "GB:standard", 1000.00m, InQ1, "GBP");

        UkVatReturn vat = UkVatReturn.For(data, hmrc, Q1, Rules)!;

        Assert.Equal(180.00m, vat.Box5);
        Assert.True(vat.IsRepayment);
    }

    [Fact]
    public void UkFlatRate_PutsTheVatInclusiveTurnoverInBoxSix()
    {
        TaxRegistration hmrc = Registration("GB", "gb-hmrc", "flat", "limited-cost-business");
        CompanyData data = Company("United Kingdom", null, "GBP", hmrc);
        Sale(data, Rules, "GB:standard", 1000.00m, InQ1, "GBP");
        Purchase(data, Rules, "GB:standard", 400.00m, InQ1, "GBP");

        UkVatReturn vat = UkVatReturn.For(data, hmrc, Q1, Rules)!;

        // 16.5% of the 1,200.00 the customer paid; ordinary purchases claim nothing on the scheme.
        Assert.Equal(198.00m, vat.Box1);
        Assert.Equal(0m, vat.Box4);
        Assert.Equal(198.00m, vat.Box5);
        Assert.Equal(1200m, vat.Box6);
        Assert.Equal(0m, vat.Box7);
    }

    [Fact]
    public void UkPostponedImportVat_GoesInBoxesOneFourAndSeven()
    {
        UkVatReturn vat = UkVatReturn.Work(
        [
            new UkVatEntry(UkVatEntryKind.Sale, 1000.00m, 200.00m),
            new UkVatEntry(UkVatEntryKind.PostponedImportVat, 5000.75m, 1000.15m, 1000.15m)
        ]);

        Assert.Equal(1200.15m, vat.Box1);
        Assert.Equal(1000.15m, vat.Box4);
        Assert.Equal(200.00m, vat.Box5);
        Assert.Equal(1000m, vat.Box6);
        Assert.Equal(5000m, vat.Box7);
    }

    [Fact]
    public void FormPrintsAsAPdf()
    {
        var print = new SalesTaxFormPrint("GST/HST return · July to September 2026", "Amounts in CAD.", "Cedar Ridge IT",
        [
            new SalesTaxFormPrintSection("Net tax calculation",
            [
                new SalesTaxFormPrintLine("103", "GST/HST collected or collectible", "$1,300.00", string.Empty, false,
                    [new SalesTaxFormPrintSource("Sales with HST 13% (ON)", "$1,300.00")]),
                new SalesTaxFormPrintLine("105", "Total GST/HST and adjustments for the period", "$1,300.00", "= 103 + 104", true, [])
            ])
        ], "You owe", "$1,300.00", ["Argo Books doesn't send this return."], "Prepared from your books in Argo Books.");

        byte[] pdf = SalesTaxFormPdfRenderer.Render(print);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void UkFlatRate_CountsOnlyClaimedPurchasesInBoxSeven()
    {
        UkVatReturn vat = UkVatReturn.Work(
        [
            new UkVatEntry(UkVatEntryKind.Purchase, 3000.00m, 600.00m, 600.00m),
            new UkVatEntry(UkVatEntryKind.Purchase, 400.00m, 80.00m)
        ], new UkFlatRate(12000.00m, 1980.00m));

        Assert.Equal(1980.00m, vat.Box1);
        Assert.Equal(600.00m, vat.Box4);
        Assert.Equal(1380.00m, vat.Box5);
        Assert.Equal(12000m, vat.Box6);
        Assert.Equal(3000m, vat.Box7);
    }
}
