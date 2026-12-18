using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us.Rates;

public class UsPayrollRateValidatorTests
{
    private static void AssertProblem(UsPayrollRateTable table, string mustMention)
    {
        List<string> problems = UsPayrollRateValidator.Validate(table);

        Assert.Contains(problems, p => p.Contains(mustMention, StringComparison.Ordinal));
    }

    [Fact]
    public void AGoodEditionHasNoProblems() =>
        Assert.Empty(UsPayrollRateValidator.Validate(UsRateTestData.Table()));

    [Fact]
    public void ANullEditionIsRefused() =>
        Assert.NotEmpty(UsPayrollRateValidator.Validate(null));

    [Theory]
    [InlineData("2099-01")]
    [InlineData("US-2099-03")]
    [InlineData("US-99-01")]
    public void AnEditionIdMustBeUsYearAndHalf(string id) =>
        AssertProblem(UsRateTestData.Table(id), id);

    [Fact]
    public void TheEditionMustStartBeforeItEnds() =>
        AssertProblem(UsRateTestData.Table(from: "2099-07-01", to: "2099-01-01"), "2099-07-01");

    [Fact]
    public void FederalFiguresMustBePositive()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.SocialSecurity.WageBase = 0;

        AssertProblem(table, "Social Security wage base");
    }

    [Fact]
    public void AStateKeyMustBeTwoLetters()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PAX"] = table.States["PA"];

        AssertProblem(table, "'PAX'");
    }

    [Fact]
    public void AStateEntryMustMatchItsKey()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].State = "OH";

        AssertProblem(table, "'OH'");
    }

    [Fact]
    public void FederalBracketsMustAscend()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.Withholding.Form2020.Standard[UsFilingStatus.MarriedJointly].Add(
            new UsWithholdingBracket { Over = 10000, Rate = 0.2m });

        AssertProblem(table, "10000");
    }

    [Fact]
    public void ADueRuleMustBeKnown()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].Deposits[0].Due.Rule = "whenever";

        AssertProblem(table, "whenever");
    }

    [Fact]
    public void AnUnemploymentDueRuleMustBeKnown()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].Unemployment.Due.Rule = "sometime";

        AssertProblem(table, "sometime");
    }

    [Fact]
    public void AnAreasCollectorMustExist()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.LocalAreas[0].CollectorId = "NOPE";

        AssertProblem(table, "NOPE");
    }

    [Fact]
    public void AZipKeyMustBeFiveDigits()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Zips["1910"] = ["PA-510101"];

        AssertProblem(table, "'1910'");
    }

    [Fact]
    public void AMappedIdMustBeAnArea()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Zips["19104"] = ["PA-999999"];

        AssertProblem(table, "PA-999999");
    }

    [Fact]
    public void AreaIdsMustBeUnique()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.LocalAreas.Add(table.LocalAreas[0]);

        AssertProblem(table, "'PA-510101' appears more than once");
    }
}
