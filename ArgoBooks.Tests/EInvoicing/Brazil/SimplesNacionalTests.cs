using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Brazil;
using ArgoBooks.Core.Services.Brazil;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Brazil.BrazilTestKit;

namespace ArgoBooks.Tests.EInvoicing.Brazil;

/// <summary>The DAS estimate: the band from the twelve months, the ISS cap of Anexo III's fifth band, where the ISS goes, and the due date.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class SimplesNacionalTests : IDisposable
{
    private readonly BrazilScope _scope = new();

    public void Dispose() => _scope.Dispose();

    /// <summary>A company in Anexo III with <paramref name="monthly"/> of revenue in each of the twelve months before November 2026.</summary>
    private static CompanyData Books(decimal monthly)
    {
        var data = Company();
        data.Settings.Company.Brazil!.FatorR = false;
        for (var month = new DateTime(2025, 11, 10); month < new DateTime(2026, 11, 1); month = month.AddMonths(1))
            Invoice(data, month.ToString("yyyyMM"), Padaria, month, monthly);
        return data;
    }

    [Fact]
    public void TheEffectiveRate_FollowsTheBandsRateLessItsDeduction()
    {
        var data = Books(20_000m);
        Invoice(data, "9001", Padaria, new DateTime(2026, 11, 5), 20_000m);

        var month = SimplesNacional.For(data, 2026, 11);

        Assert.Equal(240_000m, month.Rbt12);
        Assert.Equal(2, month.Band.Number);
        Assert.Equal((240_000m * 0.112m - 9_360m) / 240_000m, month.EffectiveRate, 12);
        var expected = 20_000m * month.EffectiveRate;
        Assert.InRange(month.Total, expected - 0.05m, expected + 0.05m);
    }

    [Fact]
    public void InTheFifthBand_TheIssStopsAtFivePercent_AndTheFederalTaxesTakeTheRest()
    {
        var data = Books(250_000m);
        Invoice(data, "9001", Padaria, new DateTime(2026, 11, 5), 100_000m);

        var month = SimplesNacional.For(data, 2026, 11);
        var effective = (3_000_000m * 0.21m - 125_640m) / 3_000_000m;
        var excess = effective * 0.335m - 0.05m;

        Assert.Equal(5, month.Band.Number);
        Assert.Equal(0.05m, month.IssRate);
        Assert.Equal(0.05m, month.Taxes.Single(t => t.Tax == "ISS").EffectivePercent);
        Assert.Equal(effective * 0.04m + excess * 0.0602m, month.Taxes.Single(t => t.Tax == "IRPJ").EffectivePercent, 12);
        Assert.Equal(effective * 0.434m + excess * 0.6526m, month.Taxes.Single(t => t.Tax == "CPP").EffectivePercent, 12);
        Assert.Equal(effective, month.Taxes.Sum(t => t.EffectivePercent), 10);
    }

    [Fact]
    public void IssDueToAnotherCity_IsCountedApart_AndWithheldIssIsLeftOut()
    {
        var data = Books(20_000m);
        Invoice(data, "9001", Padaria, new DateTime(2026, 11, 5), 20_000m);
        var fair = Invoice(data, "9002", Agromaquinas, new DateTime(2026, 11, 9), 9_500m, fair: true);
        var stand = Invoice(data, "9003", Agromaquinas, new DateTime(2026, 11, 12), 4_000m);
        stand.Brazil!.IssCityCode = BrazilCities.Campinas;
        Assert.True(fair.Brazil!.IssWithheld);

        var month = SimplesNacional.For(data, 2026, 11);

        Assert.Equal(33_500m, month.Revenue);
        Assert.Equal(9_500m, month.RevenueIssWithheld);
        Assert.Collection(month.IssCities,
            home => Assert.Equal((BrazilCities.SaoPaulo, 20_000m), (home.CityCode, home.Revenue)),
            other => Assert.Equal((BrazilCities.Campinas, 4_000m), (other.CityCode, other.Revenue)));
        Assert.Equal(Math.Round(24_000m * month.IssRate, 2, MidpointRounding.AwayFromZero), month.Taxes.Single(t => t.Tax == "ISS").Amount);
    }

    [Fact]
    public void AReplacedNote_CountsAtItsSubstitutesValue_InTheMonthAndTheTwelveMonths()
    {
        var data = Books(20_000m);
        Substitute(data, Invoice(data, "9001", Padaria, new DateTime(2026, 11, 5), 20_000m), "9002");

        var month = SimplesNacional.For(data, 2026, 11);

        Assert.Equal((20_000m, 1), (month.Revenue, month.Invoices));
        Assert.Equal(240_000m, SimplesNacional.For(data, 2026, 12).Rbt12);
    }

    [Fact]
    public void BeforeTwelveMonthsOfBooks_TheFiguresBeforeArgoSetTheBandAndTheWithholdingRate()
    {
        var data = Company();
        var company = data.Settings.Company.Brazil!;
        company.RevenueBeforeArgo = 500_000m;
        company.PayrollBeforeArgo = 150_000m;
        Invoice(data, "1", Padaria, new DateTime(2027, 4, 5), 40_000m);

        var march = SimplesNacional.For(data, 2027, 3);

        Assert.Equal((500_000m, 150_000m, SimplesAnnex.III, 3), (march.Rbt12, march.Payroll12, march.Annex, march.Band.Number));
        Assert.False(march.MissingBeforeArgo);
        Assert.Equal(3.24m, SimplesNacional.WithholdingRate(data, new DateTime(2027, 4, 14)));
        Assert.Equal(new DateTime(2027, 4, 1), SimplesNacional.FirstEstimable(data));
    }

    [Fact]
    public void WithoutTheFiguresBeforeArgo_AMonthTheBooksDontCoverIsFlagged()
    {
        var data = Company();
        Invoice(data, "1", Padaria, new DateTime(2027, 4, 5), 40_000m);

        Assert.True(SimplesNacional.For(data, 2027, 4).MissingBeforeArgo);
        Assert.Equal(new DateTime(2028, 5, 1), SimplesNacional.FirstEstimable(data));
        Assert.False(SimplesNacional.For(data, 2028, 5).MissingBeforeArgo);
    }

    [Fact]
    public void InTheFirstMonthOfActivity_TheCustomerWithholdsAtTwoPercent()
    {
        var data = Books(20_000m);

        Assert.Equal(2.00m, SimplesNacional.WithholdingRate(data, new DateTime(2025, 11, 20)));
        Assert.NotEqual(2.00m, SimplesNacional.WithholdingRate(data, new DateTime(2026, 11, 20)));
    }

    [Theory]
    [InlineData(2027, 3, "2027-04-20")]
    [InlineData(2027, 1, "2027-02-22")]
    [InlineData(2026, 10, "2026-11-23")]
    public void TheDasIsDueOnThe20th_OrTheNextWorkingDay(int year, int month, string due) =>
        Assert.Equal(DateTime.Parse(due, System.Globalization.CultureInfo.InvariantCulture), SimplesNacional.DueDate(year, month));
}
