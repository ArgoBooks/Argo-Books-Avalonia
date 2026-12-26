using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class EuRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("EU");

    // The member files are still stubs, so the made-up Zedland and Yland stand in as two EU members.
    private static SalesTaxRules Member(string cc)
    {
        SalesTaxRules member = SalesTaxTestRules.Fixture(cc);
        member.MemberOf = "EU";
        return member;
    }

    private static SalesTaxRulesService Service()
    {
        string cache = Path.Combine(Path.GetTempPath(), "argo-sales-tax-" + Guid.NewGuid().ToString("N"));
        return new SalesTaxRulesService(new UsCachePlatformService(cache), [Rules, Member("ZZ"), Member("ZY")], builtIn: false);
    }

    private static TaxRegistration Registration(string agencyId, bool isOss = false) =>
        new() { Id = Guid.NewGuid().ToString("N"), Country = "ZZ", AgencyId = agencyId, IsHome = !isOss, IsOss = isOss, Frequency = SalesTaxFrequency.Quarterly };

    private static CompanyData Zedland(params TaxRegistration[] more)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.AddRange([Registration("zz-tax"), .. more]);
        return data;
    }

    private static string AddCustomer(CompanyData data, string country, string? taxNumber = null)
    {
        var customer = new Customer { Id = "cus-" + (data.Customers.Count + 1), Address = new Address { Country = country }, TaxNumber = taxNumber };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static void AddSale(CompanyData data, string customerId, DateTime date, decimal beforeTax) =>
        data.Revenues.Add(new Revenue
        {
            Id = "rev-" + (data.Revenues.Count + 1),
            Date = date,
            CustomerId = customerId,
            OriginalCurrency = "EUR",
            Total = beforeTax,
            TaxAmount = 0m
        });

    private static TaxChoice Sale(CompanyData data, string customerId, bool isService = false)
    {
        SalesTaxRulesService rules = Service();
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules).ForSale(new SaleContext(SaleDate, customerId, null, isService));
    }

    [Fact]
    public void IsTheEuropeanUnionBlocFile()
    {
        Assert.Equal("EU", Rules.Country);
        Assert.Equal("European Union", Rules.Name);
        Assert.Equal("EUR", Rules.Currency);
        Assert.NotNull(Rules.Bloc);
        Assert.Null(Service().For("EU"));
        Assert.NotNull(Service().Bloc("EU"));
    }

    // OSS guide p. 36: the tax period is the calendar quarter for the Union scheme (the monthly import scheme is a different scheme).
    [Fact]
    public void UnionScheme_FilesQuarterly()
    {
        Assert.Equal([SalesTaxFrequency.Quarterly], Rules.Bloc!.OssFrequencies);
        Assert.Contains("One Stop Shop", Rules.Bloc.OssAgencyName);
    }

    // OSS guide p. 38: Q1 30 April, Q2 31 July, Q3 31 October, Q4 31 January of the following year, with no shift for weekends or holidays.
    [Theory]
    [InlineData("2027-03-31", "2027-04-30")]
    [InlineData("2027-06-30", "2027-07-31")]
    [InlineData("2027-09-30", "2027-10-31")]
    [InlineData("2027-12-31", "2028-01-31")]
    public void UnionScheme_ReturnDueAtTheEndOfTheMonthAfterTheQuarter(string quarterEnd, string due)
    {
        DateTime end = DateTime.Parse(quarterEnd);

        Assert.Equal(DateTime.Parse(due), SalesTaxDueDates.For(Rules, "zz-oss", end, SalesTaxFrequency.Quarterly));
        Assert.Equal(DateTime.Parse(due), SalesTaxDueDates.For(Registration("zz-oss", isOss: true), end, Service()));
    }

    // OSS guide p. 38: 31 July 2027 is a Saturday and 31 October 2027 a Sunday, and the deadline stays put.
    [Fact]
    public void UnionScheme_WeekendDeadlineDoesNotMove()
    {
        Assert.Equal(DayOfWeek.Saturday, new DateTime(2027, 7, 31).DayOfWeek);
        Assert.Equal(new DateTime(2027, 7, 31), SalesTaxDueDates.For(Rules, "zz-oss", new DateTime(2027, 6, 30), SalesTaxFrequency.Quarterly));
        Assert.Equal(DayOfWeek.Sunday, new DateTime(2027, 10, 31).DayOfWeek);
        Assert.Equal(new DateTime(2027, 10, 31), SalesTaxDueDates.For(Rules, "zz-oss", new DateTime(2027, 9, 30), SalesTaxFrequency.Quarterly));
    }

    [Fact]
    public void UnionScheme_HasNoMonthlyReturn()
    {
        Assert.Null(SalesTaxDueDates.For(Rules, "zz-oss", new DateTime(2027, 1, 31), SalesTaxFrequency.Monthly));
    }

    // OSS guide p. 11 to 12 and p. 29: EUR 10 000 without VAT, in the current and the preceding calendar year, in euro.
    [Fact]
    public void DistanceSalesThreshold_Is10000Euro()
    {
        Assert.Equal(10000m, Rules.Bloc!.DistanceSalesThreshold);
        Assert.Equal("EUR", Rules.Bloc.ThresholdCurrency);
    }

    // OSS guide p. 12 condition 3: the home rules apply while the total "does not exceed EUR 10 000", so exactly 10,000.00 stays at home.
    [Fact]
    public void ConsumerSale_SalesExactlyAtTheThreshold_TaxedAtHome()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2027, 1, 10), 6000.00m);
        AddSale(data, consumer, new DateTime(2027, 2, 10), 4000.00m);

        TaxChoice choice = Sale(data, consumer);

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.Equal("ZZ", choice.Place.Country);
        Assert.False(choice.Unregistered);
    }

    // OSS guide p. 12: once the threshold is exceeded the customer's country's tax is owed; 6,000.00 + 4,000.01 = 10,000.01.
    [Fact]
    public void ConsumerSale_OneCentOverTheThreshold_OwedInTheCustomersCountry()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2027, 1, 10), 6000.00m);
        AddSale(data, consumer, new DateTime(2027, 2, 10), 4000.01m);

        TaxChoice choice = Sale(data, consumer);

        Assert.Equal("ZY", choice.Place.Country);
        Assert.True(choice.Unregistered);
    }

    // OSS guide p. 12 condition 3: the preceding calendar year counts too, so 10,500.00 in 2026 makes a 2027 sale owed abroad.
    [Fact]
    public void ConsumerSale_PrecedingYearOverTheThreshold_OwedInTheCustomersCountry()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2026, 9, 1), 10500.00m);

        TaxChoice choice = Sale(data, consumer);

        Assert.Equal("ZY", choice.Place.Country);
        Assert.True(choice.Unregistered);
    }

    // OSS guide p. 12: registering for the Union scheme applies the customer's country's tax from the first sale.
    [Fact]
    public void ConsumerSale_OssRegistered_OwedInTheCustomersCountryThroughOss()
    {
        TaxRegistration oss = Registration("zz-oss", isOss: true);
        CompanyData data = Zedland(oss);
        string consumer = AddCustomer(data, "ZY");

        TaxChoice choice = Sale(data, consumer);

        Assert.Equal("ZY:standard", choice.CodeId);
        Assert.Equal("ZY", choice.Place.Country);
        Assert.Equal("zz-oss", choice.OwedToAgencyId);
    }

    // OSS guide p. 11: the threshold counts sales to non-taxable persons only, so 10,500.00 to a VAT-registered business leaves it unused.
    [Fact]
    public void ConsumerSale_SalesToBusinessesDoNotCountTowardTheThreshold()
    {
        CompanyData data = Zedland();
        string business = AddCustomer(data, "ZY", "ZY123456");
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, business, new DateTime(2027, 1, 10), 10500.00m);

        TaxChoice choice = Sale(data, consumer);

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.Equal("ZZ", choice.Place.Country);
    }

    // VAT Directive Art. 59c(2): the customer's country's tax applies from the time the threshold is exceeded, so the imported 500.00 that takes 9,800.00 past it is owed there.
    [Fact]
    public void ConsumerSale_ImportedSaleThatCrossesTheThreshold_OwedInTheCustomersCountry()
    {
        CompanyData data = Zedland();
        data.Settings.Localization.Currency = "EUR";
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2027, 1, 10), 9800.00m);
        SalesTaxRulesService rules = Service();
        var sale = new Revenue { Id = "rev-new", Date = SaleDate, CustomerId = consumer, OriginalCurrency = "EUR", Amount = 500.00m, Total = 500.00m };

        TaxChoice choice = ImportedTax.Choose(data, sale, new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules));

        Assert.Equal("ZY", choice.Place.Country);
        Assert.True(choice.Unregistered);
    }

    // A saved sale is in the year's total already, so choosing its code again counts it once: 9,000.00 + 600.00 stays under.
    [Fact]
    public void ConsumerSale_SavedSaleChosenAgain_CountedOnce()
    {
        CompanyData data = Zedland();
        data.Settings.Localization.Currency = "EUR";
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2027, 1, 10), 9000.00m);
        AddSale(data, consumer, SaleDate, 600.00m);
        SalesTaxRulesService rules = Service();

        TaxChoice choice = ImportedTax.Choose(data, data.Revenues[^1], new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules));

        Assert.Equal("ZZ:standard", choice.CodeId);
        Assert.Equal("ZZ", choice.Place.Country);
    }

    // The invoice and quote editors choose each line's code through ForSaleLine, so their unsaved 500.00 takes 9,800.00 past the threshold too.
    [Fact]
    public void ConsumerSale_UnsavedInvoiceLineThatCrossesTheThreshold_OwedInTheCustomersCountry()
    {
        CompanyData data = Zedland();
        data.Settings.Localization.Currency = "EUR";
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2027, 1, 10), 9800.00m);

        TaxChoice choice = TaxCodeChooser.ForSaleLine(data, Service(), SaleDate, consumer, null, 500.00m);

        Assert.Equal("ZY", choice.Place.Country);
        Assert.True(choice.Unregistered);
    }

    // The phone's new invoice is built by InvoiceSendService.BuildNew, which counts its own lines toward the threshold as the editor does: 500.00 after 9,800.00 goes past it, after 9,000.00 it stays under.
    [Theory]
    [InlineData(9800.00, false)]
    [InlineData(9000.00, true)]
    public void ConsumerSale_PhoneInvoice_CountsItsOwnLinesTowardTheThreshold(double earlier, bool taxedAtHome)
    {
        CompanyData data = Zedland();
        data.Settings.Localization.Currency = "EUR";
        string consumer = AddCustomer(data, "ZY");
        AddSale(data, consumer, new DateTime(2027, 1, 10), (decimal)earlier);
        var lines = new List<LineItem> { new() { Description = "Lamp", Quantity = 1, UnitPrice = 500.00m } };

        Invoice invoice = InvoiceSendService.BuildNew(data, Service(), new NewInvoiceRequest(consumer, SaleDate, SaleDate.AddDays(30), lines, null));

        Assert.Equal(taxedAtHome, invoice.LineItems[0].TaxCodeId == "ZZ:standard");
    }

    // Your Europe, cross-border VAT: services to a business in another EU country carry no VAT; the customer pays by reverse charge.
    [Fact]
    public void BusinessServiceSale_ToAnotherMember_IsReverseCharged()
    {
        CompanyData data = Zedland();
        string consumer = AddCustomer(data, "ZY");
        string business = AddCustomer(data, "ZY", "ZY123456");
        AddSale(data, consumer, new DateTime(2027, 1, 10), 10500.00m);

        TaxChoice choice = Sale(data, business, isService: true);

        Assert.Equal("ZZ:reverse-charge-sale", choice.CodeId);
        Assert.False(choice.Unregistered);
    }

    // Your Europe, cross-border VAT: goods sent to a business with a valid EU VAT number in another EU country carry no VAT.
    [Fact]
    public void BusinessGoodsSale_ToAnotherMember_CarriesNoVat()
    {
        CompanyData data = Zedland();
        string business = AddCustomer(data, "ZY", "ZY123456");

        TaxChoice choice = Sale(data, business);

        Assert.Equal("ZZ:zero", choice.CodeId);
        Assert.False(choice.Unregistered);
    }

    [Fact]
    public void Status_IsReady()
    {
        string folder = Path.Combine(RepoRoot(), "tools", "ArgoBooks.SalesTaxRules", "Countries", "EU");

        Assert.Equal(("EU", "European Union", "ready", (string?)null), SalesTaxRulesAssembler.Status(folder));
    }

    [Fact]
    public void CheckedTodayWithSources()
    {
        Assert.Equal(new DateTime(2026, 12, 21), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 12, 21), Rules.ReviewBy);
        Assert.Contains(Rules.Sources, s => s.File == "oss-guide-revised-2027-01-01.pdf");
        Assert.Contains(Rules.Sources, s => s.File == "youreurope-cross-border-vat.html");
    }

    [Fact]
    public void Validates()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "ArgoBooks.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("The tests are not running inside the Argo Books repository.");
    }

    private static IEnumerable<SalesTaxRules> MemberFiles() =>
        SalesTaxTestRules.ReadyCountries().Select(SalesTaxTestRules.Load).Where(r => r.MemberOf == "EU");

    [Fact(DisplayName = "Your Europe, cross-border VAT: the 27 member countries, Belgium, Bulgaria and Cyprus among them")]
    public void Members_ListEveryMemberCountry_WithOrWithoutAFileOfItsOwn()
    {
        List<string> members = Rules.Bloc!.Members!;

        Assert.Equal(27, members.Count);
        Assert.Contains("BE", members);
        Assert.Contains("BG", members);
        Assert.Contains("CY", members);
        Assert.All(MemberFiles(), file => Assert.Contains(file.Country, members));
    }

    [Fact(DisplayName = "VAT Directive art. 226(11): an intra-EU supply of goods cites its exemption on the invoice")]
    public void BusinessGoodsInTheBloc_TakeAZeroRatedSalesCodeThatCitesTheExemption()
    {
        List<SalesTaxRules> withCode = MemberFiles().Where(f => f.PlaceOfSupply.BusinessGoodsInBlocCode != null).ToList();

        Assert.Equal(["AT", "BG", "DE", "FR", "HR", "HU", "IE", "LV", "SK"], withCode.Select(f => f.Country).Order());
        Assert.All(withCode, file =>
        {
            TaxCodeRule code = file.Code(file.PlaceOfSupply.BusinessGoodsInBlocCode!)!;
            Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
            Assert.False(code.ForPurchases);
            Assert.False(string.IsNullOrWhiteSpace(code.InvoiceNote), $"{file.Country}:{code.Id} has no invoice note");
        });
    }

    [Fact(DisplayName = "VAT Directive art. 58: telecom, broadcasting and electronic services to consumers are supplied where the consumer is")]
    public void DigitalServices_AreSuppliedWhereTheConsumerIs_InEveryMember()
    {
        foreach (SalesTaxRules file in MemberFiles().Append(SalesTaxTestRules.Load("GB")))
        {
            Assert.True(file.PlaceOfSupply.Exceptions.Any(e => e.ProductKind == "digitalServices" && e.Place == PlaceOfSupplyRule.Customer),
                $"{file.Country} has no digital services exception");
        }
    }

    [Fact(DisplayName = "VAT Directive art. 45 and 58: a seller outside the EU owes a member's VAT on consumer services only when they are digital")]
    public void ForeignSellers_OweConsumerServiceVat_OnlyOnDigitalServices_InEveryMember()
    {
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers!.ServicesToConsumers);
        Assert.All(MemberFiles(), file => Assert.True(file.ForeignSellers!.ServicesToConsumers == ForeignSellerRule.DigitalOnly,
            $"{file.Country} taxes every consumer service from a seller abroad"));
    }
}
