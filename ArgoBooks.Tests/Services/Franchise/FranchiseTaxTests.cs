using System.Globalization;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using Xunit;
using static ArgoBooks.Tests.Services.Franchise.FranchiseTestKit;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>The template's tax codes as the app's own Canadian codes, the tax on fees in each province, and the GST/HST number.</summary>
public class FranchiseTaxTests
{
    private static decimal Rate(string rate) => decimal.Parse(rate, CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("AB", "5", "CA:gst")]
    [InlineData("ON", "13", "CA:hst-on")]
    [InlineData("QC", "14.975", "CA:gst-qst")]
    [InlineData("AB", "0", "CA:none")]
    public void TemplateRates_BecomeTheAppsCanadianCodes(string province, string rate, string code)
    {
        Assert.Equal(code, FranchiseTax.BuiltInCodeFor(province, Rate(rate), January));
    }

    [Fact]
    public void ARateNoCodeHas_GivesNoCode()
    {
        Assert.Null(FranchiseTax.BuiltInCodeFor("ON", 5m, January));
    }

    [Theory]
    [InlineData("AB", "5")]
    [InlineData("BC", "5")]
    [InlineData("SK", "5")]
    [InlineData("ON", "13")]
    [InlineData("QC", "14.975")]
    public void Fees_PayGstOrHstOnly_NeverProvincialSalesTax(string province, string rate)
    {
        Assert.Equal(Rate(rate), FranchiseTax.FeeRate(province, January));
    }

    [Fact]
    public void TheStatementsTaxOnFees_IsTheInvoicesCode_WhateverTheTemplateSays()
    {
        var template = Template();
        template.TaxCodes.Single(c => c.Key == FranchiseTaxCodes.Fees).Rates["ON"] = 15m;
        var data = HeadOffice(QueenWest());
        data.Franchise!.Template = template;
        var report = Report(QueenWest(), January, 52418.60m, 0m, template);

        HeadOfficeBooks.Receive(data, data.Franchise, report, ReportDelivery.File, new DateTime(2027, 2, 3));

        Assert.Equal(13m, report.SalesTaxRate);
        Assert.Equal(report.SalesTax, Assert.Single(data.Invoices).TaxAmount);
        Assert.Equal(14.975m, RoyaltyCalculator.FeeTaxRate("QC", January));
    }

    [Fact]
    public void Quebec_SplitsIntoGstAndQst()
    {
        Assert.Equal([new FeeTaxPart("GST", 5m), new FeeTaxPart("QST", 9.975m)], FranchiseTax.PartsFor("QC", 14.975m));
        Assert.Equal([new FeeTaxPart("HST", 13m)], FranchiseTax.PartsFor("ON", 13m));
        Assert.Equal([new FeeTaxPart("GST", 5m)], FranchiseTax.PartsFor("AB", 5m));
    }

    [Theory]
    [InlineData("81472 3390 RT0001", true)]
    [InlineData("814723390RT0001", true)]
    [InlineData("814723390rt0001", true)]
    [InlineData("81472 3390 RC0001", false)]
    [InlineData("81472 3390", false)]
    [InlineData("", false)]
    public void GstNumbers_AreNineDigitsRtAndFour(string number, bool valid)
    {
        Assert.Equal(valid, FranchiseTax.IsGstNumber(number));
    }

    [Fact]
    public void GstNumbers_AreSpacedAsTheCraPrintsThem()
    {
        Assert.Equal("81472 3390 RT0001", FranchiseTax.FormatGstNumber("814723390rt0001"));
        Assert.Equal("not a number", FranchiseTax.FormatGstNumber(" not a number "));
    }

    [Theory]
    [InlineData("ON", "ON")]
    [InlineData("ontario", "ON")]
    [InlineData("Québec", "QC")]
    [InlineData("British Columbia", "BC")]
    [InlineData("Texas", null)]
    public void Provinces_AreReadByCodeOrName(string written, string? code)
    {
        Assert.Equal(code, FranchiseTax.CodeOf(written));
    }

    [Fact]
    public void EveryProvinceAndTerritory_IsOffered()
    {
        Assert.Equal(13, FranchiseTax.Provinces.Count);
        Assert.All(FranchiseTax.Provinces, p => Assert.True(FranchiseTax.Names.ContainsKey(p)));
    }
}
