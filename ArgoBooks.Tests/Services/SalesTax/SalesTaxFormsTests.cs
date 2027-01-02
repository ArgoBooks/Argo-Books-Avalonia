using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.ViewModels;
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

    /// <summary>An invoice with one line per code and its linked revenue, which takes its code from the first line as sending an invoice does.</summary>
    private static Invoice InvoiceWithLines(CompanyData data, string currency, DateTime date, decimal deposit, params (string CodeId, decimal Amount)[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        List<LineItem> items = lines.Select(l => new LineItem { Description = l.CodeId, Quantity = 1m, UnitPrice = l.Amount, TaxCodeId = l.CodeId }).ToList();
        List<RecordedTaxPart> parts = InvoiceMath.TaxParts(items, 0m, 0m, 0m, id => catalog.Resolve(id, date), pricesIncludeTax: false);
        decimal subtotal = InvoiceMath.Subtotal(items);
        decimal tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = "INV-" + (data.Invoices.Count + 1), IssueDate = date, DueDate = date.AddDays(30), OriginalCurrency = currency, LineItems = items,
            Subtotal = subtotal, TaxAmount = tax, TaxParts = parts, SecurityDeposit = deposit, Total = subtotal + tax + deposit, TotalUSD = subtotal + tax + deposit
        };
        data.Invoices.Add(invoice);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = currency, InvoiceId = invoice.Id,
            LineItems = items.Select(l => l.Clone()).ToList(), Subtotal = subtotal, Total = subtotal + tax, TotalUSD = subtotal + tax,
            TaxAmount = tax, TaxAmountUSD = tax, TaxCodeId = items.Select(l => l.TaxCodeId).FirstOrDefault(id => id != null),
            TaxParts = parts.Select(p => p.Clone()).ToList(), PaymentStatus = RevenuePaymentStatus.Unpaid
        });
        return invoice;
    }

    private static Payment Pay(CompanyData data, Invoice invoice, decimal amount, DateTime date, bool refund = false)
    {
        var payment = new Payment
        {
            Id = "PAY-" + (data.Payments.Count + 1), InvoiceId = invoice.Id, Date = date, OriginalCurrency = invoice.OriginalCurrency,
            Amount = amount, AmountUSD = amount, IsRefund = refund
        };
        data.Payments.Add(payment);
        return payment;
    }

    [Theory]
    [InlineData("ca-cra", false, true, SalesTaxFormKind.CanadaGstHst)]
    [InlineData("ca-rq", false, true, SalesTaxFormKind.QuebecGstHstQst)]
    [InlineData("au-ato", false, true, SalesTaxFormKind.AustraliaBas)]
    [InlineData("nz-ird", false, true, SalesTaxFormKind.NewZealandGst)]
    [InlineData("au-ato", false, false, null)]
    [InlineData("nz-ird", false, false, null)]
    [InlineData("gb-hmrc", false, true, null)]
    [InlineData("ca-bc", false, true, null)]
    [InlineData("us-ca", false, true, null)]
    [InlineData("ca-cra", true, true, null)]
    public void FormShowsOnlyForCanadaAustraliaAndNewZealand(string agencyId, bool oss, bool home, SalesTaxFormKind? expected)
    {
        var reg = new TaxRegistration { AgencyId = agencyId, IsOss = oss, IsHome = home };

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
        Assert.False(form.QstOnly);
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
    public void NewZealand_BoxFifteenMatchesThePageWithUncodedForeignAndPartlyTaxedRecords()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        ato.IsHome = false;
        CompanyData data = Company("New Zealand", null, "NZD", ird, ato);
        Sale(data, Rules, "NZ:gst", 1000.00m, InQ1, "NZD");
        data.Revenues.Add(new Revenue { Id = "REV-UNCODED", Date = InQ1, OriginalCurrency = "NZD", Subtotal = 230.00m, Total = 230.00m, TotalUSD = 230.00m });
        Sale(data, Rules, "AU:gst", 500.00m, InQ1, "NZD").SupplyPlace = new SupplyPlace { Country = "AU" };
        // A 100.00 receipt that is partly free of GST, so its 5.00 of GST is less than its code's rate gives.
        Expense receipt = Purchase(data, Rules, "NZ:gst", 95.00m, InQ1, "NZD");
        receipt.TaxParts = TaxPartMath.ScaleTo(receipt.TaxParts, 5.00m);
        receipt.TaxAmount = receipt.TaxAmountUSD = 5.00m;
        receipt.Total = receipt.TotalUSD = 100.00m;
        data.Expenses.Add(new Expense
        {
            Id = "EXP-AU", Date = InQ1, OriginalCurrency = "NZD", Total = 110.00m, TotalUSD = 110.00m, TaxAmount = 10.00m, TaxAmountUSD = 10.00m,
            SupplyPlace = new SupplyPlace { Country = "AU" }
        });

        SalesTaxForm form = Form(data, ird);
        decimal owed = SalesTaxPeriodBooks.For(data, ird, Q1, "NZD", SalesTaxReturns.WithoutPartsTaker(data, Rules), Rules).Owed;

        Assert.Equal(145.00m, owed);
        Assert.Equal(1150.00m, Line(form, "5"));
        Assert.Equal(150.00m, Line(form, "8"));
        Assert.Equal(38.33m, Line(form, "11"));
        Assert.Equal(5.00m, Line(form, "12"));
        Assert.Equal(owed, Line(form, "15"));
        Assert.Equal(owed, form.Result);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewZealand_CountsEachInvoiceLineUnderItsOwnCode(bool zeroRatedFirst)
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        (string, decimal)[] lines = zeroRatedFirst ? [("NZ:zero", 500.00m), ("NZ:gst", 1000.00m)] : [("NZ:gst", 1000.00m), ("NZ:zero", 500.00m)];
        InvoiceWithLines(data, "NZD", InQ1, 0m, lines);

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(1650.00m, Line(form, "5"));
        Assert.Equal(500.00m, Line(form, "6"));
        Assert.Equal(1150.00m, Line(form, "7"));
        Assert.Equal(150.00m, Line(form, "8"));
        Assert.Equal(150.00m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void Australia_AnOutOfScopeFirstLineLeavesTheRestOfTheInvoiceInG1()
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        CompanyData data = Company("Australia", null, "AUD", ato);
        InvoiceWithLines(data, "AUD", InQ1, 0m, ("AU:none", 500.00m), ("AU:gst", 1000.00m));

        SalesTaxForm form = Form(data, ato);

        Assert.Equal(1100m, Line(form, "G1"));
        Assert.Equal(100m, Line(form, "1A"));
    }

    [Fact]
    public void NewZealandCashBasis_APaymentTowardTheDepositCountsNoSales()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        ird.CashBasis = true;
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Invoice invoice = InvoiceWithLines(data, "NZD", InQ1, 500.00m, ("NZ:gst", 1000.00m));
        Pay(data, invoice, 500.00m, InQ1);

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(0m, SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed);
        Assert.Equal(0m, Line(form, "5"));
        Assert.Equal(0m, Line(form, "8"));
        Assert.Equal(0m, form.Result);
    }

    [Fact]
    public void NewZealandCashBasis_PayingAgainAfterARefundCountsTheSaleAgain()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        ird.CashBasis = true;
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Invoice invoice = InvoiceWithLines(data, "NZD", InQ1, 0m, ("NZ:gst", 1000.00m));
        Pay(data, invoice, 1150.00m, InQ1);
        Pay(data, invoice, -1150.00m, InQ1.AddDays(5), refund: true);
        Pay(data, invoice, 1150.00m, InQ1.AddDays(10));

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(150.00m, SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed);
        Assert.Equal(1150.00m, Line(form, "5"));
        Assert.Equal(150.00m, Line(form, "8"));
        Assert.Equal(150.00m, form.Result);
    }

    [Fact]
    public void Canada_RefundsLargerThanSalesAreDeductedOnLine107()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "regular", string.Empty);
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Revenue earlier = Sale(data, Rules, "CA:hst-on", 1000.00m, Q1.Start.AddDays(-20), "CAD");
        Refund(data, earlier, 1130.00m, 130.00m);
        Purchase(data, Rules, "CA:hst-on", 100.00m, InQ1, "CAD");

        SalesTaxForm form = Form(data, cra);

        Assert.Equal(0m, Line(form, "101"));
        Assert.Equal(0m, Line(form, "103"));
        Assert.Equal(13.00m, Line(form, "106"));
        Assert.Equal(130.00m, Line(form, "107"));
        Assert.Equal(143.00m, Line(form, "108"));
        Assert.Equal(-143.00m, Line(form, "109"));
        Assert.Equal(143.00m, Line(form, "114"));
        Assert.Equal(SalesTaxReturns.For(data, cra, Q1, rules: Rules).Owed, form.Result);
    }

    /// <summary>An Australian business with the ATO's Jim and Maria adjustments in Q1: a 350 toolbox from an earlier period refunded, a 108 discount on 3,600 of earlier sales, and 1,500 of earlier sales written off, beside 11,000 of sales and 2,200 of purchases with GST.</summary>
    private static (CompanyData Data, TaxRegistration Ato) JimAndMaria(bool fullReporting)
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        ato.FullReporting = fullReporting;
        CompanyData data = Company("Australia", null, "AUD", ato);
        DateTime before = Q1.Start.AddDays(-30);
        Refund(data, Sale(data, Rules, "AU:gst", 350.00m, before, "AUD", includesTax: true), 350.00m, 31.82m);
        Refund(data, Sale(data, Rules, "AU:gst", 3600.00m, before, "AUD", includesTax: true), 108.00m, 9.82m);
        Refund(data, Sale(data, Rules, "AU:gst", 1500.00m, before, "AUD", includesTax: true), 1500.00m, 136.36m, badDebt: true);
        Sale(data, Rules, "AU:gst", 10000.00m, InQ1, "AUD");
        Purchase(data, Rules, "AU:gst", 2000.00m, InQ1, "AUD");
        return (data, ato);
    }

    // ATO, How to make adjustments: the refund, the discount and the debt written off are decreasing adjustments of 350, 108 and 1,500.
    [Fact]
    public void AustraliaFullReporting_PutsTheAtoExampleAdjustmentsInG18()
    {
        (CompanyData data, TaxRegistration ato) = JimAndMaria(fullReporting: true);

        SalesTaxForm form = Form(data, ato);

        Assert.True(form.FullReporting);
        Assert.Equal(11000m, Line(form, "G1"));
        Assert.Equal(11000m, Line(form, "G6"));
        Assert.Equal(0m, Line(form, "G7"));
        Assert.Equal(1000m, Line(form, "G9"));
        Assert.Equal(2200m, Line(form, "G11"));
        Assert.Equal(2200m, Line(form, "G17"));
        Assert.Equal(1958m, Line(form, "G18"));
        Assert.Equal(4158m, Line(form, "G19"));
        Assert.Equal(378m, Line(form, "G20"));
        Assert.Equal(1000m, Line(form, "1A"));
        Assert.Equal(378m, Line(form, "1B"));
        Assert.Equal(SalesTaxReturns.For(data, ato, Q1, rules: Rules).Owed, form.Result);
    }

    // ATO, How to make adjustments: under the accounts method a decreasing adjustment's GST goes in 1B.
    [Fact]
    public void AustraliaSimplerBas_AddsTheGstOfEarlierRefundsAndDebtsWrittenOffTo1B()
    {
        (CompanyData data, TaxRegistration ato) = JimAndMaria(fullReporting: false);

        SalesTaxForm form = Form(data, ato);

        Assert.False(form.FullReporting);
        Assert.DoesNotContain(form.Sections.SelectMany(s => s.Lines), l => l.Number == "G2");
        Assert.Equal(11000m, Line(form, "G1"));
        Assert.Equal(1000m, Line(form, "1A"));
        Assert.Equal(378m, Line(form, "1B"));
        Assert.Equal(622m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ato, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void AustraliaFullReporting_SortsSalesAndPurchasesOntoTheWorksheetLabels()
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        ato.FullReporting = true;
        CompanyData data = Company("Australia", null, "AUD", ato);
        Sale(data, Rules, "AU:gst", 5000.00m, InQ1, "AUD");
        Sale(data, Rules, "AU:export", 2000.00m, InQ1, "AUD");
        Sale(data, Rules, "AU:gst-free", 700.40m, InQ1, "AUD");
        Sale(data, Rules, "AU:input-taxed", 1200.00m, InQ1, "AUD");
        Sale(data, Rules, "AU:none", 300.00m, InQ1, "AUD");
        Expense van = Purchase(data, Rules, "AU:gst", 3000.00m, InQ1, "AUD");
        data.Assets.Add(new FixedAsset { Id = "AST-1", Currency = "AUD", PurchaseDate = InQ1, Cost = 3000.00m, ExpenseId = van.Id });
        Purchase(data, Rules, "AU:gst", 1000.00m, InQ1, "AUD");
        Purchase(data, Rules, "AU:entertainment-gst", 200.00m, InQ1, "AUD");
        Purchase(data, Rules, "AU:gst-free", 150.00m, InQ1, "AUD");
        Purchase(data, Rules, "AU:reverse-charge", 1000.00m, InQ1, "AUD");
        Purchase(data, Rules, "AU:imported-services", 400.00m, InQ1, "AUD");

        SalesTaxForm form = Form(data, ato);

        // G1 holds 5,500.00 with GST, the 1,100.00 the reverse charge adds, 2,000.00 of exports, 700.40 GST-free and 1,200.00 input taxed.
        Assert.Equal(10500m, Line(form, "G1"));
        Assert.Equal(2000m, Line(form, "G2"));
        Assert.Equal(700m, Line(form, "G3"));
        Assert.Equal(1200m, Line(form, "G4"));
        Assert.Equal(3900m, Line(form, "G5"));
        Assert.Equal(6600m, Line(form, "G6"));
        Assert.Equal(600m, Line(form, "G9"));
        Assert.Equal(3300m, Line(form, "G10"));
        Assert.Equal(2970m, Line(form, "G11"));
        Assert.Equal(6270m, Line(form, "G12"));
        Assert.Equal(0m, Line(form, "G13"));
        Assert.Equal(550m, Line(form, "G14"));
        Assert.Equal(220m, Line(form, "G15"));
        Assert.Equal(770m, Line(form, "G16"));
        Assert.Equal(5500m, Line(form, "G17"));
        Assert.Equal(0m, Line(form, "G18"));
        Assert.Equal(500m, Line(form, "G20"));
        Assert.Equal(100m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ato, Q1, rules: Rules).Owed, form.Result);
        Assert.All(form.Sections.SelectMany(s => s.Lines).Where(l => l.Answer == null), l => Assert.True(l.WholeDollars));
    }

    [Fact]
    public void AustraliaFullReporting_NetsAPurchaseCreditAgainstTheDecreasingAdjustments()
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        ato.FullReporting = true;
        CompanyData data = Company("Australia", null, "AUD", ato);
        Refund(data, Sale(data, Rules, "AU:gst", 1000.00m, Q1.Start.AddDays(-30), "AUD"), 1100.00m, 100.00m);
        Sale(data, Rules, "AU:gst", 2000.00m, InQ1, "AUD");
        // A supplier's credit of 330.00 with no purchases to take it off.
        Purchase(data, Rules, "AU:gst", -300.00m, InQ1, "AUD");

        SalesTaxForm form = Form(data, ato);

        Assert.Equal(0m, Line(form, "G11"));
        Assert.Equal(0m, Line(form, "G7"));
        Assert.Equal(770m, Line(form, "G18"));
        Assert.Equal(70m, Line(form, "G20"));
        Assert.Equal(200m, Line(form, "1A"));
        Assert.Equal(130m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ato, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void BasWindow_SwitchesToFullReportingAndKeepsTheChoiceOnTheRegistration()
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        CompanyData data = Company("Australia", null, "AUD", ato);
        Sale(data, Rules, "AU:gst", 1000.00m, InQ1, "AUD");
        Sale(data, Rules, "AU:input-taxed", 500.00m, InQ1, "AUD");
        var modal = new SalesTaxFormModalViewModel(Rules);

        modal.Open(data, ato, Q1, null);
        Assert.True(modal.ShowsReportingChoice);
        Assert.True(modal.IsSimplerBas);
        Assert.DoesNotContain(modal.Sections.SelectMany(s => s.Lines), l => l.Number == "G10");

        modal.IsFullReporting = true;

        Assert.True(ato.FullReporting);
        Assert.False(modal.IsSimplerBas);
        Assert.Contains(modal.Sections.SelectMany(s => s.Lines), l => l.Number == "G10");
        Assert.Contains(modal.Notes, n => n.Contains("G13 yourself"));

        modal.IsSimplerBas = true;

        Assert.False(ato.FullReporting);
        Assert.DoesNotContain(modal.Sections.SelectMany(s => s.Lines), l => l.Number == "G10");
    }

    [Fact]
    public void GstReturnWindow_OffersNoReportingChoiceInNewZealand()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Sale(data, Rules, "NZ:gst", 1000.00m, InQ1, "NZD");
        var modal = new SalesTaxFormModalViewModel(Rules);

        modal.Open(data, ird, Q1, null);

        Assert.False(modal.ShowsReportingChoice);
    }

    [Fact]
    public void Australia_NegativeGstOnPurchasesMovesToGstOnSales()
    {
        TaxRegistration ato = Registration("AU", "au-ato", "regular", string.Empty);
        CompanyData data = Company("Australia", null, "AUD", ato);
        Revenue earlier = Sale(data, Rules, "AU:gst-free", 500.00m, Q1.Start.AddDays(-20), "AUD");
        Refund(data, earlier, 500.00m, 0m);
        // A supplier's credit gives back 5.05 of GST with no purchases to take it off.
        Purchase(data, Rules, "AU:gst", -50.50m, InQ1, "AUD");

        SalesTaxForm form = Form(data, ato);

        Assert.Equal(0m, Line(form, "G1"));
        Assert.Equal(5m, Line(form, "1A"));
        Assert.Equal(0m, Line(form, "1B"));
        Assert.Equal(5m, form.Result);
    }

    [Fact]
    public void NewZealand_NegativeTotalsShowAsZeroWithTheirGstAsAdjustments()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Revenue sale = Sale(data, Rules, "NZ:gst", 100.00m, InQ1, "NZD");
        Refund(data, sale, 1150.00m, 150.00m);
        Purchase(data, Rules, "NZ:gst", -400.00m, InQ1, "NZD");

        SalesTaxForm form = Form(data, ird);

        // Sales of 115.00 less a refund of 1,150.00 leave 1,035.00 below zero, whose 135.00 of GST is a credit; purchases of -460.00 give a 60.00 debit.
        Assert.Equal(0m, Line(form, "5"));
        Assert.Equal(0m, Line(form, "8"));
        Assert.Equal(60.00m, Line(form, "9"));
        Assert.Equal(0m, Line(form, "11"));
        Assert.Equal(0m, Line(form, "12"));
        Assert.Equal(135.00m, Line(form, "13"));
        Assert.Equal(75.00m, Line(form, "15"));
        Assert.Equal(-75.00m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    // IR375 page 18, Kevin's cleaning goods: a 1,000 sale, then a 100 price cut for damaged goods.
    [Fact]
    public void NewZealand_APriceCutOnAnEarlierSaleGoesInPurchasesAndExpenses()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Revenue sale = Sale(data, Rules, "NZ:gst", 1000.00m, Q1.Start.AddDays(-20), "NZD", includesTax: true);
        Refund(data, sale, 100.00m, 13.04m);

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(0m, Line(form, "5"));
        Assert.Equal(100.00m, Line(form, "11"));
        Assert.Equal(13.04m, Line(form, "12"));
        Assert.Equal(13.04m, Line(form, "15"));
        Assert.Equal(-13.04m, form.Result);
        Assert.Contains(form.Sections.SelectMany(s => s.Lines).Single(l => l.Number == "11").Sources, s => s.Kind == SalesTaxFormSourceKind.EarlierRefunds);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void NewZealand_APriceCutInTheSamePeriodShowsTheNetSale()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Revenue sale = Sale(data, Rules, "NZ:gst", 1000.00m, InQ1, "NZD", includesTax: true);
        Refund(data, sale, 100.00m, 13.04m);

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(900.00m, Line(form, "5"));
        Assert.Equal(117.39m, Line(form, "8"));
        Assert.Equal(0m, Line(form, "11"));
        Assert.Equal(117.39m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    // IR375 page 34, XYZ Ltd: a 230 business lunch, half of which can't be deducted, so 15.00 of its GST comes back as an adjustment.
    [Fact]
    public void NewZealand_EntertainmentGoesInBoxElevenInFullWithTheUnclaimedGstInBoxNine()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Purchase(data, Rules, "NZ:entertainment-gst", 200.00m, InQ1, "NZD");

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(230.00m, Line(form, "11"));
        Assert.Equal(30.00m, Line(form, "12"));
        Assert.Equal(15.00m, Line(form, "9"));
        Assert.Equal(15.00m, Line(form, "15"));
        Assert.Equal(-15.00m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    // IR375 page 36, Brent: a 115 invoice including GST that Chris never pays, written off in a later period.
    [Fact]
    public void NewZealand_AnUnpaidInvoiceWrittenOffIsACreditAdjustmentOfThreeTwentyThirds()
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        Revenue sale = Sale(data, Rules, "NZ:gst", 100.00m, Q1.Start.AddDays(-60), "NZD");
        Refund(data, sale, 115.00m, 15.00m, badDebt: true);

        SalesTaxForm form = Form(data, ird);

        Assert.Equal(0m, Line(form, "5"));
        Assert.Equal(0m, Line(form, "11"));
        Assert.Equal(15.00m, Line(form, "13"));
        Assert.Equal(-15.00m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    // Each 10.05 sale records 1.51 of GST, four of them 6.04, but 3/23 of their 46.24 total is 6.03; ten 10.01 sales record 15.00 against 15.01.
    [Theory]
    [InlineData(10.05, 4, "9")]
    [InlineData(10.01, 10, "13")]
    public void NewZealand_TheRoundingDifferenceShowsAsASourceOfItsAdjustment(decimal amount, int count, string box)
    {
        TaxRegistration ird = Registration("NZ", "nz-ird", "regular", string.Empty);
        CompanyData data = Company("New Zealand", null, "NZD", ird);
        for (int i = 0; i < count; i++)
        {
            Sale(data, Rules, "NZ:gst", amount, InQ1, "NZD");
        }

        SalesTaxForm form = Form(data, ird);
        SalesTaxFormLine adjustment = form.Sections.SelectMany(s => s.Lines).Single(l => l.Number == box);

        Assert.Equal(0.01m, adjustment.Amount);
        Assert.Equal([new SalesTaxFormSource(SalesTaxFormSourceKind.Rounding, string.Empty, 0.01m)], adjustment.Sources);
        Assert.Equal(SalesTaxReturns.For(data, ird, Q1, rules: Rules).Owed, form.Result);
    }

    [Fact]
    public void Quebec_ABusinessOutsideQuebecFilesOnlyTheQst()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "regular", string.Empty);
        TaxRegistration rq = Registration("CA", "ca-rq", "regular", string.Empty);
        CompanyData data = Company("Canada", "ON", "CAD", cra, rq);
        Sale(data, Rules, "CA:hst-on", 5000.00m, InQ1, "CAD");
        Sale(data, Rules, "CA:gst-qst", 10000.00m, InQ1, "CAD");

        SalesTaxForm form = Form(data, rq);

        Assert.True(form.QstOnly);
        Assert.Equal(["QST"], form.Sections.Select(s => s.Title));
        Assert.DoesNotContain(form.Sections.SelectMany(s => s.Lines), l => l.Number == "101");
        Assert.Equal(997.50m, Line(form, "203"));
        Assert.Equal(997.50m, form.Result);
        Assert.Equal(SalesTaxReturns.For(data, rq, Q1, rules: Rules).Owed, form.Result);

        var modal = new SalesTaxFormModalViewModel(Rules);
        modal.Open(data, rq, Q1, null);
        Assert.StartsWith("QST return ·", modal.Title);
    }

    [Fact]
    public void FormNote_NamesTheFileButtonOnlyForAPeriodThatHasOne()
    {
        TaxRegistration cra = Registration("CA", "ca-cra", "regular", string.Empty);
        CompanyData data = Company("Canada", "ON", "CAD", cra);
        Sale(data, Rules, "CA:hst-on", 1000.00m, InQ1, "CAD");
        var modal = new SalesTaxFormModalViewModel(Rules);

        modal.Open(data, cra, Q1, "File and pay");
        Assert.Contains(modal.Notes, n => n.Contains("File and pay"));

        modal.Open(data, cra, Q1, null);
        Assert.DoesNotContain(modal.Notes, n => n.Contains("Sales Tax page"));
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
    public void FormWithColumnsPrintsAsAPdf()
    {
        var print = new SalesTaxFormPrint("GSTR-3B · December 2026", "Amounts in ₹.", "Deshmukh Home Furnishings",
        [
            new SalesTaxFormPrintSection("3.1 Tax on sales and reverse-charge purchases",
            [
                new SalesTaxFormPrintLine("(d)", "Purchases where you pay the GST (reverse charge)", "", "", false,
                    [new SalesTaxFormPrintSource("SI/26-27/0010 · Suresh Bhosale", "") { Columns = ["45,000.00", "", "4,050.00", "4,050.00", ""] }])
                {
                    Columns = ["60,000.00", "0.00", "5,400.00", "5,400.00", "0.00"]
                }
            ])
            {
                Headings = ["Taxable value", "IGST", "CGST", "SGST", "Cess"]
            },
            new SalesTaxFormPrintSection("6.1 Paying the tax",
                [new SalesTaxFormPrintLine("", "Total", "", "", true, []) { Columns = ["2,26,850.00", "99,108.00", "1,27,742.00"] }])
            {
                Headings = ["Owed", "Paid with credit", "Paid in cash"]
            }
        ], "Pay in cash", "₹1,27,742.00", [], "Prepared from your books in Argo Books.");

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
