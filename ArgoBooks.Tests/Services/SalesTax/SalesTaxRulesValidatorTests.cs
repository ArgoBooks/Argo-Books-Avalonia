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
        { "agency filing method missing", r => r.Agencies[0].FilingMethods.Add("annual"), "annual" },
        { "two default filing methods", r => r.FilingMethods[1].IsDefault = true, "flat" },
        { "no default filing method", r => r.FilingMethods[0].IsDefault = false, "ZZ" },
        { "no none code", r => r.Codes.RemoveAll(c => c.Id == "none"), "none" },
        { "none code with a part", r => r.Code("none")!.Parts.Add(new CodePartRule { PartId = "zz-vat" }), "none" },
        { "none code not out of scope", r => r.Code("none")!.Treatment = TaxTreatment.Exempt, "none" },
        { "two default sales codes", r => r.Code("zero")!.IsDefault = true, "zero" },
        { "threshold agency missing", r => r.Thresholds[0].AgencyId = "zz-gone", "zz-gone" },
        { "no sources", r => r.Sources.Clear(), "ZZ" },
    };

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

    [Fact]
    public void ABlocWithoutADueRuleForItsFrequency_IsNamed()
    {
        SalesTaxRules bloc = SalesTaxTestRules.Fixture("ZB");
        bloc.Bloc!.OssFrequencies.Add(SalesTaxFrequency.Monthly);

        Assert.Contains(SalesTaxRulesValidator.Validate(bloc, MadeUp), p => p.Contains("Monthly", StringComparison.Ordinal));
    }
}
