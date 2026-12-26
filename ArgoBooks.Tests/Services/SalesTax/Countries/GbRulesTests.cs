using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Assets;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

[Collection("ExchangeRateSingleton")]
public class GbRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 2, 15);

    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 5, 7));
    private static readonly SalesTaxPeriods.Period Q2 = new(new DateTime(2027, 4, 1), new DateTime(2027, 6, 30), new DateTime(2027, 8, 7));

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("GB");

    private static SalesTaxRulesService Service => SalesTaxTestRules.Service("GB");

    private static decimal D(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);

    private static decimal Tax(string codeId, decimal net, DateTime date)
    {
        TaxCodeRule code = Rules.Code(codeId) ?? throw new InvalidOperationException($"GB has no code {codeId}.");
        return code.Parts.Sum(p => Math.Round(net * Rules.Part(p.PartId)!.PercentOn(date)!.Value / 100m, 2, MidpointRounding.AwayFromZero));
    }

    private static TaxCodeRule ProductCode(string kind) => Rules.Codes.Single(c => c.ProductKind == kind);

    private static TaxCodeRule PurchaseCode(string kind) => Rules.Codes.Single(c => c.PurchaseKind == kind);

    private static DateTime? Due(SalesTaxFrequency frequency, DateTime periodEnd) => SalesTaxDueDates.For(Rules, "gb-hmrc", periodEnd, frequency);

    private static FilingMethodRule Flat => Rules.FilingMethods.Single(m => m.Id == "flat");

    /// <summary>A company in England registered with HMRC on the given method, filing quarterly.</summary>
    private static (CompanyData Data, TaxRegistration Reg) Company(string methodId = "regular", string? option = null, DateTime? schemeStart = null)
    {
        TaxRegistration reg = SalesTaxSchemesTests.Registration("GB", "gb-hmrc", methodId, option ?? string.Empty, schemeStart);
        CompanyData data = SalesTaxSchemesTests.Company("United Kingdom", "England", "GBP", reg);
        return (data, reg);
    }

    private static TaxCodeChooser Chooser(CompanyData data, SalesTaxRulesService rules) => new(data, new TaxCodeCatalog(data, rules), rules);

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country, State = state }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    /// <summary>An invoice with its linked revenue carrying the same parts, as sending an invoice records it.</summary>
    private static Invoice InvoiceWithRevenue(CompanyData data, SalesTaxRulesService rules, string codeId, decimal amount, DateTime date)
    {
        List<RecordedTaxPart> parts = TaxPartMath.Compute(new TaxCodeCatalog(data, rules).Resolve(codeId, date)!, amount, amountIncludesTax: false);
        decimal tax = TaxPartMath.Tax(parts);
        var invoice = new Invoice
        {
            Id = "INV-" + (data.Invoices.Count + 1), IssueDate = date, DueDate = date.AddDays(30), OriginalCurrency = "GBP",
            Subtotal = amount, TaxAmount = tax, Total = amount + tax, TotalUSD = amount + tax, TaxParts = parts
        };
        data.Invoices.Add(invoice);
        data.Revenues.Add(new Revenue
        {
            Id = "REV-" + (data.Revenues.Count + 1), Date = date, OriginalCurrency = "GBP", InvoiceId = invoice.Id,
            Total = amount + tax, TotalUSD = amount + tax, TaxAmount = tax, TaxAmountUSD = tax,
            TaxCodeId = codeId, TaxParts = parts.Select(p => p.Clone()).ToList(), PaymentStatus = RevenuePaymentStatus.Paid
        });
        return invoice;
    }

    private static void Pay(CompanyData data, Invoice invoice, decimal amount, DateTime date) =>
        data.Payments.Add(new Payment
        {
            Id = "PAY-" + (data.Payments.Count + 1), InvoiceId = invoice.Id, Date = date, OriginalCurrency = "GBP", Amount = amount, AmountUSD = amount
        });

    #region Rates

    [Theory(DisplayName = "VAT rates (gov.uk/vat-rates): the standard rate is 20%")]
    [InlineData("100.00", "20.00")]
    [InlineData("1234.56", "246.91")]
    [InlineData("0.03", "0.01")]
    public void StandardSale_20Percent(string net, string expected)
    {
        TaxCodeRule code = Rules.Code("standard")!;

        Assert.Equal(D(expected), Tax("standard", D(net), SaleDate));
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.True(code.IsDefault);
        Assert.Equal("gb-vat", Assert.Single(code.Parts).PartId);
    }

    [Fact(DisplayName = "VAT rates: the standard rate is 20% from 4 January 2011")]
    public void StandardRate_From4January2011()
    {
        DatedRate rate = Assert.Single(Rules.Part("gb-vat")!.Rates);

        Assert.Equal(new DateTime(2011, 1, 4), rate.From);
        Assert.Equal(20m, rate.Percent);
    }

    [Fact(DisplayName = "VAT rates: the reduced rate is 5%")]
    public void ReducedSale_5Percent()
    {
        Assert.Equal(5.00m, Tax("reduced", 100.00m, SaleDate));
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("reduced")!.Treatment);
    }

    [Theory(DisplayName = "VAT rates on different goods and services: food, books, newspapers, children's clothes and passenger transport are zero-rated")]
    [InlineData("groceries")]
    [InlineData("books")]
    [InlineData("newspapers")]
    [InlineData("childrensClothing")]
    [InlineData("passengerTransport")]
    public void ZeroRatedKinds(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(0.00m, Tax(code.Id, 100.00m, SaleDate));
        Assert.Equal("gb-vat-zero", Assert.Single(code.Parts).PartId);
    }

    [Theory(DisplayName = "VAT rates on different goods and services: financial services, insurance, education, health services and land are exempt")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("education")]
    [InlineData("healthcare")]
    [InlineData("residentialRent")]
    [InlineData("land")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = ProductCode(kind);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(0.00m, Tax(code.Id, 100.00m, SaleDate));
        // Notice 733 para 6.2: exempt sales count in the flat rate turnover, so the code keeps a 0% part.
        Assert.Equal("gb-vat-zero", Assert.Single(code.Parts).PartId);
    }

    [Fact(DisplayName = "Charging and reclaiming VAT on private school fees: private-school education is 20% from 1 January 2025, so the exempt education code names eligible bodies only")]
    public void ExemptEducation_ExcludesPrivateSchools()
    {
        TaxCodeRule code = ProductCode("education");

        Assert.Equal("Exempt education (eligible body, not a private school)", code.Name);
        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(20.00m, Tax("standard", 100.00m, new DateTime(2025, 1, 1)));
        Assert.Contains(Rules.Sources, s => s.Url.Contains("vat-on-goods-and-services-related-to-private-school-fees"));
    }

    [Fact(DisplayName = "VAT rates: the zero rate is 0% and the zero-rated and exempt codes carry it")]
    public void ZeroAndExemptCodes()
    {
        Assert.Equal(0m, Rules.Part("gb-vat-zero")!.PercentOn(SaleDate));
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("zero")!.Treatment);
        Assert.Equal(TaxTreatment.Exempt, Rules.Code("exempt")!.Treatment);
        Assert.Equal("gb-vat-zero", Assert.Single(Rules.Code("zero")!.Parts).PartId);
        Assert.Equal("gb-vat-zero", Assert.Single(Rules.Code("exempt")!.Parts).PartId);
    }

    [Theory(DisplayName = "Notice 708/6 para 2.1 and VENSAV2083: installed energy-saving materials are zero-rated to 31 March 2027 and 5% from 1 April 2027")]
    [InlineData(2027, 3, 31, "0.00")]
    [InlineData(2027, 4, 1, "50.00")]
    [InlineData(2028, 1, 15, "50.00")]
    public void EnergySaving_RateChangeOn1April2027(int year, int month, int day, string expected)
    {
        Assert.Equal(D(expected), Tax("energy-saving", 1000.00m, new DateTime(year, month, day)));
    }

    [Theory(DisplayName = "Notice 708/6 para 2.2 and VENSAV2083: 5% in Great Britain to 31 March 2022, zero-rated from 1 April 2022")]
    [InlineData(2022, 3, 31, "50.00")]
    [InlineData(2022, 4, 1, "0.00")]
    public void EnergySaving_ZeroRateFrom1April2022(int year, int month, int day, string expected)
    {
        Assert.Equal(D(expected), Tax("energy-saving", 1000.00m, new DateTime(year, month, day)));
    }

    [Fact(DisplayName = "The energy-saving code's name carries the rate, so the 2027 change needs no new code")]
    public void EnergySaving_NameShowsTheRate()
    {
        Assert.Contains("{rate}", Rules.Code("energy-saving")!.Name);
        Assert.Equal(TaxTreatment.Reduced, Rules.Code("energy-saving")!.Treatment);
    }

    [Fact]
    public void NoTaxCode_OutOfScope()
    {
        TaxCodeRule none = Rules.Code("none")!;

        Assert.Equal(TaxTreatment.OutOfScope, none.Treatment);
        Assert.Empty(none.Parts);
    }

    #endregion

    #region Purchases

    [Fact(DisplayName = "Notice 700/65 para 1.2: input tax on business entertainment is not recoverable")]
    public void Entertainment_NothingClaimable()
    {
        TaxCodeRule code = PurchaseCode("entertainment");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal("gb-vat", part.PartId);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Notice 700/64 para 3.1: the VAT on buying a car is generally not recoverable")]
    public void CarPurchase_NothingClaimable()
    {
        TaxCodeRule code = PurchaseCode("vehicles");

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.False(code.ForSales);
    }

    [Fact(DisplayName = "Notice 700/64 para 4.2: 50% of the VAT on a leased car is not recoverable; by hand 1,000.00 x 20% = 200.00, half claimed is 100.00")]
    public void CarLease_HalfClaimable()
    {
        TaxCodeRule code = Rules.Code("car-lease")!;
        Assert.Equal(0.5m, Assert.Single(code.Parts).ClaimableShare);
        Assert.False(code.ForSales);

        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company();
        Expense lease = SalesTaxSchemesTests.Purchase(data, rules, "GB:car-lease", 1000.00m, SaleDate, "GBP");

        Assert.Equal(200.00m, lease.TaxAmount);
        Assert.Equal(100.00m, PurchaseTax.Claimable(lease, PurchaseTax.RuleFor(data, rules)));
        Assert.Equal(-100.00m, SalesTaxReturns.For(data, reg, Q1, rules: rules).Owed);
    }

    [Fact(DisplayName = "Notice 741A paras 5.2 to 5.4: services bought from abroad take the reverse charge; by hand 1,000.00 x 20% = 200.00 owed and claimed")]
    public void ServicesFromAbroad_ReverseCharge()
    {
        TaxCodeRule code = Rules.Code("reverse-charge-purchase")!;
        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal("reverse-charge-purchase", Rules.PlaceOfSupply.ImportedServicesCode);
        Assert.Equal(200.00m, Tax("reverse-charge-purchase", 1000.00m, SaleDate));

        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company();
        Expense service = SalesTaxSchemesTests.Purchase(data, rules, "GB:reverse-charge-purchase", 1000.00m, SaleDate, "GBP");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: rules);
        PartAmounts vat = amounts.Parts.Single(p => p.PartId == "gb-vat");
        Assert.Equal(0.00m, service.TaxAmount);
        Assert.Equal(200.00m, vat.ReverseCharge);
        Assert.Equal(200.00m, vat.ClaimedBack);
        Assert.Equal(0.00m, amounts.Owed);
    }

    [Fact(DisplayName = "Notice 735 para 7.6 and the DRC technical guide: a construction sale under the domestic reverse charge carries no VAT and the customer-to-pay note")]
    public void ConstructionReverseCharge_SaleNote()
    {
        TaxCodeRule code = Rules.Code("construction-reverse-charge-sale")!;

        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
        Assert.Equal("Reverse charge: Customer to pay the VAT to HMRC", code.InvoiceNote);
    }

    [Theory(DisplayName = "DRC technical guide: the construction customer accounts for the VAT at 20% or 5%")]
    [InlineData("construction-reverse-charge-purchase", "gb-vat", "200.00")]
    [InlineData("construction-reverse-charge-purchase-reduced", "gb-vat-reduced", "50.00")]
    public void ConstructionReverseCharge_Purchases(string codeId, string partId, string expected)
    {
        TaxCodeRule code = Rules.Code(codeId)!;

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(partId, Assert.Single(code.Parts).PartId);
        Assert.Equal(D(expected), Tax(codeId, 1000.00m, SaleDate));
    }

    #endregion

    #region Flat Rate Scheme

    [Fact(DisplayName = "VAT Flat Rate Scheme guide, What you pay: 1,000 plus 20% VAT is 1,200, and a photographer at 11% pays 132")]
    public void FlatRate_OfficialExample()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "photography");
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 1000.00m, SaleDate, "GBP");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: rules);

        Assert.Equal(132.00m, amounts.Scheme!.Remittance);
        Assert.Equal(132.00m, amounts.Owed);
        Assert.Equal(68.00m, amounts.Kept);
    }

    [Fact(DisplayName = "Notice 733 paras 4.4 and 4.7, by hand: a limited cost business in its first registered year pays 15.5% of 6,000.00 = 930.00, then 16.5% = 990.00")]
    public void FlatRate_LimitedCostFirstYear()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "limited-cost-business", new DateTime(2027, 1, 1));
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 5000.00m, new DateTime(2027, 2, 1), "GBP");
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 5000.00m, new DateTime(2028, 2, 1), "GBP");

        RegistrationAmounts first = SalesTaxReturns.For(data, reg, Q1, rules: rules);
        Assert.Equal(930.00m, first.Owed);
        Assert.Equal(70.00m, first.Kept);

        var nextQ1 = new SalesTaxPeriods.Period(new DateTime(2028, 1, 1), new DateTime(2028, 3, 31), new DateTime(2028, 5, 7));
        Assert.Equal(990.00m, SalesTaxReturns.For(data, reg, nextQ1, rules: rules).Owed);
    }

    [Fact(DisplayName = "Notice 733 para 6.2, by hand: zero-rated sales are in the flat rate turnover, so IT consultancy at 14.5% of 12,000.00 + 1,000.00 = 1,885.00")]
    public void FlatRate_ZeroRatedSalesInTurnover()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "computer-and-it-consultancy-or-data-processing");
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 10000.00m, SaleDate, "GBP");
        SalesTaxSchemesTests.Sale(data, rules, "GB:zero", 1000.00m, SaleDate, "GBP");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: rules);

        Assert.Equal(1885.00m, amounts.Scheme!.Remittance);
        Assert.Equal(1885.00m, amounts.Owed);
        Assert.Equal(115.00m, amounts.Kept);
    }

    [Fact(DisplayName = "Notice 733 para 6.2, by hand: an exempt sale is in the turnover too, so 12% of 600.00 + 500.00 = 132.00")]
    public void FlatRate_ExemptSalesInTurnover()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "any-other-activity-not-listed-elsewhere");
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 500.00m, SaleDate, "GBP");
        SalesTaxSchemesTests.Sale(data, rules, "GB:exempt", 500.00m, SaleDate, "GBP");

        Assert.Equal(132.00m, SalesTaxReturns.For(data, reg, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact(DisplayName = "Notice 733 para 6.3 and the DRC guide, by hand: outside-scope and reverse-charge sales leave the turnover, so 12% of 1,200.00 = 144.00")]
    public void FlatRate_OutsideScopeAndReverseChargeSalesExcluded()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "any-other-activity-not-listed-elsewhere");
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 1000.00m, SaleDate, "GBP");
        SalesTaxSchemesTests.Sale(data, rules, "GB:construction-reverse-charge-sale", 10000.00m, SaleDate, "GBP");
        SalesTaxSchemesTests.Sale(data, rules, "GB:outside-scope-services", 5000.00m, SaleDate, "GBP");

        Assert.Equal(144.00m, SalesTaxReturns.For(data, reg, Q1, rules: rules).Scheme!.Remittance);
    }

    [Fact(DisplayName = "Notice 733 section 9, by hand: cash-based turnover counts a paid zero-rated sale (12% of 1,000.00 = 120.00) and a standard sale when paid (12% of 2,400.00 = 288.00)")]
    public void FlatRate_CashBasedTurnover()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "any-other-activity-not-listed-elsewhere");
        reg.CashBasis = true;
        Invoice zeroRated = InvoiceWithRevenue(data, rules, "GB:zero", 1000.00m, new DateTime(2027, 1, 20));
        Pay(data, zeroRated, 1000.00m, new DateTime(2027, 2, 10));
        Invoice standard = InvoiceWithRevenue(data, rules, "GB:standard", 2000.00m, new DateTime(2027, 2, 1));
        Pay(data, standard, 2400.00m, new DateTime(2027, 4, 15));

        Assert.Equal(120.00m, SalesTaxReturns.For(data, reg, Q1, rules: rules).Scheme!.Remittance);
        Assert.Equal(288.00m, SalesTaxReturns.For(data, reg, Q2, rules: rules).Scheme!.Remittance);
    }

    [Fact(DisplayName = "Notice 733 para 15.2: VAT is claimed on one capital purchase of 2,000.00 or more including VAT; 1,999.99 claims nothing")]
    public void FlatRate_CapitalPurchaseMinimum()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "any-other-activity-not-listed-elsewhere");
        Expense below = SalesTaxSchemesTests.Purchase(data, rules, "GB:standard", 1666.66m, SaleDate, "GBP");
        Expense atMinimum = SalesTaxSchemesTests.Purchase(data, rules, "GB:standard", 1666.67m, SaleDate, "GBP");
        Expense ordinary = SalesTaxSchemesTests.Purchase(data, rules, "GB:standard", 5000.00m, SaleDate, "GBP");
        data.Assets.Add(new FixedAsset { Id = "AST-1", ExpenseId = below.Id });
        data.Assets.Add(new FixedAsset { Id = "AST-2", ExpenseId = atMinimum.Id });

        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, rules);
        Assert.Equal(1999.99m, below.Total);
        Assert.Equal(0.00m, PurchaseTax.Claimable(below, rule));
        Assert.Equal(2000.00m, atMinimum.Total);
        Assert.Equal(333.33m, PurchaseTax.Claimable(atMinimum, rule));
        Assert.Equal(0.00m, PurchaseTax.Claimable(ordinary, rule));
        Assert.Equal(333.33m, SalesTaxReturns.For(data, reg, Q1, rules: rules).Parts.Single(p => p.PartId == "gb-vat").ClaimedBack);
    }

    [Theory(DisplayName = "Notice 733 para 6.4 and the DRC guide: under the scheme reverse-charge VAT is owed and recovered on the same return, so 200.00 nets to 0.00")]
    [InlineData("GB:reverse-charge-purchase")]
    [InlineData("GB:construction-reverse-charge-purchase")]
    public void FlatRate_ReverseChargeNetsToZero(string codeId)
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "any-other-activity-not-listed-elsewhere");
        Expense service = SalesTaxSchemesTests.Purchase(data, rules, codeId, 1000.00m, SaleDate, "GBP");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: rules);
        PartAmounts vat = amounts.Parts.Single(p => p.PartId == "gb-vat");
        Assert.Equal(200.00m, vat.ReverseCharge);
        Assert.Equal(200.00m, vat.ClaimedBack);
        Assert.Equal(0.00m, amounts.Owed);
        Assert.Equal(1000.00m, PurchaseTax.Cost(service, PurchaseTax.RuleFor(data, rules)));
    }

    [Theory(DisplayName = "VAT Flat Rate Scheme guide, flat rates table: catering 8.5% to 31 March 2022 and 12.5% from 1 April 2022, by hand on 1,200.00")]
    [InlineData(2022, 3, 31, "102.00")]
    [InlineData(2022, 4, 1, "150.00")]
    public void FlatRate_CateringRateChange(int year, int month, int day, string expected)
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, TaxRegistration reg) = Company("flat", "catering-services-including-restaurants-and-takeaways");
        var date = new DateTime(year, month, day);
        SalesTaxSchemesTests.Sale(data, rules, "GB:standard", 1000.00m, date, "GBP");
        DateTime start = new(year, month >= 4 ? 4 : 1, 1);
        var quarter = new SalesTaxPeriods.Period(start, start.AddMonths(3).AddDays(-1), start.AddMonths(4).AddDays(6));

        Assert.Equal(D(expected), SalesTaxReturns.For(data, reg, quarter, rules: rules).Scheme!.Remittance);
    }

    [Theory(DisplayName = "VAT Flat Rate Scheme guide, flat rates table: sample sector rates")]
    [InlineData("accountancy-or-book-keeping", "14.5")]
    [InlineData("advertising", "11")]
    [InlineData("farming-or-agriculture-not-listed-elsewhere", "6.5")]
    [InlineData("general-building-or-construction-services", "9.5")]
    [InlineData("labour-only-building-or-construction-services", "14.5")]
    [InlineData("management-consultancy", "14")]
    [InlineData("post-offices", "5")]
    [InlineData("retailing-food-confectionery-tobacco-newspapers-or-childrens-clothing", "4")]
    [InlineData("hotel-or-accommodation", "10.5")]
    [InlineData("pubs", "6.5")]
    [InlineData("wholesaling-not-listed-elsewhere", "8.5")]
    public void FlatRate_SectorRates(string option, string percent)
    {
        SchemeRateRule row = Flat.Rates.Where(r => r.Option == option && r.From <= SaleDate).MaxBy(r => r.From)!;

        Assert.Equal(D(percent), row.Percent);
    }

    [Fact(DisplayName = "VAT Flat Rate Scheme guide: the table's 54 business types in 63 rows, plus the limited cost rate")]
    public void FlatRate_TableSize()
    {
        Assert.Equal(55, Flat.Rates.Select(r => r.Option).Distinct().Count());
        Assert.Equal(64, Flat.Rates.Count);
        Assert.Equal(4, Flat.Rates.Count(r => r.Option == "pubs"));
        Assert.Equal(4, Flat.Rates.Count(r => r.Option == "hotel-or-accommodation"));
        Assert.Equal(4, Flat.Rates.Count(r => r.Option == "catering-services-including-restaurants-and-takeaways"));
    }

    [Fact(DisplayName = "Notice 733 paras 4.4, 4.7, 6.2, 6.4, 9 and 15.2: the Flat Rate Scheme's settings")]
    public void FlatRate_Settings()
    {
        FilingMethodRule flat = Flat;

        Assert.Equal(FilingMethodKind.PercentOfSales, flat.Kind);
        Assert.Equal(FilingMethodRule.TaxIncluded, flat.Base);
        Assert.Equal(1m, flat.FirstYearReductionPoints);
        Assert.True(flat.CashBasisAllowed);
        Assert.True(flat.ClaimsCapitalPurchases);
        Assert.Equal(2000m, flat.CapitalPurchaseMinimum);
        Assert.True(flat.ClaimsReverseCharge);
        Assert.Null(flat.DominantShare);
        Assert.Null(flat.CreditPercent);
        SchemeRateRule limited = Assert.Single(flat.Rates, r => r.Option == "limited-cost-business");
        Assert.Equal(16.5m, limited.Percent);
        Assert.Equal(new DateTime(2017, 4, 1), limited.From);
    }

    [Fact(DisplayName = "Notice 731: cash accounting is allowed on standard accounting, which is the default method")]
    public void Regular_CashAccounting()
    {
        FilingMethodRule regular = Rules.FilingMethods.Single(m => m.Id == "regular");

        Assert.Equal(FilingMethodKind.Regular, regular.Kind);
        Assert.True(regular.IsDefault);
        Assert.True(regular.CashBasisAllowed);
        Assert.Equal(2, Rules.FilingMethods.Count);
    }

    #endregion

    #region Due dates and frequencies

    [Theory(DisplayName = "Sending a VAT Return: due one calendar month and 7 days after the end of the quarter")]
    [InlineData(2027, 3, 31, 2027, 5, 7)]
    [InlineData(2027, 4, 30, 2027, 6, 7)]
    [InlineData(2027, 6, 30, 2027, 8, 7)]
    [InlineData(2027, 9, 30, 2027, 11, 7)]
    [InlineData(2027, 12, 31, 2028, 2, 7)]
    [InlineData(2024, 6, 30, 2024, 8, 7)]
    public void DueDates_Quarterly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Quarterly, new DateTime(py, pm, pd)));
    }

    [Theory(DisplayName = "Sending a VAT Return and Notice 700 para 20.3.2: a monthly return is due one month and 7 days after the month")]
    [InlineData(2027, 1, 31, 2027, 3, 7)]
    [InlineData(2027, 2, 28, 2027, 4, 7)]
    [InlineData(2027, 11, 30, 2028, 1, 7)]
    public void DueDates_Monthly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Monthly, new DateTime(py, pm, pd)));
    }

    [Theory(DisplayName = "Notice 732 para 1 and section 3: the annual return is due 2 months after the VAT year ends")]
    [InlineData(2027, 3, 31, 2027, 5, 31)]
    [InlineData(2027, 12, 31, 2028, 2, 29)]
    [InlineData(2024, 12, 31, 2025, 2, 28)]
    public void DueDates_Yearly(int py, int pm, int pd, int dy, int dm, int dd)
    {
        Assert.Equal(new DateTime(dy, dm, dd), Due(SalesTaxFrequency.Yearly, new DateTime(py, pm, pd)));
    }

    [Fact(DisplayName = "Notice 700 para 20.3 and Notice 732: quarterly by default, monthly on request, yearly under annual accounting")]
    public void Agency()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("gb-hmrc", agency.Id);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal("GBP", agency.Currency);
        Assert.All(Rules.Parts, p => Assert.Equal("gb-hmrc", p.AgencyId));
    }

    #endregion

    #region Place of supply

    [Theory(DisplayName = "VAT rates: a sale in England, or to a customer in Scotland or Northern Ireland, takes VAT at 20%")]
    [InlineData("England")]
    [InlineData("Scotland")]
    [InlineData("Northern Ireland")]
    public void Sale_InTheUk_TakesStandardVat(string region)
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, _) = Company();
        string customer = AddCustomer(data, "United Kingdom", region);

        TaxChoice choice = Chooser(data, rules).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("GB:standard", choice.CodeId);
        Assert.Equal("GB", choice.Place.Country);
        Assert.Equal("gb-hmrc", choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }

    [Fact(DisplayName = "VAT rates on different goods and services and Notice 703: goods exported outside the UK are zero-rated")]
    public void Sale_GoodsAbroad_IsAnExport()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, _) = Company();
        string customer = AddCustomer(data, "United States", "New York");

        TaxChoice choice = Chooser(data, rules).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("GB:export", choice.CodeId);
        Assert.Equal("export", Rules.PlaceOfSupply.ExportCode);
        Assert.Equal(TaxTreatment.ZeroRated, Rules.Code("export")!.Treatment);
        Assert.False(Rules.Code("export")!.ForPurchases);
    }

    [Fact(DisplayName = "Notice 741A para 6.3: services to a business abroad are supplied where the customer belongs, outside the scope of UK VAT")]
    public void Sale_ServicesToBusinessAbroad_OutsideScope()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, _) = Company();
        string customer = AddCustomer(data, "United States", "New York", "US-123");

        TaxChoice choice = Chooser(data, rules).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("GB:outside-scope-services", choice.CodeId);
        Assert.Empty(Rules.Code("outside-scope-services")!.Parts);
        Assert.Equal(TaxTreatment.OutOfScope, Rules.Code("outside-scope-services")!.Treatment);
    }

    [Fact(DisplayName = "Notice 741A para 6.2: services to a consumer are supplied where the supplier belongs, so UK VAT at 20%")]
    public void Sale_ServicesToConsumerAbroad_UkVat()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, _) = Company();
        string customer = AddCustomer(data, "United States", "New York");

        TaxChoice choice = Chooser(data, rules).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("GB:standard", choice.CodeId);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
    }

    [Fact(DisplayName = "Notice 741A section 5: a service bought from a supplier abroad defaults to the reverse charge")]
    public void Purchase_ServiceFromAbroad()
    {
        SalesTaxRulesService rules = Service;
        (CompanyData data, _) = Company();
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "United States" } };
        data.Suppliers.Add(supplier);

        TaxChoice choice = Chooser(data, rules).ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, null, true));

        Assert.Equal("GB:reverse-charge-purchase", choice.CodeId);
    }

    [Fact(DisplayName = "Notice 700/1 para 9 and Notice 741A sections 5 and 14: foreign sellers owe UK VAT on goods and digital services to consumers; businesses take the reverse charge")]
    public void ForeignSellers()
    {
        ForeignSellerRule sellers = Rules.ForeignSellers!;

        Assert.Equal(ForeignSellerRule.Owed, sellers.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, sellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, sellers.ServicesToBusinesses);
    }

    #endregion

    #region Thresholds and file

    [Fact(DisplayName = "Register for VAT: register when taxable turnover in the last 12 months goes over 90,000")]
    public void Threshold_90000()
    {
        ThresholdRule threshold = Rules.Thresholds[0];

        Assert.Equal(90000m, threshold.Amount);
        Assert.Equal("GBP", threshold.Currency);
        Assert.Equal(ThresholdRule.Previous12Months, threshold.Basis);
        Assert.Equal("gb-hmrc", threshold.AgencyId);
        Assert.Contains("£90,000", threshold.Text);
    }

    [Fact(DisplayName = "Notice 700/1 para 9: a business based outside the UK registers from its first taxable sale, so its threshold is 0")]
    public void Threshold_NonResidentZero()
    {
        Assert.Equal(2, Rules.Thresholds.Count);
        ThresholdRule threshold = Rules.Thresholds[1];

        Assert.Equal(0m, threshold.Amount);
        Assert.Equal("GBP", threshold.Currency);
        Assert.Equal("gb-hmrc", threshold.AgencyId);
    }

    [Fact(DisplayName = "Price Marking Order 2004 guidance: consumer prices include VAT")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
        Assert.Null(Rules.MemberOf);
        Assert.Equal("GBP", Rules.Currency);
        Assert.Equal("United Kingdom", Rules.Name);
    }

    [Fact]
    public void FileDates_AndSources()
    {
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        // The next announced change: energy-saving materials go back to 5% on 1 April 2027.
        Assert.Equal(new DateTime(2027, 4, 1), Rules.ReviewBy);
        Assert.Contains(Rules.Sources, s => s.Url == "https://www.gov.uk/vat-rates");
        Assert.Contains(Rules.Sources, s => s.Url.Contains("flat-rate-scheme-for-small-businesses-vat-notice-733"));
        Assert.Contains(Rules.Sources, s => s.Url.Contains("vensav2083"));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    #endregion

    #region Registration number

    // HMRC Register for VAT: the VAT registration number is 9 digits, and invoices carry it as the VAT registration number (VAT Notice 700, 16.3.1).
    [Theory]
    [InlineData("GB 123 4567 89", false)]
    [InlineData("123456789", false)]
    [InlineData("GB123456789001", false)]
    [InlineData("GB 123 4567 8", true)]
    [InlineData("DE123456789", true)]
    public void NumberFormatCheck(string number, bool looksWrong)
    {
        Assert.Equal(looksWrong, SalesTaxRegistrations.NumberLooksWrong(Rules.Agency("gb-hmrc"), number));
    }

    #endregion
}
