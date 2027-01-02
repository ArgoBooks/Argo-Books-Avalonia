using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Spain;
using ArgoBooks.Core.Services.Spain;
using Xunit;

namespace ArgoBooks.Tests.EInvoicing.Spain;

/// <summary>The AEAT returns worked out from the design's two sample businesses, with the design's figures as the expected values.</summary>
public class SpainReturnsTests
{
    private static readonly SpainBooks.English T = new();

    private static SpainReturnForm Build(CompanyData data, SpainModel model, int quarter = 0) =>
        SpainReturns.Build(data, new SpainPeriod(model, 2026, quarter), T);

    private static decimal Box(SpainReturnForm form, string number) =>
        form.Sections.SelectMany(s => s.Lines).SelectMany(l => l.Boxes).First(b => b?.Number == number)!.Value;

    [Fact]
    public void Designer303_FourthQuarter_Is852_60()
    {
        var form = Build(SpainBooks.Designer(), SpainModel.M303, 4);

        Assert.Equal(852.60m, form.Result);
        Assert.Equal((5270m, 1106.70m), (Box(form, "07"), Box(form, "09")));
        Assert.Equal((-40m, -8.40m), (Box(form, "14"), Box(form, "15")));
        Assert.Equal(SpainResultKind.ToPay, form.ResultKind);
    }

    [Fact]
    public void Designer130_FourthQuarter_Is68_24_AfterTheLowIncomeReduction()
    {
        var form = Build(SpainBooks.Designer(), SpainModel.M130, 4);

        Assert.Equal(16260m, Box(form, "01"));
        Assert.Equal(8242.80m, Box(form, "02"));
        Assert.Equal(8017.20m, Box(form, "03"));
        Assert.Equal(1603.44m, Box(form, "04"));
        Assert.Equal(374.70m, Box(form, "05"));
        Assert.Equal(1060.50m, Box(form, "06"));
        Assert.Equal(168.24m, Box(form, "07"));
        Assert.Equal(100m, Box(form, "13"));
        Assert.Equal(68.24m, form.Result);
    }

    [Fact]
    public void Designer_FilesA130EachQuarter_AndNoWithholdingReturns()
    {
        var codes = SpainReturns.For(SpainBooks.Designer(), 2026).Select(p => p.Code + (p.Quarter == 0 ? "" : "-" + p.Quarter));

        Assert.Equal(["303-1", "130-1", "303-2", "130-2", "303-3", "130-3", "303-4", "130-4", "390", "347"], codes);
    }

    [Fact]
    public void Shop303_FourthQuarter_Is1561_40()
    {
        var form = Build(SpainBooks.Shop(), SpainModel.M303, 4);

        Assert.Equal((2760m, 33120m), (Box(form, "07"), Box(form, "04")));
        Assert.Equal(1561.40m, form.Result);
    }

    [Fact]
    public void Shop111And115_FourthQuarter_MatchTheDesign()
    {
        var data = SpainBooks.Shop();

        var professionals = Build(data, SpainModel.M111, 4);
        var rent = Build(data, SpainModel.M115, 4);

        Assert.Equal((2m, 1650m, 247.50m), (Box(professionals, "07"), Box(professionals, "08"), professionals.Result));
        Assert.Equal((5400m, 1026m), (Box(rent, "02"), rent.Result));
    }

    [Fact]
    public void Shop390_IsTheSumOfTheFour303s()
    {
        var data = SpainBooks.Shop();

        var form = Build(data, SpainModel.M390);

        Assert.Equal(110240m, Box(form, "108"));
        Assert.Equal(11714.80m, Box(form, "47"));
        Assert.Equal(8772.70m, Box(form, "64"));
        Assert.Equal(2942.10m, form.Result);
        Assert.Equal(form.Result, Enumerable.Range(1, 4).Sum(q => Build(data, SpainModel.M303, q).Result));
    }

    [Fact]
    public void ShopYearSummaries_MatchTheDesign()
    {
        var data = SpainBooks.Shop();

        Assert.Equal(585m, Build(data, SpainModel.M190).Result);
        var rent = Build(data, SpainModel.M180);
        Assert.Equal(4104m, rent.Result);
        Assert.Equal(21600m, rent.Tables.Single().Rows.Sum(r => r[4].Amount ?? 0m));
        Assert.Equal(5m, Build(data, SpainModel.M347).Result);
    }

    [Theory]
    [InlineData(SpainModel.M111, 4, 2027, 1, 20)]
    [InlineData(SpainModel.M115, 4, 2027, 1, 20)]
    [InlineData(SpainModel.M303, 4, 2027, 2, 1)]
    [InlineData(SpainModel.M130, 4, 2027, 2, 1)]
    [InlineData(SpainModel.M390, 0, 2027, 2, 1)]
    [InlineData(SpainModel.M190, 0, 2027, 2, 1)]
    [InlineData(SpainModel.M180, 0, 2027, 2, 1)]
    [InlineData(SpainModel.M347, 0, 2027, 3, 1)]
    public void DueDates_ForThe2026Year_FollowTheAeatsCalendar(SpainModel model, int quarter, int year, int month, int day) =>
        Assert.Equal(new DateTime(year, month, day), new SpainPeriod(model, 2026, quarter).Due);

    [Fact]
    public void DirectDebit_For303And130_EndsOn27January() =>
        Assert.Equal(new DateTime(2027, 1, 27), new SpainPeriod(SpainModel.M303, 2026, 4).DebitBy);

    [Fact]
    public void Rate130_Is20PercentUntil2026()
    {
        var data = SpainBooks.Designer();

        Assert.Equal(20m, SpainReturns.Rate130(data, 2026, 16260m, new DateTime(2026, 12, 31)));
    }

    [Fact]
    public void Rate130_From2027_Is19PercentUnder250000_InTheReferenceYear()
    {
        var data = SpainBooks.Designer();
        ReferenceYear(data, 2025, 150_000m);

        Assert.Equal(19m, SpainReturns.Rate130(data, 2027, 60_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_LooksAtTheReferenceYear_NotTheCurrentOne()
    {
        var data = SpainBooks.Designer();
        data.Settings.Company.Spain!.ActivityStart = new DateTime(2020, 1, 1);
        ReferenceYear(data, 2025, 260_000m);

        Assert.Equal(20m, SpainReturns.Rate130(data, 2027, 10_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_RaisesAReferenceYearThatStartedLate_ToAFullYear()
    {
        var data = SpainBooks.Designer();
        data.Settings.Company.Spain!.ActivityStart = new DateTime(2025, 7, 1);
        ReferenceYear(data, 2025, 130_000m);

        Assert.Equal(20m, SpainReturns.Rate130(data, 2027, 10_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_IsNineteen_ForAnActivityThatBeganAfterTheReferenceYear()
    {
        var data = SpainBooks.Designer();
        data.Settings.Company.Spain!.ActivityStart = new DateTime(2026, 2, 1);

        Assert.Equal(19m, SpainReturns.Rate130(data, 2027, 400_000m, new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Rate130_WithoutBooksForTheReferenceYear_UsesThisYearsIncomeOverAFullYear()
    {
        var data = SpainBooks.Designer();

        Assert.Equal(19m, SpainReturns.Rate130(data, 2027, 60_000m, new DateTime(2027, 3, 31)));
        Assert.Equal(20m, SpainReturns.Rate130(data, 2027, 70_000m, new DateTime(2027, 3, 31)));
    }

    private static void ReferenceYear(CompanyData data, int year, decimal turnover) =>
        SpainBooks.AddInvoice(data, $"F{year}-0001", "CUS-ES-01", new DateTime(year, 6, 30),
            [new LineItem { Description = "Trabajos del año", Quantity = 1, UnitPrice = turnover, TaxCodeId = "ES:standard" }]);
}
