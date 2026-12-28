using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

public class IndiaPayrollRateValidatorTests
{
    [Fact]
    public void AWellFormedEditionPasses() =>
        Assert.Empty(IndiaPayrollRateValidator.Validate(IndiaRateTestData.Table(states: ["MH", "KA"])));

    [Theory]
    [InlineData("IN-2098")]
    [InlineData("US-2098-99")]
    [InlineData("IN-2098-00")]
    public void AnEditionIdThatIsNotOneTaxYearFails(string id)
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.EditionId = id;

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void DatesOutsideAprilToMarchFail()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.EffectiveFrom = new DateTime(2098, 1, 1);

        Assert.Contains(IndiaPayrollRateValidator.Validate(table), p => p.Contains("1 April 2098 to 31 March 2099"));
    }

    [Fact]
    public void ANewerFormatVersionFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.FormatVersion = IndiaPayrollRateTable.CurrentFormatVersion + 1;

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateKeyedByNameFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.States["Maharashtra"] = [new IndiaStateRates { State = "Maharashtra" }];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateFiledUnderAnotherStatesKeyFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.States["MH"] = [new IndiaStateRates { State = "KA" }];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateVersionDatedOutsideTheEditionFails()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.States["MH"] =
        [
            new IndiaStateRates { State = "MH" },
            new IndiaStateRates { State = "MH", EffectiveFrom = new DateTime(2099, 4, 1) },
        ];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void StateVersionsOutOfOrderFail()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.States["MH"] =
        [
            new IndiaStateRates { State = "MH" },
            new IndiaStateRates { State = "MH", EffectiveFrom = new DateTime(2098, 10, 1) },
            new IndiaStateRates { State = "MH", EffectiveFrom = new DateTime(2098, 7, 1) },
        ];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void OnlyTheFirstStateVersionMayLackADate()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.States["MH"] = [new IndiaStateRates { State = "MH" }, new IndiaStateRates { State = "MH" }];

        Assert.NotEmpty(IndiaPayrollRateValidator.Validate(table));
    }
}
