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
    public void AMissingStep1gAmountIsRefused()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.Withholding.Form2020.Step1gOther = 0;

        AssertProblem(table, "Step 1g");
    }

    [Fact]
    public void AMissingFilingStatusTableIsRefused()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.Withholding.Form2020.Step2Checkbox.Remove(UsFilingStatus.HeadOfHousehold);

        AssertProblem(table, "Step 2 HeadOfHousehold brackets are missing");
    }

    [Fact]
    public void ABracketListMustStartAtZero()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.Withholding.Pre2020.Single[0].Over = 500;

        AssertProblem(table, "pre-2020 single brackets must start at 0");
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

    [Fact]
    public void ANullFederalSectionIsReportedNotThrown()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal = null!;

        AssertProblem(table, "Federal figures are missing");
    }

    [Fact]
    public void ANullStateEntryIsReportedNotThrown()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"].Add(null!);

        AssertProblem(table, "'PA' has an empty entry");
    }

    [Fact]
    public void ANullNestedSectionIsReportedNotThrown()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.Withholding = null!;

        Assert.NotEmpty(UsPayrollRateValidator.Validate(table));
    }

    [Theory]
    [InlineData("US-2099-01", "2099-02-01", "2099-06-30")]
    [InlineData("US-2099-01", "2099-01-01", "2099-07-31")]
    [InlineData("US-2099-07", "2099-01-01", "2099-06-30")]
    public void TheDatesMustMatchTheEditionId(string id, string from, string to) =>
        AssertProblem(UsRateTestData.Table(id, 1, from, to), id);
}
