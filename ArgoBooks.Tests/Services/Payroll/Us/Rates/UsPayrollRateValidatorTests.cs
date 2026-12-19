using System.Text.Json;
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

        Assert.Contains(mustMention, string.Join(Environment.NewLine, problems), StringComparison.Ordinal);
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

    [Theory]
    [InlineData(0)]
    [InlineData(UsPayrollRateTable.CurrentFormatVersion + 1)]
    public void AFileLayoutTheAppDoesNotKnowIsRefused(int formatVersion)
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.FormatVersion = formatVersion;

        AssertProblem(table, $"format version {formatVersion}");
    }

    [Fact]
    public void FederalFiguresMustBeForTheEditionsYear()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Federal.Year = 2098;

        AssertProblem(table, "Federal figures are for 2098");
    }

    [Fact]
    public void DeductionLimitsMustBeForTheEditionsYear()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.Deductions.Year = 2098;

        AssertProblem(table, "Deduction limits are for 2098");
    }

    [Fact]
    public void AStateWithNoFormulaToWorkWithholdingOutIsRefused()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].Withholding = default;

        AssertProblem(table, "PA withholding");
    }

    [Fact]
    public void AStateFormulaWithAFieldTheStateDoesNotReadIsRefusedWhenTheToolChecksIt()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].Withholding = JsonDocument.Parse("""{"rate":0.0307,"rat":0.0307}""").RootElement.Clone();

        Assert.Contains("'rat'", string.Join(Environment.NewLine, UsPayrollRateValidator.Validate(table, strict: true)), StringComparison.Ordinal);
    }

    [Fact]
    public void AStateFormulaWithAFieldTheStateDoesNotReadPassesWhenTheAppChecksIt()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].Withholding = JsonDocument.Parse("""{"rate":0.0307,"laterField":1}""").RootElement.Clone();

        Assert.Empty(UsPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AMalformedMapIsAProblemRatherThanAnError()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.ZipMajority["19103"] = null!;

        Assert.NotEmpty(UsPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AStateFigureThatWithholdsANegativeAmountIsRefused()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.States["PA"][0].Withholding = JsonDocument.Parse("""{"rate":-0.0307}""").RootElement.Clone();

        AssertProblem(table, "PA withholding is negative");
    }

    [Fact]
    public void ALaterDatedStateEntryIsTriedOnItsOwnDate()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        UsStateRates later = JsonSerializer.Deserialize<UsStateRates>(JsonSerializer.Serialize(table.States["PA"][0], UsRateJson.Options), UsRateJson.Options)!;
        later.EffectiveFrom = new DateTime(2099, 4, 1);
        later.Withholding = default;
        table.States["PA"].Add(later);

        AssertProblem(table, "PA withholding from 2099-04-01");
    }

    [Fact]
    public void ALocalAreaWhoseTablesAreMissingIsRefused()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.LocalAreas.Add(new UsLocalAreaRates { Id = "NY-NYC", State = "NY", Name = "New York City", CollectorId = "PA-PHILA" });

        AssertProblem(table, "NY-NYC");
    }

    [Fact]
    public void ALocalAreaThatChargesANegativeAmountIsRefused()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.LocalAreas.Add(new UsLocalAreaRates
        {
            Id = "MO-KC",
            State = "MO",
            Name = "Kansas City",
            CollectorId = "PA-PHILA",
            ResidentRate = -0.01m,
            NonresidentRate = -0.01m,
        });

        AssertProblem(table, "MO-KC is negative");
    }

    [Fact]
    public void ARetiredLocalAreaIsNotTried()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.LocalAreas.Add(new UsLocalAreaRates { Id = "NY-NYC", State = "NY", Name = "New York City", CollectorId = "PA-PHILA", Retired = true });

        Assert.Empty(UsPayrollRateValidator.Validate(table));
    }

    [Fact]
    public void AMajorityAreaMustBeOneOfItsZipsAreas()
    {
        UsPayrollRateTable table = UsRateTestData.Table();
        table.LocalAreas.Add(new UsLocalAreaRates { Id = "PA-020101", State = "PA", Name = "Pittsburgh", CollectorId = "PA-PHILA" });
        table.ZipMajority["19103"] = ["PA-020101"];

        AssertProblem(table, "ZIP 19103 says PA-020101 covers most of it");
    }

    [Theory]
    [InlineData("2026-07")]
    [InlineData("2027-01")]
    public void EveryEditionInTheRepoPassesValidation(string fileId) =>
        Assert.Empty(UsPayrollRateValidator.Validate(UsTestEditions.Load(fileId), strict: true));
}
