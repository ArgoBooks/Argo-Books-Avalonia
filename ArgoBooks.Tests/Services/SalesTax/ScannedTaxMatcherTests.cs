using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

/// <summary>The tax lines printed on a scanned receipt, matched to a code whose parts keep the printed amounts.</summary>
public class ScannedTaxMatcherTests
{
    private static readonly DateTime Date = new(2027, 3, 15);

    private static readonly SalesTaxRulesService Rules = SalesTaxTestRules.Service("CA", "GB");

    private static CompanyData Company(string province)
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Canada";
        data.Settings.Company.ProvinceState = province;
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration
        {
            Id = "REG-1", Country = "CA", AgencyId = "ca-cra", IsHome = true
        });
        return data;
    }

    private static (string? CodeId, List<RecordedTaxPart> Parts) Match(CompanyData data, decimal totalTax, decimal taxable, params ScannedTaxLine[] lines)
    {
        var catalog = new TaxCodeCatalog(data, Rules);
        var choice = new TaxCodeChooser(data, catalog, Rules).ForPurchase(new PurchaseContext(Date, null, null, null, false));
        return ScannedTaxMatcher.Match(lines, catalog.ForPurchases(Date), catalog.Resolve(choice.CodeId, Date), totalTax, taxable, Rules);
    }

    [Fact]
    public void ABritishColumbiaReceiptWithGstAndPst_GetsTheGstPlusPstCode_WithEachPrintedAmount()
    {
        var (codeId, parts) = Match(Company("BC"), 12.00m, 100.00m,
            new ScannedTaxLine("GST", 5.00m, null), new ScannedTaxLine("PST", 7.00m, null));

        Assert.Equal("CA:gst-pst-bc", codeId);
        Assert.Equal(["ca-gst", "ca-pst-bc"], parts.Select(p => p.PartId));
        Assert.Equal([5.00m, 7.00m], parts.Select(p => p.Amount));
        Assert.All(parts, p => Assert.Equal(100.00m, p.Taxable));
    }

    [Fact]
    public void FrenchNamesTpsAndTvq_GetTheGstPlusQstCode_EvenWhenTheCompanyIsElsewhere()
    {
        var (codeId, parts) = Match(Company("ON"), 7.49m, 50.00m,
            new ScannedTaxLine("TPS", 2.50m, null), new ScannedTaxLine("TVQ", 4.99m, null));

        Assert.Equal("CA:gst-qst", codeId);
        Assert.Equal(["ca-gst", "ca-qst"], parts.Select(p => p.PartId));
        Assert.Equal([2.50m, 4.99m], parts.Select(p => p.Amount));
    }

    [Fact]
    public void ASingleLineCalledTaxInOntario_GetsTheChoosersHstCode()
    {
        var (codeId, parts) = Match(Company("ON"), 13.00m, 100.00m, new ScannedTaxLine("TAX", 13.00m, null));

        Assert.Equal("CA:hst-on", codeId);
        var part = Assert.Single(parts);
        Assert.Equal("ca-hst-on", part.PartId);
        Assert.Equal(13.00m, part.Amount);
    }

    [Fact]
    public void APrintedRate_PicksTheProvinceWhoseRateItIs()
    {
        var (codeId, _) = Match(Company("ON"), 11.00m, 100.00m,
            new ScannedTaxLine("GST", 5.00m, 5m), new ScannedTaxLine("PST", 6.00m, 6m));

        Assert.Equal("CA:gst-pst-sk", codeId);
    }

    [Fact]
    public void ATaxChangedInTheReview_ScalesTheMatchedPartsToIt_Exactly()
    {
        var (codeId, parts) = Match(Company("BC"), 12.01m, 100.00m,
            new ScannedTaxLine("GST", 5.00m, null), new ScannedTaxLine("PST", 7.00m, null));

        Assert.Equal("CA:gst-pst-bc", codeId);
        Assert.Equal(12.01m, parts.Sum(p => p.Amount));
    }

    [Fact]
    public void AReceiptMadeIntoAnExpense_KeepsItsTaxAndTotal_AndTakesTheMatchedCode()
    {
        var data = Company("BC");
        data.Suppliers.Add(new Supplier { Id = "SUP-QC", Name = "Montreal Depot", Address = new Address { Country = "Canada", State = "QC" } });
        var expense = new Expense
        {
            Id = "EXP-1", Date = Date, SupplierId = "SUP-QC",
            Amount = 50.00m, TaxAmount = 7.49m, Total = 57.49m
        };

        ScannedTaxMatcher.Apply(data, expense, [new ScannedTaxLine("TPS", 2.50m, 5m), new ScannedTaxLine("TVQ", 4.99m, 9.975m)], Rules);

        Assert.Equal("CA:gst-qst", expense.TaxCodeId);
        Assert.Equal([2.50m, 4.99m], expense.TaxParts.Select(p => p.Amount));
        Assert.Equal(7.49m, expense.TaxAmount);
        Assert.Equal(57.49m, expense.Total);
        Assert.False(expense.PricesIncludeTax);
        Assert.Equal("QC", expense.SupplyPlace?.Region);
    }

    [Fact]
    public void HstPrintedAt15PercentInOntario_GetsA15PercentHstCode_NotTheChoosersOntarioCode()
    {
        var (codeId, parts) = Match(Company("ON"), 15.00m, 100.00m, new ScannedTaxLine("HST", 15.00m, null));

        Assert.NotEqual("CA:hst-on", codeId);
        var part = Assert.Single(parts);
        Assert.StartsWith("ca-hst-", part.PartId);
        Assert.Equal(15m, part.Percent);
        Assert.Equal(15.00m, part.Amount);
    }

    [Fact]
    public void VatPrintedAt20Percent_GetsTheStandardCode_WhenTheChooserGaveTheReducedOne()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "United Kingdom";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "GB", AgencyId = "gb-hmrc", IsHome = true });
        var catalog = new TaxCodeCatalog(data, Rules);

        var (codeId, parts) = ScannedTaxMatcher.Match([new ScannedTaxLine("VAT", 20.00m, null)], catalog.ForPurchases(Date),
            catalog.Resolve("GB:reduced", Date), 20.00m, 100.00m, Rules);

        Assert.Equal("GB:standard", codeId);
        Assert.Equal(20.00m, Assert.Single(parts).Amount);
    }

    [Fact]
    public void AReceiptNoCodeFits_WhenTheChoosersCodeChargesNothing_KeepsItsTaxWithNoCodeOrParts()
    {
        var data = Company("ON");
        var catalog = new TaxCodeCatalog(data, Rules);

        var (codeId, parts) = ScannedTaxMatcher.Match([new ScannedTaxLine("TAX", 2.60m, null)], catalog.ForPurchases(Date),
            catalog.Resolve("CA:zero", Date), 2.60m, 20.00m, Rules);

        Assert.Null(codeId);
        Assert.Empty(parts);

        var expense = new Expense { Id = "EXP-1", Date = Date, Amount = 20.00m, TaxAmount = 2.60m, Total = 22.60m };
        data.Settings.Company.SalesTaxRegistrations.Clear();
        ScannedTaxMatcher.Apply(data, expense, [new ScannedTaxLine("TAX", 2.60m, null)], Rules);

        Assert.Null(expense.TaxCodeId);
        Assert.Empty(expense.TaxParts);
        Assert.Equal(2.60m, expense.TaxAmount);
        Assert.Equal(22.60m, expense.Total);
    }

    // ETA s.169 gives an input tax credit only for GST and HST paid, so US sales tax on a receipt an Ontario business scanned is a cost.
    [Fact]
    public void AReceiptFromASupplierAbroad_KeepsItsPlace_AndItsTaxIsACost()
    {
        var data = Company("ON");
        data.Suppliers.Add(new Supplier { Id = "SUP-NY", Name = "Hudson Supply", Address = new Address { Country = "United States", State = "NY" } });
        var expense = new Expense { Id = "EXP-1", Date = Date, SupplierId = "SUP-NY", Amount = 100.00m, TaxAmount = 8.88m, Total = 108.88m, TotalUSD = 108.88m, TaxAmountUSD = 8.88m };

        ScannedTaxMatcher.Apply(data, expense, [new ScannedTaxLine("Sales Tax", 8.88m, null)], Rules);

        Assert.Null(expense.TaxCodeId);
        Assert.Empty(expense.TaxParts);
        Assert.Equal("US", expense.SupplyPlace?.Country);
        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, Rules);
        Assert.Equal(0m, PurchaseTax.Claimable(expense, rule));
        Assert.Equal(0m, PurchaseTax.ClaimableUSD(expense, rule));
        Assert.Equal(108.88m, PurchaseTax.Cost(expense, rule));
        var period = new SalesTaxPeriods.Period(new DateTime(2027, 1, 1), new DateTime(2027, 3, 31), new DateTime(2027, 4, 30));
        var loose = SalesTaxReturns.TaxWithoutParts(data, data.Settings.Company.SalesTaxRegistrations[0], period,
            SalesTaxReturns.WithoutPartsTaker(data, Rules), (usd, _) => usd, Rules);
        Assert.Equal(0m, loose.ClaimedBack);
    }

    // A business registered to collect New York sales tax still gets no credit for the sales tax it pays there.
    [Fact]
    public void AnUncodedPurchaseInAStateTheBusinessCollectsFor_IsStillACost()
    {
        var data = Company("ON");
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-NY", Country = "US", AgencyId = "us-ny" });
        var expense = new Expense
        {
            Id = "EXP-1", Date = Date, Amount = 100.00m, TaxAmount = 8.88m, Total = 108.88m, TotalUSD = 108.88m, TaxAmountUSD = 8.88m,
            SupplyPlace = new SupplyPlace { Country = "US", Region = "NY" }
        };

        PurchaseTaxRule rule = PurchaseTax.RuleFor(data, Rules);
        Assert.Equal(0m, PurchaseTax.Claimable(expense, rule));
        Assert.Equal(0m, PurchaseTax.ClaimableUSD(expense, rule));
        Assert.Equal(108.88m, PurchaseTax.Cost(expense, rule));
    }

    private static CompanyData Zedland()
    {
        var data = new CompanyData();
        data.Settings.Company.Country = "Zedland";
        data.Settings.Company.SalesTaxRegistrations.Add(new TaxRegistration { Id = "REG-1", Country = "ZZ", AgencyId = "zz-tax", IsHome = true });
        return data;
    }

    [Fact]
    public void ANewScanWithNoTaxLines_AndItsTaxLeftAtZero_WorksTheTaxOutFromInsideItsTotal()
    {
        var data = Zedland();
        var expense = new Expense { Id = "EXP-1", Date = new DateTime(2027, 7, 15), Amount = 121m, Total = 121m };

        ScannedTaxMatcher.Apply(data, expense, [], Rules, newScan: true);

        Assert.Equal("ZZ:standard", expense.TaxCodeId);
        Assert.True(expense.PricesIncludeTax);
        Assert.Equal(21.00m, expense.TaxAmount);
        Assert.Equal(121.00m, expense.Total);
    }

    [Fact]
    public void ANewScanWithNoTaxLines_AndATotalAboveItsAmount_KeepsTheDifferenceAsItsTax()
    {
        var data = Zedland();
        var expense = new Expense { Id = "EXP-1", Date = new DateTime(2027, 7, 15), Amount = 100m, Total = 121m };

        ScannedTaxMatcher.Apply(data, expense, [], Rules, newScan: true);

        Assert.Equal("ZZ:standard", expense.TaxCodeId);
        Assert.False(expense.PricesIncludeTax);
        Assert.Equal(21.00m, expense.TaxAmount);
        Assert.Equal(100m, expense.Amount);
        Assert.Equal(121.00m, expense.Total);
        Assert.Equal(100m, expense.BeforeTax(expense.Amount));
        var part = Assert.Single(expense.TaxParts);
        Assert.Equal(21.00m, part.Amount);
        Assert.Equal(100.00m, part.Taxable);
    }

    [Fact]
    public void ANewScanPrintingATaxOfZero_KeepsItsTaxAtZero()
    {
        var data = Zedland();
        var expense = new Expense { Id = "EXP-1", Date = new DateTime(2027, 7, 15), Amount = 121m, Total = 121m };

        ScannedTaxMatcher.Apply(data, expense, [new ScannedTaxLine("VAT", 0.00m, 0m)], Rules, newScan: true);

        Assert.False(expense.PricesIncludeTax);
        Assert.Equal(0m, expense.TaxAmount);
        Assert.Equal(0m, TaxPartMath.Tax(expense.TaxParts));
        Assert.Equal(121.00m, expense.Total);
    }

    [Fact]
    public void ANewScanPrintingATaxOfZero_GetsTheHomeNoTaxCode_AsAnImportDoes()
    {
        var data = Company("ON");
        var expense = new Expense { Id = "EXP-1", Date = Date, Amount = 100m, Total = 100m };

        ScannedTaxMatcher.Apply(data, expense, [new ScannedTaxLine("HST", 0.00m, null)], Rules, newScan: true);

        Assert.Equal("CA:none", expense.TaxCodeId);
        Assert.Empty(expense.TaxParts);
        Assert.Equal(0m, expense.TaxAmount);
        Assert.Equal(100m, expense.Total);
    }

    [Fact]
    public void ANewScanWithNoTaxLines_InACountryWhosePricesLeaveTaxOut_GetsTheHomeNoTaxCode()
    {
        var data = Company("ON");
        var expense = new Expense { Id = "EXP-1", Date = Date, Amount = 100m, Total = 100m };

        ScannedTaxMatcher.Apply(data, expense, [], Rules, newScan: true);

        Assert.Equal("CA:none", expense.TaxCodeId);
        Assert.Empty(expense.TaxParts);
        Assert.Equal(0m, expense.TaxAmount);
    }
}
