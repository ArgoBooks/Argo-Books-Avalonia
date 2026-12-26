using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

// Every expected value is read from the official pages saved under Sales tax sources\US\NV\ and \NM\.
public class UsNevadaNewMexicoRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("US");

    private static decimal? Percent(string partId, DateTime date) => Rules.Part(partId)!.PercentOn(date);

    private static decimal Tax(string partId, decimal amount, DateTime date) =>
        Math.Round(amount * Percent(partId, date)!.Value / 100m, 2, MidpointRounding.AwayFromZero);

    private static DateTime? Due(string agencyId, SalesTaxFrequency frequency, DateTime periodEnd) =>
        SalesTaxDueDates.For(Rules, agencyId, periodEnd, frequency);

    private static DateTime D(string iso) => DateTime.ParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static TaxChoice Sale(string homeState, string agencyId, string customerState)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United States";
        data.Settings.Company.ProvinceState = homeState;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "reg-1", Country = "US", AgencyId = agencyId, IsHome = true });
        data.Customers.Add(new Customer { Id = "cus-1", Address = new Address { Country = "United States", State = customerState } });
        SalesTaxRulesService rules = SalesTaxTestRules.Service("US");
        var chooser = new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
        return chooser.ForSale(new SaleContext(SaleDate, "cus-1", null, false));
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    // ---- Nevada ----

    [Fact(DisplayName = "NV: Department of Taxation; monthly over $10,000 a month, quarterly under it, annual under $1,500 a year (Sales Tax & Use Tax page)")]
    public void Nevada_Agency()
    {
        TaxAgencyRule agency = Rules.Agency("us-nv")!;

        Assert.Equal("Nevada Department of Taxation", agency.Name);
        Assert.Equal("NV", agency.Region);
        Assert.Equal("USD", agency.Currency);
        Assert.False(agency.Optional);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.Yearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
        Assert.Equal(["regular"], agency.FilingMethods);
    }

    [Fact(DisplayName = "NV: 6.85% minimum statewide rate (2% sales tax, 2.6% school support, 0.5% and 1.75% city-county relief), rate sheets effective 7/1/2009; 200.00 x 6.85% = 13.70")]
    public void Nevada_StateRate()
    {
        TaxCodeRule code = Rules.Code("nv")!;
        TaxPartRule part = Rules.Part("us-nv-state")!;

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("NV", code.Region);
        Assert.Equal(["us-nv-state"], code.Parts.Select(p => p.PartId));
        Assert.Equal("Nevada sales tax", part.Name);
        Assert.Equal("us-nv", part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Null(Percent("us-nv-state", new DateTime(2009, 6, 30)));
        Assert.Equal(6.85m, Percent("us-nv-state", new DateTime(2009, 7, 1)));
        Assert.Equal(6.85m, Percent("us-nv-state", SaleDate));
        Assert.Equal(13.70m, Tax("us-nv-state", 200.00m, SaleDate));
    }

    [Fact(DisplayName = "NV: food for home consumption and prescription medications are exempt (Sales Tax & Use Tax page; R056-18A: NRS 372.284 and 374.289); clothing is taxable (General Information)")]
    public void Nevada_GroceriesAndMedicineExempt_ClothingTaxed()
    {
        TaxCodeRule groceries = Rules.Code("nv-groceries")!;
        TaxCodeRule medicine = Rules.Code("nv-medicine")!;

        Assert.Equal(TaxTreatment.Exempt, groceries.Treatment);
        Assert.Equal("groceries", groceries.ProductKind);
        Assert.Empty(groceries.Parts);
        Assert.Equal(TaxTreatment.Exempt, medicine.Treatment);
        Assert.Equal("medicine", medicine.ProductKind);
        Assert.Empty(medicine.Parts);
        Assert.DoesNotContain(Rules.Codes, c => c.Region == "NV" && c.ProductKind is "clothing" or "childrensClothing");
    }

    // AB 594 press release: from the January 2026 period, returns are due the 20th of the month following the period.
    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-20")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "2027-04-20")]
    [InlineData(SalesTaxFrequency.Yearly, "2027-12-31", "2028-01-20")]
    public void Nevada_DueThe20th(SalesTaxFrequency frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-nv", frequency, D(periodEnd)));
    }

    [Fact(DisplayName = "NV: remote sellers over $100,000 or more than 200 transactions in the previous or current calendar year (Marketplace Facilitator/Seller FAQs)")]
    public void Nevada_Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == "us-nv");

        Assert.Equal("NV", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("$100,000.00", threshold.Text);
        Assert.Contains("200", threshold.Text);
    }

    // ---- New Mexico ----

    [Fact(DisplayName = "NM: Taxation and Revenue Department; monthly unless approved for quarterly or semi-annual; cash-basis or accrual-basis accounting (FYI-105)")]
    public void NewMexico_Agency()
    {
        TaxAgencyRule agency = Rules.Agency("us-nm")!;

        Assert.Equal("New Mexico Taxation and Revenue Department", agency.Name);
        Assert.Equal("NM", agency.Region);
        Assert.Equal("USD", agency.Currency);
        Assert.False(agency.Optional);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly, SalesTaxFrequency.HalfYearly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Monthly, agency.DefaultFrequency);
        Assert.Equal(["regular", "cash-allowed"], agency.FilingMethods);
    }

    [Fact(DisplayName = "NM: gross receipts tax 5% from July 1, 2022 (down from 5.125%) and 4.875% from July 1, 2023 (TRD releases; FYI-105); 200.00 x 4.875% = 9.75")]
    public void NewMexico_StateRate()
    {
        TaxCodeRule code = Rules.Code("nm")!;
        TaxPartRule part = Rules.Part("us-nm-state")!;

        Assert.True(code.IsDefault);
        Assert.Equal(TaxTreatment.Standard, code.Treatment);
        Assert.Equal("NM", code.Region);
        Assert.Equal(["us-nm-state"], code.Parts.Select(p => p.PartId));
        Assert.Equal("New Mexico gross receipts tax", part.Name);
        Assert.Equal("us-nm", part.AgencyId);
        Assert.Equal(0m, part.ClaimableShare);
        Assert.Equal(5m, Percent("us-nm-state", new DateTime(2022, 7, 1)));
        Assert.Equal(5m, Percent("us-nm-state", new DateTime(2023, 6, 30)));
        Assert.Equal(4.875m, Percent("us-nm-state", new DateTime(2023, 7, 1)));
        Assert.Equal(4.875m, Percent("us-nm-state", SaleDate));
        Assert.Equal(9.75m, Tax("us-nm-state", 200.00m, SaleDate));
    }

    [Fact(DisplayName = "NM: food sold by retail food stores is deductible (7-9-92) and prescription drugs are deductible (7-9-73.2) (FYI-105)")]
    public void NewMexico_GroceriesAndMedicineExempt()
    {
        TaxCodeRule groceries = Rules.Code("nm-groceries")!;
        TaxCodeRule medicine = Rules.Code("nm-medicine")!;

        Assert.Equal(TaxTreatment.Exempt, groceries.Treatment);
        Assert.Equal("groceries", groceries.ProductKind);
        Assert.Empty(groceries.Parts);
        Assert.Equal(TaxTreatment.Exempt, medicine.Treatment);
        Assert.Equal("medicine", medicine.ProductKind);
        Assert.Empty(medicine.Parts);
    }

    // FYI-105: taxes are due on the 25th of the month following the end of the reporting period; semi-annual periods end June 30 and December 31.
    [Theory]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "2027-02-25")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "2027-04-25")]
    [InlineData(SalesTaxFrequency.HalfYearly, "2027-06-30", "2027-07-25")]
    [InlineData(SalesTaxFrequency.HalfYearly, "2027-12-31", "2028-01-25")]
    public void NewMexico_DueThe25th(SalesTaxFrequency frequency, string periodEnd, string due)
    {
        Assert.Equal(D(due), Due("us-nm", frequency, D(periodEnd)));
    }

    [Fact(DisplayName = "NM: businesses without a physical presence with at least $100,000 of taxable gross receipts in the previous calendar year (Gross Receipts Tax Overview)")]
    public void NewMexico_Threshold()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds, t => t.AgencyId == "us-nm");

        Assert.Equal("NM", threshold.Region);
        Assert.Equal(100000m, threshold.Amount);
        Assert.Equal("USD", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Contains("$100,000.00", threshold.Text);
        Assert.Contains("previous calendar year", threshold.Text);
    }

    // ---- Both ----

    [Theory]
    [InlineData("Nevada", "us-nv", "US:nv")]
    [InlineData("New Mexico", "us-nm", "US:nm")]
    public void HomeSale_IsOwedToTheStatesOwnAgency(string state, string agencyId, string codeId)
    {
        TaxChoice choice = Sale(state, agencyId, state);

        Assert.Equal(codeId, choice.CodeId);
        Assert.Equal(agencyId, choice.OwedToAgencyId);
        Assert.False(choice.Unregistered);
    }
}
