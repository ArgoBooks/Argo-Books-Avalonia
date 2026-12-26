using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax.Countries;

public class FrRulesTests
{
    private static readonly DateTime SaleDate = new(2027, 3, 15);

    private static SalesTaxRules Rules => SalesTaxTestRules.Load("FR");

    private static TaxCodeRule Code(string id) => Rules.Code(id) ?? throw new InvalidOperationException($"FR has no code {id}.");

    private static decimal Percent(string codeId, DateTime? date = null) =>
        Code(codeId).Parts.Sum(p => Rules.Part(p.PartId)!.PercentOn(date ?? SaleDate)!.Value);

    private static decimal Tax(string codeId, decimal amount) =>
        Code(codeId).Parts.Sum(p => Math.Round(amount * Rules.Part(p.PartId)!.PercentOn(SaleDate)!.Value / 100m, 2, MidpointRounding.AwayFromZero));

    private static decimal Share(string codeId)
    {
        CodePartRule part = Assert.Single(Code(codeId).Parts);
        return part.ClaimableShare ?? Rules.Part(part.PartId)!.ClaimableShare;
    }

    private static TaxCodeRule DefaultSalesCode(string? region) =>
        Rules.Codes.Where(c => c.IsDefault && c.ForSales && c.Parts.Count > 0 && (c.Region == region || c.Region == null))
            .OrderBy(c => c.Region == null).First();

    private static TaxCodeRule KindCode(string kind, string? region, bool purchase = false) =>
        Rules.Codes.Where(c => (purchase ? c.PurchaseKind : c.ProductKind) == kind && (purchase ? c.ForPurchases : c.ForSales)
                               && (c.Region == region || c.Region == null))
            .OrderBy(c => c.Region == null).First();

    // BOI-TVA-LIQ-10 § 60 and BOI-TVA-GEO-20-10 § 90-100 give 100 / (100 + rate) cut at the third decimal.
    private static decimal Coefficient(decimal percent) => Math.Truncate(100m / (100m + percent) * 1000m) / 1000m;

    [Fact]
    public void BelongsToTheEu()
    {
        Assert.Equal("EU", Rules.MemberOf);
        Assert.Equal("EUR", Rules.Currency);
    }

    [Fact(DisplayName = "Mainland sale of EUR 100 owes TVA 20.00 to the DGFiP (BOI-TVA-LIQ-20 § 1)")]
    public void StandardSale_Mainland()
    {
        TaxCodeRule code = DefaultSalesCode(null);

        CodePartRule part = Assert.Single(code.Parts);
        Assert.Equal("fr-dgfip", Rules.Part(part.PartId)!.AgencyId);
        Assert.Equal(20.00m, Tax(code.Id, 100.00m));
    }

    [Fact(DisplayName = "Corsica's standard rate is the mainland's 20% (BOI-TVA-LIQ-20 § 1)")]
    public void StandardSale_Corsica()
    {
        Assert.Equal(20.00m, Tax(DefaultSalesCode("Corse").Id, 100.00m));
    }

    [Theory(DisplayName = "Guadeloupe, Martinique and La Reunion charge 8.5% (BOI-TVA-GEO-20-10 § 10)")]
    [InlineData("Guadeloupe")]
    [InlineData("Martinique")]
    [InlineData("La Réunion")]
    public void StandardSale_OverseasDepartments(string region)
    {
        TaxCodeRule code = DefaultSalesCode(region);

        Assert.Equal(region, code.Region);
        Assert.Equal(8.50m, Tax(code.Id, 100.00m));
    }

    [Theory(DisplayName = "TVA does not apply in Guyane and Mayotte (BOI-TVA-GEO-20 § 10)")]
    [InlineData("Guyane")]
    [InlineData("Mayotte")]
    public void StandardSale_GuyaneAndMayotte_NoTva(string region)
    {
        TaxCodeRule code = DefaultSalesCode(region);

        Assert.Equal(region, code.Region);
        Assert.Equal(0.00m, Tax(code.Id, 100.00m));
    }

    [Theory(DisplayName = "Each rate matches its official conversion coefficient (BOI-TVA-LIQ-10 § 60, BOI-TVA-GEO-10 § 10, BOI-TVA-GEO-20-10 § 90-100)")]
    [InlineData("standard", "0.833")]
    [InlineData("intermediate", "0.909")]
    [InlineData("reduced", "0.947")]
    [InlineData("particular", "0.979")]
    [InlineData("corse-groceries", "0.979")]
    [InlineData("corse-fuel", "0.884")]
    [InlineData("gp-standard", "0.921")]
    [InlineData("mq-groceries", "0.979")]
    [InlineData("re-newspapers", "0.989")]
    public void RateMatchesConversionCoefficient(string codeId, string coefficient)
    {
        Assert.Equal(decimal.Parse(coefficient, System.Globalization.CultureInfo.InvariantCulture), Coefficient(Percent(codeId)));
    }

    [Theory(DisplayName = "Mainland reduced and particular rates by product kind (BOI-TVA-LIQ-30-10-10, -30-10-40, -30-10-60, -30-20-10-10, -30-20-10-20, -30-20-60, -LIQ-40-10, -SECT-40-10-10)")]
    [InlineData("groceries", "5.5", "5.50")]
    [InlineData("books", "5.5", "5.50")]
    [InlineData("restaurantMeals", "10", "10.00")]
    [InlineData("accommodation", "10", "10.00")]
    [InlineData("passengerTransport", "10", "10.00")]
    [InlineData("medicine", "10", "10.00")]
    [InlineData("newspapers", "2.1", "2.10")]
    public void ReducedRates_ByKind_Mainland(string kind, string percent, string taxOn100)
    {
        TaxCodeRule code = KindCode(kind, null);

        Assert.Null(code.Region);
        Assert.Equal(TaxTreatment.Reduced, code.Treatment);
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), Percent(code.Id));
        Assert.Equal(decimal.Parse(taxOn100, System.Globalization.CultureInfo.InvariantCulture), Tax(code.Id, 100.00m));
    }

    [Fact(DisplayName = "Reimbursable medicines take the 2.10% particular rate (BOI-TVA-LIQ-40-10)")]
    public void ReimbursableMedicine()
    {
        Assert.Equal(2.1m, Percent("medicine-reimbursable"));
    }

    [Fact(DisplayName = "Menu example: EUR 12.16 of a EUR 16.01 menu at 10%, the rest at 20% (BOI-TVA-LIQ-30-20-10-20 § 90)")]
    public void RestaurantMenu_AlcoholShareAtStandardRate()
    {
        // 12.16 x 10% = 1.216 and (16.01 - 12.16) x 20% = 0.77, by hand.
        Assert.Equal(1.22m, Tax(KindCode("restaurantMeals", null).Id, 12.16m));
        Assert.Equal(0.77m, Tax("standard", 16.01m - 12.16m));
    }

    [Theory(DisplayName = "Corsica's 2.10% on food, books, hotels and passenger transport (BOI-TVA-GEO-10-10 § 60-70)")]
    [InlineData("groceries")]
    [InlineData("books")]
    [InlineData("accommodation")]
    [InlineData("passengerTransport")]
    public void Corsica_ParticularRate(string kind)
    {
        TaxCodeRule code = KindCode(kind, "Corse");

        Assert.Equal("Corse", code.Region);
        Assert.Equal(2.10m, Tax(code.Id, 100.00m));
    }

    [Fact(DisplayName = "Corsica's on-site food sales stay at the mainland 10% (BOI-TVA-GEO-10-10 § 100)")]
    public void Corsica_RestaurantMealsAtMainlandRate()
    {
        Assert.Equal(10.00m, Tax(KindCode("restaurantMeals", "Corse").Id, 100.00m));
    }

    [Theory(DisplayName = "Overseas departments' reduced 2.1% and press 1.05% (BOI-TVA-GEO-20-10 § 10, § 20, § 60)")]
    [InlineData("Guadeloupe", "groceries", "2.10")]
    [InlineData("Martinique", "restaurantMeals", "2.10")]
    [InlineData("La Réunion", "books", "2.10")]
    [InlineData("Guadeloupe", "accommodation", "2.10")]
    [InlineData("Martinique", "passengerTransport", "2.10")]
    [InlineData("La Réunion", "newspapers", "1.05")]
    public void OverseasDepartments_ReducedRates(string region, string kind, string taxOn100)
    {
        TaxCodeRule code = KindCode(kind, region);

        Assert.Equal(region, code.Region);
        Assert.Equal(decimal.Parse(taxOn100, System.Globalization.CultureInfo.InvariantCulture), Tax(code.Id, 100.00m));
    }

    [Theory(DisplayName = "Exempt kinds: banking, insurance, medical care, education (impots.gouv.fr regimes page) and unfurnished lettings (BOI-TVA-CHAMP-30-10-50 § 70)")]
    [InlineData("financialServices")]
    [InlineData("insurance")]
    [InlineData("healthcare")]
    [InlineData("education")]
    [InlineData("residentialRent")]
    public void ExemptKinds(string kind)
    {
        TaxCodeRule code = KindCode(kind, null);

        Assert.Equal(TaxTreatment.Exempt, code.Treatment);
        Assert.Equal(0.00m, Tax(code.Id, 100.00m));
    }

    [Fact(DisplayName = "Exports are exempt with the exemption named on the invoice (BOI-TVA-CHAMP-30-30-10, BOI-TVA-DECLA-30-20-20-10 § 218-222)")]
    public void Export_ZeroWithExemptionNote()
    {
        TaxCodeRule code = Code(Rules.PlaceOfSupply.ExportCode);

        Assert.Equal(TaxTreatment.ZeroRated, code.Treatment);
        Assert.Equal(0.00m, Tax(code.Id, 100.00m));
        Assert.Contains("Exonération de TVA", code.InvoiceNote);
    }

    [Theory(DisplayName = "Purchases with limited claim back (BOI-TVA-DED-30-30-10, -20, -30, -40 § 120, -50)")]
    [InlineData("vehicles", "0")]
    [InlineData("travel", "0")]
    [InlineData("gifts", "0")]
    [InlineData("fuel", "0.8")]
    public void PartlyClaimablePurchases(string kind, string share)
    {
        TaxCodeRule code = KindCode(kind, null, purchase: true);

        Assert.Equal(TaxTreatment.PartlyClaimable, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(decimal.Parse(share, System.Globalization.CultureInfo.InvariantCulture), Share(code.Id));
    }

    [Fact(DisplayName = "Fuel for a car: TVA 20.00 on EUR 100 claims back 80%, 16.00 (BOI-TVA-DED-30-30-40 § 120)")]
    public void Fuel_EightyPercentClaimable()
    {
        TaxCodeRule code = KindCode("fuel", null, purchase: true);

        decimal tax = Tax(code.Id, 100.00m);
        Assert.Equal(20.00m, tax);
        Assert.Equal(16.00m, Math.Round(tax * Share(code.Id), 2, MidpointRounding.AwayFromZero));
    }

    [Fact(DisplayName = "Corsican fuel is taxed at 13% and 80% claimable (BOI-TVA-GEO-10-10 § V, BOI-TVA-DED-30-30-40 § 120)")]
    public void Fuel_Corsica()
    {
        TaxCodeRule code = KindCode("fuel", "Corse", purchase: true);

        Assert.Equal(13.00m, Tax(code.Id, 100.00m));
        Assert.Equal(0.8m, Share(code.Id));
    }

    [Fact(DisplayName = "Business meals at a restaurant are 10% and fully claimable (no exclusion in BOI-TVA-DED-30-30)")]
    public void Meals_FullyClaimable()
    {
        TaxCodeRule code = KindCode("meals", null, purchase: true);

        Assert.Equal(10m, Percent(code.Id));
        Assert.Equal(1m, Share(code.Id));
    }

    [Fact(DisplayName = "Services bought from abroad: the French business owes and claims TVA 200.00 on EUR 1,000 (BOI-TVA-DECLA-10-10-20 § 130)")]
    public void ReverseCharge_ImportedServices()
    {
        TaxCodeRule code = Code(Rules.PlaceOfSupply.ImportedServicesCode!);

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Equal(200.00m, Tax(code.Id, 1000.00m));
        Assert.Equal(1m, Share(code.Id));
    }

    [Theory(DisplayName = "Construction subcontracting in France: the main contractor owes and claims the TVA (BOI-TVA-DECLA-10-10-20 § 530-538, § 538 example, 20% by hand)")]
    // The official example: EUR 40,000 of subcontracted works at 10% gives TVA 4,000.
    [InlineData("reverse-charge-construction-intermediate", "40000", "10", "4000.00")]
    // By hand: the same works at 20% give TVA 8,000.
    [InlineData("reverse-charge-construction", "40000", "20", "8000.00")]
    public void ReverseCharge_ConstructionSubcontracting(string codeId, string amount, string percent, string tax)
    {
        TaxCodeRule code = Code(codeId);

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.False(code.ForSales);
        Assert.Null(code.Region);
        Assert.Contains("construction subcontracting", code.Name);
        Assert.Equal(decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture), Percent(codeId));
        Assert.Equal(decimal.Parse(tax, System.Globalization.CultureInfo.InvariantCulture),
            Tax(codeId, decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(1m, Share(codeId));
    }

    [Fact(DisplayName = "Gas and electricity, waste, emission quotas and telecoms bought in France use the 20% reverse charge (BOI-TVA-DECLA-10-10-20 § 250-520)")]
    public void ReverseCharge_OtherDomesticSectors()
    {
        TaxCodeRule code = Code("reverse-charge-purchase");

        Assert.Equal(TaxTreatment.ReverseCharge, code.Treatment);
        Assert.Null(code.Region);
        Assert.Equal(20m, Percent(code.Id));
    }

    [Fact(DisplayName = "A sale the customer self-accounts for says Autoliquidation (BOI-TVA-DECLA-30-20-20-10 § 227)")]
    public void ReverseCharge_SaleNote()
    {
        TaxCodeRule code = Code(Rules.PlaceOfSupply.BusinessServicesAbroadCode!);

        Assert.False(code.ForPurchases);
        Assert.Equal(0.00m, Tax(code.Id, 100.00m));
        Assert.Equal("Autoliquidation", code.InvoiceNote);
    }

    [Fact(DisplayName = "Franchise en base invoices say TVA non applicable (impots.gouv.fr micro-entrepreneur page)")]
    public void Franchise_InvoiceNote()
    {
        TaxCodeRule code = Code("franchise");

        Assert.Empty(code.Parts);
        Assert.False(code.ForPurchases);
        Assert.StartsWith("TVA non applicable", code.InvoiceNote);
    }

    [Fact(DisplayName = "One franchise threshold warns at EUR 37,500 and names the 85,000, 41,250 and 93,500 limits (BOI-TVA-DECLA-40-10-10 § 140-160)")]
    public void Thresholds()
    {
        ThresholdRule threshold = Assert.Single(Rules.Thresholds);

        Assert.Equal(37500m, threshold.Amount);
        Assert.Equal("fr-dgfip", threshold.AgencyId);
        Assert.Equal("EUR", threshold.Currency);
        Assert.Equal(ThresholdRule.CalendarYear, threshold.Basis);
        Assert.Null(threshold.Region);
        Assert.Contains("37,500", threshold.Text);
        Assert.Contains("85,000", threshold.Text);
        Assert.Contains("41,250", threshold.Text);
        Assert.Contains("93,500", threshold.Text);
    }

    [Theory(DisplayName = "Services franchise worked cases through the unregistered sales list (BOI-TVA-DECLA-40-10-10 § 130 example, § 140, and two by hand)")]
    // The official example: services worth EUR 35,000 in 2025 keep the franchise in 2026.
    [InlineData("35000", true)]
    // By hand: services of EUR 38,000 last year pass EUR 37,500, so the franchise ends on 1 January.
    [InlineData("38000", false)]
    // By hand: a consultant's EUR 40,000 last year also passes EUR 37,500.
    [InlineData("40000", false)]
    public void Franchise_ServicesSeller(string lastYearSales, bool keepsFranchise)
    {
        decimal sales = decimal.Parse(lastYearSales, System.Globalization.CultureInfo.InvariantCulture);
        CompanyData data = UnregisteredParisCompany();
        data.Revenues.Add(new Revenue
        {
            Id = "REV-1", Date = new DateTime(2026, 6, 1), OriginalCurrency = "EUR", Total = sales, TotalUSD = sales,
            TaxCodeId = "FR:franchise", SupplyPlace = new SupplyPlace { Country = "FR", Region = "Île-de-France" }
        });

        UnregisteredPlace place = Assert.Single(UnregisteredSales.ByPlace(data, 2026, SalesTaxTestRules.Service("FR"), new DateTime(2026, 12, 31)));

        Assert.Equal("FR", place.Country);
        Assert.Equal(sales, place.Total);
        Assert.Equal(37500m, place.Threshold);
        Assert.Contains("85,000", place.ThresholdText);
        Assert.Equal(keepsFranchise, place.Total <= place.Threshold);
    }

    [Fact(DisplayName = "One agency files monthly, or quarterly by default, once the simplified regime ends on 1 January 2027 (impots.gouv.fr CA12 page)")]
    public void Agency_Frequencies()
    {
        TaxAgencyRule agency = Assert.Single(Rules.Agencies);

        Assert.Equal("fr-dgfip", agency.Id);
        Assert.Equal("EUR", agency.Currency);
        Assert.Equal([SalesTaxFrequency.Monthly, SalesTaxFrequency.Quarterly], agency.Frequencies);
        Assert.Equal(SalesTaxFrequency.Quarterly, agency.DefaultFrequency);
    }

    [Fact(DisplayName = "No frequency the agency offers gives a yearly 2027 period, since the CA12 yearly return ends with 2026 (impots.gouv.fr CA12 page)")]
    public void Periods2027_AreNotYearly()
    {
        foreach (SalesTaxFrequency frequency in Rules.Agency("fr-dgfip")!.Frequencies)
        {
            SalesTaxPeriods.Period period = SalesTaxPeriods.Containing(new DateTime(2027, 3, 15), frequency);

            Assert.True(period.End < new DateTime(2027, 12, 31), $"{frequency} gives {period.Start:yyyy-MM-dd} to {period.End:yyyy-MM-dd}.");
        }
    }

    [Theory(DisplayName = "CA3 due days: a company by the 19th, a sole trader by the 15th, the earliest days of BOI-TVA-DECLA-20-20-10-10 § 210")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", "Corporation", "2027-02-19")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-01-31", CompanyInfo.SoleProprietorship, "2027-02-15")]
    [InlineData(SalesTaxFrequency.Monthly, "2027-11-30", CompanyInfo.SoleProprietorship, "2027-12-15")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", "Corporation", "2027-04-19")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-03-31", CompanyInfo.SoleProprietorship, "2027-04-15")]
    [InlineData(SalesTaxFrequency.Quarterly, "2027-09-30", null, "2027-10-19")]
    public void DueDates_Ca3(SalesTaxFrequency frequency, string periodEnd, string? businessType, string due)
    {
        Assert.Equal(DateTime.Parse(due, System.Globalization.CultureInfo.InvariantCulture),
            SalesTaxDueDates.For(Rules, "fr-dgfip", DateTime.Parse(periodEnd, System.Globalization.CultureInfo.InvariantCulture), frequency, businessType));
    }

    [Theory(DisplayName = "CA12 due 4 May 2027 for 2026, or within three months of an off-calendar year end (impots.gouv.fr CA12 page)")]
    [InlineData("2026-12-31", "2027-05-04")]
    [InlineData("2026-09-30", "2026-12-31")]
    [InlineData("2026-06-30", "2026-09-30")]
    public void DueDates_Ca12(string yearEnd, string due)
    {
        Assert.Equal(DateTime.Parse(due, System.Globalization.CultureInfo.InvariantCulture),
            SalesTaxDueDates.For(Rules, "fr-dgfip", DateTime.Parse(yearEnd, System.Globalization.CultureInfo.InvariantCulture), SalesTaxFrequency.Yearly));
    }

    [Fact(DisplayName = "20% and 10% apply from 1 January 2014 (BOI-TVA-LIQ-50 of 02/01/2014 § 1)")]
    public void RateStart_DayBeforeAndDayOf()
    {
        TaxPartRule normal = Rules.Part(Code("standard").Parts[0].PartId)!;
        TaxPartRule intermediate = Rules.Part(Code("intermediate").Parts[0].PartId)!;

        Assert.Null(normal.PercentOn(new DateTime(2013, 12, 31)));
        Assert.Equal(20m, normal.PercentOn(new DateTime(2014, 1, 1)));
        Assert.Null(intermediate.PercentOn(new DateTime(2013, 12, 31)));
        Assert.Equal(10m, intermediate.PercentOn(new DateTime(2014, 1, 1)));
    }

    [Fact(DisplayName = "Goods are taxed where they go, services to consumers where the seller is (BOI-TVA-CHAMP-20-50 § 10)")]
    public void PlaceOfSupply_Rules()
    {
        Assert.Equal(PlaceOfSupplyRule.Customer, Rules.PlaceOfSupply.Goods);
        Assert.Equal(PlaceOfSupplyRule.Business, Rules.PlaceOfSupply.Services);
        Assert.NotNull(Rules.ForeignSellers);
        Assert.Equal(ForeignSellerRule.Owed, Rules.ForeignSellers!.GoodsToConsumers);
        Assert.Equal(ForeignSellerRule.DigitalOnly, Rules.ForeignSellers.ServicesToConsumers);
        Assert.Equal(ForeignSellerRule.ReverseCharge, Rules.ForeignSellers.ServicesToBusinesses);
    }

    [Fact(DisplayName = "Home sale in Ile-de-France takes the standard 20% (BOI-TVA-LIQ-20 § 1)")]
    public void Chooser_HomeSale()
    {
        CompanyData data = ParisCompany();
        string customer = AddCustomer(data, "France", "Île-de-France");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("FR:standard", choice.CodeId);
        Assert.Equal("fr-dgfip", choice.OwedToAgencyId);
    }

    [Fact(DisplayName = "Food sent from the mainland to Corsica takes Corsica's 2.10% (BOI-TVA-GEO-10-10 § 10)")]
    public void Chooser_SaleToAnotherRegion()
    {
        CompanyData data = ParisCompany();
        string customer = AddCustomer(data, "France", "Corse");
        data.Products.Add(new Product { Id = "food", TaxKind = "groceries" });

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, "food", false));

        Assert.Equal("FR:corse-groceries", choice.CodeId);
        Assert.Equal("Corse", choice.Place.Region);
    }

    [Fact(DisplayName = "Goods sold to a customer in the United States are an exempt export (BOI-TVA-CHAMP-30-30-10)")]
    public void Chooser_Export()
    {
        CompanyData data = ParisCompany();
        string customer = AddCustomer(data, "United States", "New York");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal("FR:" + Rules.PlaceOfSupply.ExportCode, choice.CodeId);
    }

    [Fact(DisplayName = "Services to a business abroad are taxed where the customer is, so the invoice says Autoliquidation (BOI-TVA-CHAMP-20-50-20 § 10)")]
    public void Chooser_BusinessCustomerAbroad()
    {
        CompanyData data = ParisCompany();
        string customer = AddCustomer(data, "Germany", "Bayern", "DE123456789");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("FR:reverse-charge-sale", choice.CodeId);
    }

    [Fact(DisplayName = "Services to a consumer abroad are taxed where the French seller is (BOI-TVA-CHAMP-20-50-20 § 270)")]
    public void Chooser_ConsumerAbroad()
    {
        CompanyData data = ParisCompany();
        string customer = AddCustomer(data, "Germany", "Bayern");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.Equal("FR:standard", choice.CodeId);
    }

    [Fact(DisplayName = "Services bought from a supplier abroad start on the reverse charge (BOI-TVA-DECLA-10-10-20 § 130)")]
    public void Chooser_ImportedServices()
    {
        CompanyData data = ParisCompany();
        var supplier = new Supplier { Id = "sup-1", Address = new Address { Country = "United States", State = "New York" } };
        data.Suppliers.Add(supplier);

        TaxChoice choice = Chooser(data).ForPurchase(new PurchaseContext(SaleDate, supplier.Id, null, null, true));

        Assert.Equal("FR:reverse-charge-purchase", choice.CodeId);
    }

    [Fact(DisplayName = "Goods are taxed on delivery, so the default method has no cash basis (BOI-TVA-BASE-20-10 § 1)")]
    public void RegularMethod_NoCashBasis()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods, m => m.IsDefault);

        Assert.Equal("regular", method.Id);
        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.CashBasisAllowed);
    }

    [Fact(DisplayName = "Services are taxed when paid, so a services-only method allows cash basis (BOI-TVA-BASE-20-20 § 30)")]
    public void ServicesMethod_CashBasis()
    {
        FilingMethodRule method = Assert.Single(Rules.FilingMethods, m => m.CashBasisAllowed && m.Kind == FilingMethodKind.Regular);

        Assert.Equal(FilingMethodKind.Regular, method.Kind);
        Assert.False(method.IsDefault);
        Assert.Contains("services only", method.Name);
        Assert.Contains(method.Id, Assert.Single(Rules.Agencies).FilingMethods);
    }

    [Fact(DisplayName = "Consumer prices are shown including tax (service-public.gouv.fr F23175)")]
    public void PricesIncludeTax()
    {
        Assert.True(Rules.PricesIncludeTax);
    }

    [Fact]
    public void ChecksAndSources()
    {
        Assert.Equal(new DateTime(2026, 12, 25), Rules.CheckedOn);
        Assert.Equal(new DateTime(2027, 1, 1), Rules.ReviewBy);
        Assert.NotEmpty(Rules.Sources);
    }

    [Fact]
    public void ValidatorPasses()
    {
        Assert.Empty(SalesTaxRulesValidator.Validate(Rules));
    }

    [Theory(DisplayName = "Goods between mainland France and an overseas department are exports, Guadeloupe and Martinique are one territory (BOI-TVA-GEO-20 § 30)")]
    [InlineData("Île-de-France", "Guadeloupe", "FR:export")]
    [InlineData("La Réunion", "Île-de-France", "FR:export")]
    [InlineData("Île-de-France", "Guyane", "FR:export")]
    [InlineData("Guadeloupe", "Martinique", "FR:mq-standard")]
    [InlineData("Guadeloupe", "Guadeloupe", "FR:gp-standard")]
    public void Chooser_GoodsBetweenTerritories(string homeRegion, string customerRegion, string expected)
    {
        CompanyData data = ParisCompany();
        data.Settings.Company.ProvinceState = homeRegion;
        string customer = AddCustomer(data, "France", customerRegion);

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, false));

        Assert.Equal(expected, choice.CodeId);
    }

    [Fact(DisplayName = "Services between mainland France and an overseas department stay at the seller's place (BOI-TVA-CHAMP-20-50 § 10)")]
    public void Chooser_ServicesBetweenTerritories()
    {
        CompanyData data = ParisCompany();
        string customer = AddCustomer(data, "France", "Guadeloupe");

        TaxChoice choice = Chooser(data).ForSale(new SaleContext(SaleDate, customer, null, true));

        Assert.NotEqual("FR:export", choice.CodeId);
    }

    private static CompanyData ParisCompany()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "France";
        data.Settings.Company.ProvinceState = "Île-de-France";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "reg-fr", Country = "FR", AgencyId = "fr-dgfip", IsHome = true
        });
        return data;
    }

    private static CompanyData UnregisteredParisCompany()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "France";
        data.Settings.Company.ProvinceState = "Île-de-France";
        data.Settings.Localization.Currency = "EUR";
        return data;
    }

    private static string AddCustomer(CompanyData data, string country, string state, string? taxNumber = null)
    {
        var customer = new Customer
        {
            Id = "cus-" + (data.Customers.Count + 1),
            Address = new Address { Country = country, State = state },
            TaxNumber = taxNumber
        };
        data.Customers.Add(customer);
        return customer.Id;
    }

    private static TaxCodeChooser Chooser(CompanyData data)
    {
        SalesTaxRulesService rules = SalesTaxTestRules.Service("FR");
        return new TaxCodeChooser(data, new TaxCodeCatalog(data, rules), rules);
    }
}
