using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

/// <summary>The small business schemes, due extensions, advances and interest of the western European files.</summary>
[Collection("ExchangeRateSingleton")]
public class EuSmallBusinessAndPaymentTests
{
    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), null);
    private static readonly SalesTaxPeriods.Period Q4 = new(new DateTime(2027, 10, 1), new DateTime(2027, 12, 31), null);
    private static readonly SalesTaxPeriods.Period December = new(new DateTime(2027, 12, 1), new DateTime(2027, 12, 31), null);
    private static readonly SalesTaxPeriods.Period November = new(new DateTime(2027, 11, 1), new DateTime(2027, 11, 30), null);

    private static (CompanyData Data, TaxRegistration Reg, SalesTaxRulesService Service) Company(string cc, string country, string agencyId,
        string methodId, SalesTaxFrequency frequency = SalesTaxFrequency.Quarterly)
    {
        SalesTaxRulesService service = SalesTaxTestRules.Service(cc);
        SalesTaxRules file = service.For(cc)!;
        string? option = file.FilingMethods.Single(m => m.Id == methodId).Rates.Select(r => r.Option).FirstOrDefault();
        TaxRegistration reg = SalesTaxSchemesTests.Registration(cc, agencyId, methodId, option ?? string.Empty);
        reg.Frequency = frequency;
        return (SalesTaxSchemesTests.Company(country, null, "EUR", reg), reg, service);
    }

    [Theory(DisplayName = "A small business on its scheme starts every sale on the scheme's no-tax code, and its return owes and claims nothing")]
    [InlineData("BE", "Belgium", "be-spf", "small-business", "small-business")]
    [InlineData("DE", "Germany", "de-fa", "small-business", "small-business")]
    [InlineData("AT", "Austria", "at-fa", "small-business", "small-business")]
    [InlineData("FR", "France", "fr-dgfip", "franchise", "franchise")]
    [InlineData("NL", "Netherlands", "nl-bd", "kor", "kor")]
    [InlineData("PT", "Portugal", "pt-at", "small-business", "small-business")]
    [InlineData("IT", "Italy", "it-ade", "forfettario", "forfettario")]
    [InlineData("LU", "Luxembourg", "lu-aed", "small-business", "franchise")]
    [InlineData("MT", "Malta", "mt-cfr", "small-enterprise", "small-enterprise")]
    [InlineData("GR", "Greece", "gr-aade", "small-business", "small-business")]
    public void SmallBusiness_IsTheCompanyDefault(string cc, string country, string agencyId, string methodId, string codeId)
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = Company(cc, country, agencyId, methodId);
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = country } });
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, service), service);

        TaxChoice goods = chooser.ForSale(new SaleContext(new DateTime(2027, 2, 15), "cus-1", null, false));
        TaxChoice services = chooser.ForSale(new SaleContext(new DateTime(2027, 2, 15), "cus-1", null, true));

        Assert.Equal($"{cc}:{codeId}", goods.CodeId);
        Assert.Equal($"{cc}:{codeId}", services.CodeId);
        Assert.Contains(methodId, service.For(cc)!.Agency(agencyId)!.FilingMethods);

        SalesTaxSchemesTests.Sale(data, service, $"{cc}:{codeId}", 1000m, new DateTime(2027, 2, 15), "EUR");
        SalesTaxSchemesTests.Purchase(data, service, $"{cc}:standard", 500m, new DateTime(2027, 2, 20), "EUR");
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(0m, amounts.Owed);
        Assert.Equal(0m, amounts.Parts.Sum(p => p.ClaimedBack));
    }

    [Theory(DisplayName = "Germany: due the 10th, a weekend moving to Monday (AO § 108(3)), a month later with the extension (UStDV § 46)")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-03-31", false, "2027-04-12")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-03-31", true, "2027-05-10")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-12-31", true, "2028-02-10")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-09-30", false, "2027-10-11")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-09-30", true, "2027-11-10")]
    [InlineData(SalesTaxFrequency.Yearly, "2027-12-31", true, "2028-07-31")]
    public void Germany_DueDates(SalesTaxFrequency frequency, string periodEnd, bool extended, string due)
    {
        (_, TaxRegistration reg, SalesTaxRulesService service) = Company("DE", "Germany", "de-fa", "regular", frequency);
        reg.DueExtended = extended;

        Assert.Equal(DateTime.Parse(due, CultureInfo.InvariantCulture), SalesTaxDueDates.For(reg, DateTime.Parse(periodEnd, CultureInfo.InvariantCulture), service));
    }

    [Fact(DisplayName = "Germany: the special prepayment of 1/11 is taken off the December return (UStDV § 48(4)), only with the extension")]
    public void Germany_SpecialPrepayment()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = Company("DE", "Germany", "de-fa", "regular", SalesTaxFrequency.Monthly);
        reg.DueExtended = true;
        reg.Advances = [new SalesTaxAdvance { Year = 2027, Amount = 1100m }];
        SalesTaxSchemesTests.Sale(data, service, "DE:standard", 10000m, new DateTime(2027, 12, 10), "EUR");
        SalesTaxSchemesTests.Sale(data, service, "DE:standard", 10000m, new DateTime(2027, 11, 10), "EUR");

        // 10,000 x 19% = 1,900, less 1,100 paid in February = 800.
        RegistrationAmounts december = SalesTaxReturns.For(data, reg, December, rules: service);
        Assert.Equal(1100m, december.Advance);
        Assert.Equal(800m, december.Owed);
        Assert.Equal(1900m, SalesTaxReturns.For(data, reg, November, rules: service).Owed);

        reg.DueExtended = false;
        Assert.Equal(1900m, SalesTaxReturns.For(data, reg, December, rules: service).Owed);
    }

    [Fact(DisplayName = "Italy: quarterly payments carry 1% interest (DPR 542/1999 art. 7 c.3); monthly ones do not")]
    public void Italy_QuarterlyInterest()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = Company("IT", "Italy", "it-ade", "regular");
        SalesTaxSchemesTests.Sale(data, service, "IT:standard", 1000m, new DateTime(2027, 2, 15), "EUR");

        // 1,000 x 22% = 220, plus 1% = 2.20.
        RegistrationAmounts quarterly = SalesTaxReturns.For(data, reg, Q1, rules: service);
        Assert.Equal(2.20m, quarterly.Interest);
        Assert.Equal(222.20m, quarterly.Owed);

        reg.Frequency = SalesTaxFrequency.Monthly;
        var february = new SalesTaxPeriods.Period(new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), null);
        RegistrationAmounts monthly = SalesTaxReturns.For(data, reg, february, rules: service);
        Assert.Equal(0m, monthly.Interest);
        Assert.Equal(220m, monthly.Owed);
    }

    [Fact(DisplayName = "Italy: a quarterly credit carries no interest")]
    public void Italy_NoInterestOnACredit()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = Company("IT", "Italy", "it-ade", "regular");
        SalesTaxSchemesTests.Purchase(data, service, "IT:standard", 1000m, new DateTime(2027, 2, 15), "EUR");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q1, rules: service);

        Assert.Equal(0m, amounts.Interest);
        Assert.Equal(-220m, amounts.Owed);
    }

    [Fact(DisplayName = "Italy: the 27 December advance is taken off the fourth quarter, interest then runs on the rest (TU IVA art. 111 c.1)")]
    public void Italy_Advance()
    {
        (CompanyData data, TaxRegistration reg, SalesTaxRulesService service) = Company("IT", "Italy", "it-ade", "regular");
        reg.Advances = [new SalesTaxAdvance { Year = 2027, Amount = 100m }];
        SalesTaxSchemesTests.Sale(data, service, "IT:standard", 1000m, new DateTime(2027, 11, 15), "EUR");

        // 220 less the 100 advance = 120, plus 1% = 1.20.
        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Q4, rules: service);

        Assert.Equal(100m, amounts.Advance);
        Assert.Equal(1.20m, amounts.Interest);
        Assert.Equal(121.20m, amounts.Owed);
    }

    [Fact(DisplayName = "Italy: a payment due on a Sunday moves to Monday (TU versamenti art. 8 c.1)")]
    public void Italy_WeekendDue()
    {
        Assert.Equal(new DateTime(2027, 5, 17),
            SalesTaxDueDates.For(SalesTaxTestRules.Load("IT"), "it-ade", new DateTime(2027, 4, 30), SalesTaxFrequency.Monthly));
    }

    [Fact(DisplayName = "An agency without an extension ignores the registration's extension")]
    public void ExtensionNeedsTheAgencyRule()
    {
        (_, TaxRegistration reg, SalesTaxRulesService service) = Company("IT", "Italy", "it-ade", "regular", SalesTaxFrequency.Monthly);
        reg.DueExtended = true;

        Assert.Equal(0, SalesTaxDueDates.ExtensionMonths(reg, service.For("IT")));
    }
}
