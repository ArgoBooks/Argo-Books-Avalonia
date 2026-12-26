using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

[Collection("ExchangeRateSingleton")]
public class SalesTaxSurchargesTests
{
    private static readonly SalesTaxRulesService China = SalesTaxTestRules.Service("CN");
    private static readonly SalesTaxRulesService SriLanka = SalesTaxTestRules.Service("LK");

    private static readonly SalesTaxPeriods.Period Feb2027 = new(new DateTime(2027, 2, 1), new DateTime(2027, 2, 28), new DateTime(2027, 3, 15));
    private static readonly SalesTaxPeriods.Period Feb2028 = new(new DateTime(2028, 2, 1), new DateTime(2028, 2, 29), new DateTime(2028, 3, 15));
    private static readonly SalesTaxPeriods.Period Q1 = new(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 20));

    private static TaxRegistration ChinaGeneral(string? surchargeOption = null) => new()
    {
        Id = "cn", Country = "CN", AgencyId = "cn-sta", Frequency = SalesTaxFrequency.Monthly, IsHome = true, FilingMethodId = "regular",
        SurchargeOption = surchargeOption
    };

    // UMCT Law art. 4 (7% in a city), 财综〔2010〕98号 (2% local education) and the 3% education surcharge, all on the VAT paid.
    [Fact]
    public void China_CityBusiness_PaysTwelvePercentOnTheVat()
    {
        TaxRegistration reg = ChinaGeneral();
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        SalesTaxSchemesTests.Sale(data, China, "CN:vat-13", 10000.00m, new DateTime(2027, 2, 15), "CNY");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Feb2027, rules: China);

        Assert.Equal(91.00m, amounts.Surcharges.Single(s => s.Id == "cn-umct").Amount);
        Assert.Equal(39.00m, amounts.Surcharges.Single(s => s.Id == "cn-education").Amount);
        Assert.Equal(26.00m, amounts.Surcharges.Single(s => s.Id == "cn-local-education").Amount);
        Assert.Equal(1456.00m, amounts.Owed);
    }

    // UMCT Law art. 4: 5% in a county seat or town.
    [Fact]
    public void China_CountyBusiness_PaysFivePercentConstructionTax()
    {
        TaxRegistration reg = ChinaGeneral("county");
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        SalesTaxSchemesTests.Sale(data, China, "CN:vat-13", 10000.00m, new DateTime(2027, 2, 15), "CNY");

        Assert.Equal(65.00m, SalesTaxReturns.For(data, reg, Feb2027, rules: China).Surcharges.Single(s => s.Id == "cn-umct").Amount);
    }

    // MOF/STA 2023 No. 12: individual businesses pay half the surcharges to 31 Dec 2027.
    [Fact]
    public void China_SoleProprietor_PaysHalfTheSurcharges()
    {
        TaxRegistration reg = ChinaGeneral();
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        data.Settings.Company.BusinessType = CompanyInfo.SoleProprietorship;
        SalesTaxSchemesTests.Sale(data, China, "CN:vat-13", 10000.00m, new DateTime(2027, 2, 15), "CNY");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Feb2027, rules: China);

        Assert.Equal(45.50m, amounts.Surcharges.Single(s => s.Id == "cn-umct").Amount);
        Assert.Equal(1378.00m, amounts.Owed);
    }

    // MOF/STA 2023 No. 12: small-scale taxpayers pay half to 31 Dec 2027, then the full surcharges.
    [Fact]
    public void China_SmallScale_PaysHalfTo2027_ThenTheFullSurcharges()
    {
        TaxRegistration reg = SalesTaxSchemesTests.Registration("CN", "cn-sta", "small-scale", "general");
        reg.Frequency = SalesTaxFrequency.Monthly;
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        SalesTaxSchemesTests.Sale(data, China, "CN:small-scale", 10000.00m, new DateTime(2027, 2, 15), "CNY");
        SalesTaxSchemesTests.Sale(data, China, "CN:small-scale", 10000.00m, new DateTime(2028, 2, 15), "CNY");

        Assert.Equal(106.00m, SalesTaxReturns.For(data, reg, Feb2027, rules: China).Owed);
        Assert.Equal(336.00m, SalesTaxReturns.For(data, reg, Feb2028, rules: China).Owed);
    }

    [Fact]
    public void China_RefundPeriod_OwesNoSurcharges()
    {
        TaxRegistration reg = ChinaGeneral();
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        SalesTaxSchemesTests.Purchase(data, China, "CN:vat-13", 1000.00m, new DateTime(2027, 2, 15), "CNY");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Feb2027, rules: China);

        Assert.Empty(amounts.Surcharges);
        Assert.Equal(-130.00m, amounts.Owed);
    }

    private static (CompanyData Data, TaxRegistration Vat, TaxRegistration Sscl) SriLankaCompany(string option)
    {
        TaxRegistration vat = new() { Id = "lk", Country = "LK", AgencyId = "lk-ird", Frequency = SalesTaxFrequency.Quarterly, IsHome = true, FilingMethodId = "regular" };
        TaxRegistration sscl = SalesTaxSchemesTests.Registration("LK", "lk-sscl", "sscl", option);
        CompanyData data = SalesTaxSchemesTests.Company("Sri Lanka", null, "LKR", vat, sscl);
        SalesTaxSchemesTests.Sale(data, SriLanka, "LK:standard", 1000000.00m, new DateTime(2027, 2, 15), "LKR");
        return (data, vat, sscl);
    }

    // IRD notice PN/SSCL/2021-01: 2.5% of turnover for a service provider, before VAT.
    [Fact]
    public void SriLanka_Sscl_IsTwoPointFivePercentOfTurnover_AndLeavesTheVatAlone()
    {
        (CompanyData data, TaxRegistration vat, TaxRegistration sscl) = SriLankaCompany("services");

        RegistrationAmounts levy = SalesTaxReturns.For(data, sscl, Q1, rules: SriLanka);
        RegistrationAmounts vatAmounts = SalesTaxReturns.For(data, vat, Q1, rules: SriLanka);

        Assert.Equal(25000.00m, levy.Owed);
        Assert.Equal(25000.00m, levy.Scheme!.Remittance);
        Assert.All(levy.Parts, p => Assert.Equal(0m, p.Collected));
        Assert.Equal(180000.00m, vatAmounts.Owed);
    }

    // IRD notice PN/SSCL/2021-01: a retailer or wholesaler is liable on 50% of turnover, so 1.25% in effect.
    [Fact]
    public void SriLanka_Sscl_TraderPaysOnHalfTheTurnover()
    {
        (CompanyData data, _, TaxRegistration sscl) = SriLankaCompany("trade");

        Assert.Equal(12500.00m, SalesTaxReturns.For(data, sscl, Q1, rules: SriLanka).Owed);
    }

    [Fact]
    public void SriLanka_Sscl_LeavesOutSalesMadeAbroad()
    {
        (CompanyData data, _, TaxRegistration sscl) = SriLankaCompany("services");
        SalesTaxSchemesTests.Sale(data, SriLanka, "LK:none", 400000.00m, new DateTime(2027, 3, 1), "LKR").SupplyPlace = new SupplyPlace { Country = "US" };

        Assert.Equal(25000.00m, SalesTaxReturns.For(data, sscl, Q1, rules: SriLanka).Owed);
    }

    // MOF/STA 2023 No. 12 art. 2: small low-profit enterprises pay half the surcharges to 31 Dec 2027, even as general taxpayers.
    [Fact]
    public void China_SmallLowProfitEnterprise_PaysHalfTheSurcharges()
    {
        TaxRegistration reg = ChinaGeneral();
        reg.Options = ["small-low-profit"];
        CompanyData data = SalesTaxSchemesTests.Company("China", null, "CNY", reg);
        SalesTaxSchemesTests.Sale(data, China, "CN:vat-13", 10000.00m, new DateTime(2027, 2, 15), "CNY");

        RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, Feb2027, rules: China);

        Assert.Equal(45.50m, amounts.Surcharges.Single(s => s.Id == "cn-umct").Amount);
        Assert.Equal(19.50m, amounts.Surcharges.Single(s => s.Id == "cn-education").Amount);
        Assert.Equal(13.00m, amounts.Surcharges.Single(s => s.Id == "cn-local-education").Amount);
        SalesTaxSchemesTests.Sale(data, China, "CN:vat-13", 10000.00m, new DateTime(2028, 2, 15), "CNY");
        Assert.Equal(91.00m, SalesTaxReturns.For(data, reg, Feb2028, rules: China).Surcharges.Single(s => s.Id == "cn-umct").Amount);
    }
}
