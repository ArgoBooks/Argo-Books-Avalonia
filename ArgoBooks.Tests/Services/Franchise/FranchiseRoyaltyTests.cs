using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using Xunit;
using static ArgoBooks.Tests.Services.Franchise.FranchiseTestKit;

namespace ArgoBooks.Tests.Services.Franchise;

/// <summary>The monthly statement's figures, against the design's Kestrel Smoothie Bar statements.</summary>
public class FranchiseRoyaltyTests
{
    [Fact]
    public void Kensington_January_GivesTheDesignsStatement()
    {
        var report = Report(Kensington(), January, 48172.70m, 186.40m);

        Assert.Equal(47986.30m, report.GrossSales);
        Assert.Equal(2879.18m, report.Fee(FranchiseFeeKeys.Royalty));
        Assert.Equal(959.73m, report.Fee(FranchiseFeeKeys.AdFund));
        Assert.Equal(150.00m, report.Fee(FranchiseFeeKeys.Technology));
        Assert.Equal(3988.91m, report.FeesBeforeTax);
        Assert.Equal("GST", report.SalesTaxName);
        Assert.Equal(199.45m, report.SalesTax);
        Assert.Equal(4188.36m, report.Total);
        Assert.Equal(new DateTime(2027, 2, 10), report.PaymentDate);
    }

    [Fact]
    public void Kensington_December_GivesTheDesignsStatement()
    {
        var report = Report(Kensington(), December, 43106.70m, 0m);

        Assert.Equal(43106.70m, report.GrossSales);
        Assert.Equal(3598.53m, report.FeesBeforeTax);
        Assert.Equal(179.93m, report.SalesTax);
        Assert.Equal(3778.46m, report.Total);
        Assert.Equal(new DateTime(2027, 1, 10), report.PaymentDate);
    }

    [Fact]
    public void TipsAndGiftCards_AreLeftOutOfGrossSales()
    {
        var report = Report(Kensington(), January, 48172.70m, 186.40m);

        Assert.Equal(48172.70m, report.SalesBeforeRefunds);
        Assert.Contains(report.Sales, s => s.Account == "4080" && !s.Counts);
        Assert.Contains(report.Sales, s => s.Account == "4090" && !s.Counts);
    }

    [Fact]
    public void QueenWest_PaysItsOwnFivePercentRoyalty_WithOntarioHst()
    {
        var report = Report(QueenWest(), January, 52418.60m, 0m);

        var royalty = Assert.Single(report.Fees, f => f.Key == FranchiseFeeKeys.Royalty);
        Assert.Equal(5m, royalty.Rate);
        Assert.Equal(2620.93m, royalty.Amount);
        Assert.Equal(1048.37m, report.Fee(FranchiseFeeKeys.AdFund));
        Assert.Equal(3819.30m, report.FeesBeforeTax);
        Assert.Equal("HST", report.SalesTaxName);
        Assert.Equal(13m, report.SalesTaxRate);
        Assert.Equal(496.51m, report.SalesTax);
        Assert.Equal(4315.81m, report.Total);
    }

    [Fact]
    public void Quebec_ChargesGstAndQst_EachRoundedOnItsOwn()
    {
        var report = Report(Plateau(), January, 20001.25m, 0m);

        Assert.Equal(1750.11m, report.FeesBeforeTax);
        Assert.Equal("GST and QST", report.SalesTaxName);
        Assert.Collection(report.Taxes,
            gst => { Assert.Equal("GST", gst.Name); Assert.Equal(5m, gst.Rate); Assert.Equal(87.51m, gst.Amount); },
            qst => { Assert.Equal("QST", qst.Name); Assert.Equal(9.975m, qst.Rate); Assert.Equal(174.57m, qst.Amount); });
        Assert.Equal(262.08m, report.SalesTax);
    }

    [Fact]
    public void PaymentAndReportDays_AreHeldToTheNextMonthsLastDay()
    {
        var template = Template();
        template.PaymentDay = 31;
        template.ReportDueDay = 30;

        var report = Report(Kensington(), January, 1000m, 0m, template);

        Assert.Equal(new DateTime(2027, 2, 28), report.PaymentDate);
        Assert.Equal(new DateTime(2027, 2, 28), RoyaltyCalculator.ReportDue(template, January));
        Assert.Equal(new DateTime(2027, 1, 30), RoyaltyCalculator.ReportDue(template, December));
    }

    [Fact]
    public void RefundsStayIn_WhenTheAgreementSaysSo()
    {
        var template = Template();
        template.RefundsComeOff = false;

        var report = Report(Kensington(), January, 48172.70m, 186.40m, template);

        Assert.Equal(48172.70m, report.GrossSales);
    }

    [Fact]
    public void AFeeWithoutTax_AddsNoTax()
    {
        var template = Template();
        template.Fees.Single(f => f.Key == FranchiseFeeKeys.Technology).SalesTaxApplies = false;

        var report = Report(Kensington(), January, 48172.70m, 186.40m, template);

        Assert.Equal(191.95m, report.SalesTax);
        Assert.Equal(3988.91m + 191.95m, report.Total);
    }

    [Fact]
    public void HeadOffice_WorksTheFeesOutAgainAtTheAgreementsRates()
    {
        var books = HeadOffice(QueenWest()).Franchise!;
        var claimed = Report(Kensington(), January, 52418.60m, 0m);
        claimed.Location = 101;
        claimed.Province = "ON";

        var figures = HeadOfficeBooks.Recomputed(books, claimed);

        Assert.Equal(3145.12m, claimed.Fee(FranchiseFeeKeys.Royalty));
        Assert.Equal(2620.93m, figures.Fee(FranchiseFeeKeys.Royalty));
        Assert.Equal(4315.81m, figures.Total);
    }
}
