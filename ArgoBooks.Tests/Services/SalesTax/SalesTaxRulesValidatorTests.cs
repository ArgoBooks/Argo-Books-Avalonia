using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.SalesTax;
using ArgoBooks.Core.Services.SalesTax;
using Xunit;

namespace ArgoBooks.Tests.Services.SalesTax;

public class SalesTaxRulesValidatorTests
{
    private static readonly string[] MadeUp = ["ZZ", "ZY", "ZB"];

    [Theory]
    [InlineData("ZZ")]
    [InlineData("ZY")]
    [InlineData("ZB")]
    public void TheFixturesPass(string cc) =>
        Assert.Empty(SalesTaxRulesValidator.Validate(SalesTaxTestRules.Fixture(cc), MadeUp));

    [Fact]
    public void AMadeUpCountry_PassesOnlyWhenAllowed()
    {
        Assert.Contains(SalesTaxRulesValidator.Validate(SalesTaxTestRules.Fixture("ZZ")), p => p.Contains("'ZZ'", StringComparison.Ordinal));
        Assert.Empty(SalesTaxRulesValidator.Validate(SalesTaxTestRules.Fixture("ZZ"), ["ZZ"]));
    }

    [Fact]
    public void NoRules_IsRefused() =>
        Assert.NotEmpty(SalesTaxRulesValidator.Validate(null));

    [Fact]
    public void ANullSection_IsRefusedWithoutThrowing()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Agencies = null!;

        Assert.NotEmpty(SalesTaxRulesValidator.Validate(rules, MadeUp));
    }

    public static TheoryData<string, Action<SalesTaxRules>, string> BrokenRules() => new()
    {
        { "format version too low", r => r.FormatVersion = 0, "0" },
        { "format version too high", r => r.FormatVersion = SalesTaxRules.CurrentFormatVersion + 1, (SalesTaxRules.CurrentFormatVersion + 1).ToString() },
        { "country not capitals", r => r.Country = "zz", "zz" },
        { "country unknown", r => r.Country = "QQ", "QQ" },
        { "currency not three letters", r => r.Currency = "EU", "EU" },
        { "review before check", r => r.ReviewBy = new DateTime(2026, 11, 1), "2026-11-01" },
        { "agency id repeated", r => r.Agencies.Add(new TaxAgencyRule { Id = "zz-tax", Name = "Copy" }), "zz-tax" },
        { "weekend move unknown", r => r.Agencies[0].Weekend = "sideways", "sideways" },
        { "due weekend move unknown", r => r.Agencies[0].Due[0].Weekend = "upwards", "upwards" },
        { "agency id without country", r => { r.Agencies[0].Id = "tax"; r.Parts[0].AgencyId = "tax"; r.Thresholds[0].AgencyId = "tax"; }, "tax" },
        { "part agency missing", r => r.Parts[0].AgencyId = "zz-nope", "zz-nope" },
        { "home region agency missing", r => r.Parts[0].AgencyForHomeRegion = new() { ["N"] = "zz-gone" }, "zz-gone" },
        { "no rates", r => r.Parts[0].Rates.Clear(), "zz-vat" },
        { "rates out of order", r => r.Parts[0].Rates.Reverse(), "2020-01-01" },
        { "percent above 100", r => r.Parts[0].Rates[0].Percent = 101, "101" },
        { "percent below 0", r => r.Parts[0].Rates[0].Percent = -1, "-1" },
        { "part share above 1", r => r.Parts[0].ClaimableShare = 1.5m, "1.5" },
        { "code part share below 0", r => r.Code("meals")!.Parts[0].ClaimableShare = -0.5m, "-0.5" },
        { "code id repeated", r => r.Codes.Add(new TaxCodeRule { Id = "standard", Name = "Copy", Treatment = TaxTreatment.Standard }), "standard" },
        { "code part missing", r => r.Code("standard")!.Parts[0].PartId = "zz-nope", "zz-nope" },
        { "zero-rated code with a rate", r => r.Code("zero")!.Parts.Add(new CodePartRule { PartId = "zz-vat" }), "'zero'" },
        { "exempt code with a rate", r => r.Codes.Add(new TaxCodeRule { Id = "exempt", Name = "Exempt", Treatment = TaxTreatment.Exempt, Parts = [new CodePartRule { PartId = "zz-vat" }] }), "'exempt'" },
        { "product kind unknown", r => r.Code("zero")!.ProductKind = "spaceships", "spaceships" },
        { "purchase kind unknown", r => r.Code("meals")!.PurchaseKind = "yachts", "yachts" },
        { "export code missing", r => r.PlaceOfSupply.ExportCode = "zz-export", "zz-export" },
        { "business services abroad code missing", r => r.PlaceOfSupply.BusinessServicesAbroadCode = "abroad", "abroad" },
        { "imported services code missing", r => r.PlaceOfSupply.ImportedServicesCode = "imported", "imported" },
        { "no due rule for a frequency", r => r.Agencies[0].Frequencies.Add(SalesTaxFrequency.HalfYearly), "HalfYearly" },
        { "due rule unknown", r => r.Agencies[0].Due[0].Rule = "whenever", "whenever" },
        { "due day out of range", r => { r.Agencies[0].Due[0].Rule = DueRule.DayOfMonth; r.Agencies[0].Due[0].Day = 32; }, "32" },
        { "due day missing", r => r.Agencies[0].Due[0].Rule = DueRule.DayOfMonth, "dayOfMonth" },
        { "due exception business type empty", r => r.Agencies[0].Due[0].Exceptions.Add(new DueException { PeriodEndMonth = 12, Months = 4, BusinessTypes = [" "] }), "empty business type" },
        { "due exception filing method missing", r => r.Agencies[0].Due[0].Exceptions.Add(new DueException { PeriodEndMonth = 3, Months = 1, FilingMethods = ["nope"] }), "nope" },
        { "agency filing method missing", r => r.Agencies[0].FilingMethods.Add("annual"), "annual" },
        { "two default filing methods", r => r.FilingMethods[1].IsDefault = true, "flat" },
        { "no default filing method", r => r.FilingMethods[0].IsDefault = false, "ZZ" },
        { "no none code", r => r.Codes.RemoveAll(c => c.Id == "none"), "none" },
        { "none code with a part", r => r.Code("none")!.Parts.Add(new CodePartRule { PartId = "zz-vat" }), "none" },
        { "none code not out of scope", r => r.Code("none")!.Treatment = TaxTreatment.Exempt, "none" },
        { "two default sales codes", r => r.Code("zero")!.IsDefault = true, "zero" },
        { "threshold agency missing", r => r.Thresholds[0].AgencyId = "zz-gone", "zz-gone" },
        { "no sources", r => r.Sources.Clear(), "ZZ" },
        { "bloc section on a real country", r => { r.Country = "DE"; r.Bloc = SalesTaxTestRules.Fixture("ZB").Bloc; }, "'DE'" },
        { "EU without a bloc section", r => r.Country = "EU", "EU's file has no bloc section" },
        { "scheme without rates", r => r.FilingMethods.Single(m => m.Id == "flat").Rates.Clear(), "'flat'" },
        { "scheme percent above 100", r => r.FilingMethods.Single(m => m.Id == "deemed").Rates[0].Percent = 120, "120" },
        { "scheme rate part missing", r => r.FilingMethods.Single(m => m.Id == "flat").Rates[0].PartId = "zz-gone", "zz-gone" },
        { "scheme rate credit limit below 0", r => r.FilingMethods.Single(m => m.Id == "flat").Rates[0].CreditLimit = -5, "-5" },
        { "scheme rate uncapped credit above 100", r => r.FilingMethods.Single(m => m.Id == "flat").Rates[0].UncappedCreditPercent = 150, "150" },
        { "goods place unknown", r => r.PlaceOfSupply.Goods = "seller", "seller" },
        { "services place unknown", r => r.PlaceOfSupply.Services = "nowhere", "nowhere" },
        { "scheme base unknown", r => r.FilingMethods.Single(m => m.Id == "flat").Base = "gross", "gross" },
        { "dominant share at most half", r => r.FilingMethods.Single(m => m.Id == "flat").DominantShare = 40, "40" },
        { "capital minimum below 0", r => { FilingMethodRule flat = r.FilingMethods.Single(m => m.Id == "flat"); flat.ClaimsCapitalPurchases = true; flat.CapitalPurchaseMinimum = -1; }, "-1" },
        { "capital minimum without capital purchases", r => r.FilingMethods.Single(m => m.Id == "flat").CapitalPurchaseMinimum = 2000, "'flat'" },
        { "threshold basis unknown", r => r.Thresholds[0].Basis = "fiscalYear", "fiscalYear" },
        { "foreign goods to consumers unknown", r => r.ForeignSellers = Foreign(goods: "sometimes"), "sometimes" },
        { "foreign services to consumers reverse charge", r => r.ForeignSellers = Foreign(consumers: ForeignSellerRule.ReverseCharge), "reverseCharge" },
        { "foreign services to businesses digital only", r => r.ForeignSellers = Foreign(businesses: ForeignSellerRule.DigitalOnly), "digitalOnly" },
        { "due exception month out of range", r => r.Agencies[0].Due[0].Exceptions.Add(new DueException { PeriodEndMonth = 13, Months = 1 }), "13" },
        { "due exception day out of range", r => r.Agencies[0].Due[0].Exceptions.Add(new DueException { PeriodEndMonth = 12, Months = 1, Day = 40 }), "40" },
        { "within unknown", r => r.Code("standard")!.Within = "elsewhere", "elsewhere" },
        { "two home region defaults", r => { r.Code("standard")!.Within = TaxCodeRule.HomeRegion; r.Code("zero")!.IsDefault = true; r.Code("zero")!.Within = TaxCodeRule.HomeRegion; }, "more than one default sales code" },
        { "territory name in two groups", r => r.PlaceOfSupply.Territories = [["Isle", "Islet"], ["islet"]], "islet" },
        { "outside bloc code missing", r => r.PlaceOfSupply.BusinessServicesOutsideBlocCode = "outside-gone", "outside-gone" },
        { "outside bloc code without a bloc", r => { r.MemberOf = null; r.PlaceOfSupply.BusinessServicesOutsideBlocCode = "reverse-charge-sale"; }, "not a member of a bloc" },
        { "territory with no regions", r => r.PlaceOfSupply.Territories = [[]], "territory with no regions" },
        { "territory name blank", r => r.PlaceOfSupply.Territories = [["Isle", " "]], "empty region name" },
        { "method sales code missing", r => r.FilingMethods.Single(m => m.Id == "flat").DefaultSalesCode = "small-gone", "small-gone" },
        { "supply unknown", r => r.Code("standard")!.Supply = "both", "both" },
        { "two services defaults", r => { r.Code("standard")!.Supply = TaxCodeRule.Services; r.Code("zero")!.IsDefault = true; r.Code("zero")!.Supply = TaxCodeRule.Services; }, "more than one default sales code" },
        { "goods in bloc code missing", r => r.PlaceOfSupply.BusinessGoodsInBlocCode = "eu-gone", "eu-gone" },
        { "goods in bloc code without a bloc", r => { r.MemberOf = null; r.PlaceOfSupply.BusinessGoodsInBlocCode = "zero"; }, "goods to businesses in the bloc" },
        { "cash basis only where cash basis is not allowed", r => r.FilingMethods.Single(m => m.Id == "flat").CashBasisOnly = true, "cash basis only" },
        { "bloc member without a rule for sellers abroad", r => r.ForeignSellers = null, "sellers abroad" },
        { "covered area is the country itself", r => r.PlaceOfSupply.CoveredAreas = [new CoveredArea { Country = r.Country }], "Covered area country" },
        { "covered area country lowercase", r => r.PlaceOfSupply.CoveredAreas = [new CoveredArea { Country = "li" }], "'li'" },
        { "covered area with an empty postal code", r => r.PlaceOfSupply.CoveredAreas = [new CoveredArea { Country = "LI", PostalCodes = [" "] }], "empty postal code" },
        { "number pattern that is not a regular expression", r => r.Agencies[0].NumberPattern = "^(\\d{9}$", "not a valid regular expression" },
        { "number format without the number", r => r.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "VAT number" }], "without {number}" },
        { "number format with an empty business type", r => r.Agencies[0].NumberFormats = [new NumberFormatRule { Format = "{number}", BusinessTypes = [""] }], "empty business type" },
        { "due date moved back", r => r.Agencies[0].DueDateMoves = [new DueDateMove { From = new DateTime(2027, 5, 7), To = new DateTime(2027, 5, 6) }], "2027-05-06" },
        { "surcharge above 100", r => r.Agencies[0].Surcharges = [Surcharge(101m)], "101" },
        { "surcharge without rates", r => r.Agencies[0].Surcharges = [new SurchargeRule { Id = "zz-levy", Name = "Levy" }], "no rates" },
        { "surcharge id repeated", r => r.Agencies[0].Surcharges = [Surcharge(1m), Surcharge(2m)], "repeated" },
        { "surcharge relief share above 1", r => { SurchargeRule s = Surcharge(5m); s.Reliefs.Add(new SurchargeRelief { From = new DateTime(2027, 1, 1), To = new DateTime(2027, 12, 31), Share = 2m }); r.Agencies[0].Surcharges = [s]; }, "relief share" },
        { "surcharge relief for a missing method", r => { SurchargeRule s = Surcharge(5m); s.Reliefs.Add(new SurchargeRelief { From = new DateTime(2027, 1, 1), To = new DateTime(2027, 12, 31), Share = 0.5m, FilingMethods = ["gone"] }); r.Agencies[0].Surcharges = [s]; }, "'gone'" },
        { "due exception with no regions", r => r.Agencies[0].Due[0].Exceptions.Add(new DueException { PeriodEndMonth = 3, Months = 1, Day = 20, Regions = [] }), "empty region" },
        { "monthly payments on day 32", r => r.Agencies[0].Due[0].MonthlyPayments = new MonthlyPaymentRule { Day = 32 }, "day 32" },
        { "monthly payments for a missing method", r => r.Agencies[0].Due[0].MonthlyPayments = new MonthlyPaymentRule { Day = 20, FilingMethods = ["gone"] }, "'gone'" },
        { "turnover levy not a percent of sales", r => r.FilingMethods.Single(m => m.Id == "deemed").Base = FilingMethodRule.Turnover, "levy on turnover" },
    };

    private static SurchargeRule Surcharge(decimal percent) => new()
    {
        Id = "zz-levy", Name = "Levy", Rates = [new SurchargeRate { From = new DateTime(2020, 1, 1), Percent = percent }]
    };

    [Fact]
    public void AHomeAndAnOtherRegionDefault_AreAllowedTogether() =>
        Assert.Empty(SalesTaxRulesValidator.Validate(SalesTaxTestRules.ZedlandWithHomeRegionCodes(), MadeUp));

    [Theory]
    [MemberData(nameof(BrokenRules))]
    public void ABrokenRuleIsNamed(string why, Action<SalesTaxRules> breakIt, string named)
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        breakIt(rules);

        List<string> problems = SalesTaxRulesValidator.Validate(rules, MadeUp);

        Assert.True(problems.Count > 0, why);
        Assert.Contains(problems, p => p.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public void ADefaultSalesCodePerRegion_IsAllowed()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Codes.Add(new TaxCodeRule { Id = "standard-n", Name = "VAT North", Treatment = TaxTreatment.Standard, Region = "N", IsDefault = true, Parts = [new CodePartRule { PartId = "zz-vat" }] });

        Assert.Empty(SalesTaxRulesValidator.Validate(rules, MadeUp));
    }

    [Fact]
    public void ADefaultPurchaseOnlyCode_DoesNotCountAsASecondSalesDefault()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Code("meals")!.IsDefault = true;

        Assert.Empty(SalesTaxRulesValidator.Validate(rules, MadeUp));
    }

    private static ForeignSellerRule Foreign(string goods = ForeignSellerRule.Owed, string consumers = ForeignSellerRule.DigitalOnly, string businesses = ForeignSellerRule.ReverseCharge) =>
        new() { GoodsToConsumers = goods, ServicesToConsumers = consumers, ServicesToBusinesses = businesses };

    [Fact]
    public void ADefaultSalesRateStartingWithinTwoYearsOfTheCheck_Warns()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Parts[0].Rates[0].From = new DateTime(2025, 3, 1);

        string warning = Assert.Single(SalesTaxRulesValidator.Warnings(rules));
        Assert.Contains("'standard'", warning, StringComparison.Ordinal);
        Assert.Contains("'zz-vat'", warning, StringComparison.Ordinal);
        Assert.Contains("2025-03-01", warning, StringComparison.Ordinal);
        Assert.Empty(SalesTaxRulesValidator.Validate(rules, MadeUp));
    }

    [Fact]
    public void ADefaultSalesRateFromTheStartOfTheYearTwoYearsBeforeTheCheck_DoesNotWarn()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Parts[0].Rates[0].From = new DateTime(2024, 1, 1);

        Assert.Empty(SalesTaxRulesValidator.Warnings(rules));
    }

    [Fact]
    public void ANewRateOnACodeThatIsNotTheSalesDefault_DoesNotWarn()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Parts.Add(SalesTaxTestRules.Part("zz-new", "zz-tax", 5));
        rules.Parts[^1].Rates[0].From = new DateTime(2026, 6, 1);
        rules.Codes.Add(new TaxCodeRule { Id = "new", Name = "New", Treatment = TaxTreatment.Reduced, Parts = [new CodePartRule { PartId = "zz-new" }] });
        rules.Codes.Add(new TaxCodeRule { Id = "new-purchase", Name = "New purchase", Treatment = TaxTreatment.Standard, IsDefault = true, ForSales = false, Parts = [new CodePartRule { PartId = "zz-new" }] });

        Assert.Empty(SalesTaxRulesValidator.Warnings(rules));
    }

    public static TheoryData<string> ReadyCountries() => new(SalesTaxTestRules.ReadyCountries());

    [Theory]
    [MemberData(nameof(ReadyCountries))]
    public void EveryCountry_DatesItsDefaultSalesRatesFromBeforeTheCheckWindow(string cc) =>
        Assert.Empty(SalesTaxRulesValidator.Warnings(SalesTaxTestRules.Load(cc)));

    [Fact]
    public void RealEuAndPuertoRicoFiles_PassWithoutExtraCountries()
    {
        SalesTaxRules eu = SalesTaxTestRules.Fixture("ZB");
        eu.Country = "EU";
        SalesTaxRules pr = SalesTaxTestRules.Fixture("ZY");
        pr.Country = "PR";
        pr.MemberOf = null;
        pr.Agencies[0].Id = "pr-tax";
        pr.Parts[0].AgencyId = "pr-tax";

        Assert.Empty(SalesTaxRulesValidator.Validate(eu));
        Assert.Empty(SalesTaxRulesValidator.Validate(pr));
    }

    [Fact]
    public void ABlocWithoutADueRuleForItsFrequency_IsNamed()
    {
        SalesTaxRules bloc = SalesTaxTestRules.Fixture("ZB");
        bloc.Bloc!.OssFrequencies.Add(SalesTaxFrequency.Monthly);

        Assert.Contains(SalesTaxRulesValidator.Validate(bloc, MadeUp), p => p.Contains("Monthly", StringComparison.Ordinal));
    }

    [Fact]
    public void AGoodsDefaultAndAServicesDefaultInOneRegion_AreAllowedTogether()
    {
        SalesTaxRules rules = SalesTaxTestRules.Fixture("ZZ");
        rules.Code("zero")!.IsDefault = true;
        rules.Code("zero")!.Supply = TaxCodeRule.Services;

        Assert.Empty(SalesTaxRulesValidator.Validate(rules, MadeUp));
    }

    [Fact]
    public void ABlocMemberThatIsNotACountryCode_IsNamed()
    {
        SalesTaxRules bloc = SalesTaxTestRules.Fixture("ZB");
        bloc.Bloc!.Members = ["ZZ", "be"];

        Assert.Contains(SalesTaxRulesValidator.Validate(bloc, MadeUp), p => p.Contains("'be'", StringComparison.Ordinal));
    }

    [Fact]
    public void ABlocsForeignSellerRule_IsChecked()
    {
        SalesTaxRules bloc = SalesTaxTestRules.Fixture("ZB");
        bloc.ForeignSellers = Foreign(goods: "sometimes");

        Assert.Contains(SalesTaxRulesValidator.Validate(bloc, MadeUp), p => p.Contains("sometimes", StringComparison.Ordinal));
    }

    [Fact]
    public void AgencyPaymentRules_AreChecked()
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("DE");
        TaxAgencyRule agency = rules.Agencies[0];
        agency.DueExtension!.Months = 0;
        agency.Advance = new AdvanceRule { Name = "Advance", Text = "Paid in December.", Frequencies = [SalesTaxFrequency.HalfYearly] };
        agency.Interest = [new InterestRule { Frequency = SalesTaxFrequency.Quarterly, Percent = 0 }];

        List<string> problems = SalesTaxRulesValidator.Validate(rules);

        Assert.Contains(problems, p => p.Contains("due extension", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("advance", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("interest", StringComparison.Ordinal));
    }

    [Fact]
    public void FieldsAVersionOneAppIgnores_NeedFormatVersionTwo()
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("US");
        rules.FormatVersion = 1;

        string problem = Assert.Single(SalesTaxRulesValidator.Validate(rules));

        Assert.Contains("keepsLocalTax", problem, StringComparison.Ordinal);
        Assert.Contains("priceUnder", problem, StringComparison.Ordinal);
        Assert.Contains("exemptPerItem", problem, StringComparison.Ordinal);
        Assert.Contains("format version 2", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void FieldsAVersionTwoAppIgnores_NeedFormatVersionThree()
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("IN");
        rules.FormatVersion = 2;

        string problem = Assert.Single(SalesTaxRulesValidator.Validate(rules));

        Assert.Contains("documentTitles", problem, StringComparison.Ordinal);
        Assert.Contains("returns", problem, StringComparison.Ordinal);
        Assert.Contains("ewayBill", problem, StringComparison.Ordinal);
        Assert.Contains("format version 3", problem, StringComparison.Ordinal);
    }

    public static TheoryData<string, Action<SalesTaxRules>, string> BrokenIndiaRules() => new()
    {
        { "document kind without a title", r => r.Code("exempt")!.DocumentKind = "receiptVoucher", "receiptVoucher" },
        { "document titles without an invoice title", r => r.Agencies[0].InvoiceTitle = null, "no invoice title" },
        { "return kind unknown", r => r.Agencies[0].Returns![0].Kind = "form", "form" },
        { "return due day 32", r => r.Agencies[0].Returns![0].Due.Day = 32, "32" },
        { "return for a method the agency lacks", r => r.Agencies[0].Returns![0].FilingMethods = ["flat"], "flat" },
        { "return month of period 13", r => r.Agencies[0].Returns!.First(x => x.Id == "iff").MonthsOfPeriod = [13], "outside 1 to 12" },
        { "fixed sum on a return", r => r.Agencies[0].Returns!.First(x => x.Id == "iff").FixedSumPercent = 35, "fixed sum" },
        { "same id, other name", r => r.Agencies[0].Returns![1].Name = "GSTR-1Q", "more than once" },
        { "late fee of 0 a day", r => r.Agencies[0].Returns!.First(x => x.Id == "gstr-1").LateFee![1].PerDay = 0, "late fee" },
        { "late fee with no band for every turnover", r => r.Agencies[0].Returns!.First(x => x.Id == "gstr-1").LateFee!.RemoveAt(3), "late fee" },
        { "interest above 100 percent", r => r.Agencies[0].Returns!.First(x => x.Id == "gstr-3b").InterestPercent = 120, "interest" },
        { "frequency limit for a frequency not offered", r => r.Agencies[0].FrequencyLimits![0].Frequency = SalesTaxFrequency.Yearly, "Yearly" },
        { "undertaking for a missing code", r => r.Agencies[0].ExportUndertaking!.CodeId = "lut", "lut" },
        { "turnover limit for an option without a rate", r => r.FilingMethods.Single(m => m.Id == "composition").TurnoverLimits![0].Options = ["farmer"], "turnover limit" },
        { "e-way bill state twice", r => r.EwayBill!.WithinState.Add(new EwayBillStateLimit { Region = "MH", Limit = 1 }), "listed twice" },
        { "e-way bill limit 0", r => r.EwayBill!.Limit = 0, "e-way bill" },
    };

    [Theory]
    [MemberData(nameof(BrokenIndiaRules))]
    public void BrokenIndiaRules_AreNamed(string _, Action<SalesTaxRules> breakIt, string named)
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("IN");
        breakIt(rules);

        Assert.Contains(SalesTaxRulesValidator.Validate(rules), p => p.Contains(named, StringComparison.Ordinal));
    }

    [Fact]
    public void EveryCountryFile_UsingVersionThreeFields_IsAtVersionThree()
    {
        foreach (SalesTaxRules rules in SalesTaxTestRules.Every().All())
        {
            Assert.True(rules.FormatVersion >= 3 || SalesTaxRulesValidator.VersionThreeFields(rules).Count == 0, rules.Country);
        }
    }

    [Fact]
    public void EveryCountryFile_UsingVersionTwoFields_IsAtVersionTwo()
    {
        foreach (SalesTaxRules rules in SalesTaxTestRules.Every().All())
        {
            Assert.True(rules.FormatVersion >= 2 || SalesTaxRulesValidator.VersionTwoFields(rules).Count == 0, rules.Country);
        }
    }

    [Fact]
    public void AReliefForAnOptionTheAgencyDoesNotOffer_IsNamed()
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("CN");
        rules.Agencies[0].Surcharges![0].Reliefs[0].Options = ["missing"];

        Assert.Contains(SalesTaxRulesValidator.Validate(rules), p => p.Contains("'missing'", StringComparison.Ordinal));
    }

    [Fact]
    public void ThresholdStepsOutOfOrder_AreNamed()
    {
        SalesTaxRules rules = SalesTaxTestRules.Copy("BE");
        rules.Thresholds[0].Steps!.Reverse();

        Assert.Contains(SalesTaxRulesValidator.Validate(rules), p => p.Contains("out of date order", StringComparison.Ordinal));
    }
}
