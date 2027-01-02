using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za.Rates;

public class ZaPayrollRateValidatorTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-za-validator-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private ZaPayrollRateTable BuiltIn(string editionId) =>
        new ZaPayrollRateService(new UsCachePlatformService(_cache)).GetEmbedded(editionId)
        ?? throw new Xunit.Sdk.XunitException($"No built-in {editionId}.");

    private ZaPayrollRateTable Copy(string editionId = "ZA-2027") => ZaRateFile.Copy(BuiltIn(editionId));

    [Theory]
    [InlineData("ZA-2026")]
    [InlineData("ZA-2027")]
    [InlineData("ZA-2028")]
    public void EachBuiltInEditionHasNoProblems(string editionId)
    {
        Assert.Empty(ZaPayrollRateValidator.Problems(BuiltIn(editionId)));
    }

    [Fact]
    public void AWrongBaseOnThe26PercentBracketIsOneProblemNamingIt()
    {
        ZaPayrollRateTable table = Copy();
        table.IncomeTax.Brackets[1].Base = 44119;

        string problem = Assert.Single(ZaPayrollRateValidator.Problems(table));
        Assert.Contains("245,100", problem);
    }

    [Fact]
    public void AThresholdThatDoesNotMatchTheRebatesIsOneProblem()
    {
        ZaPayrollRateTable table = Copy();
        table.IncomeTax.Thresholds.Under65 = 99100;

        Assert.Single(ZaPayrollRateValidator.Problems(table));
    }

    [Fact]
    public void AnEditionIdWithATwoDigitYearFails()
    {
        ZaPayrollRateTable table = Copy();
        table.EditionId = "ZA-27";

        Assert.Contains(ZaPayrollRateValidator.Problems(table), p => p.Contains("ZA-27"));
    }

    [Fact]
    public void DatesThatAreNotTheTaxYearFail()
    {
        ZaPayrollRateTable table = Copy();
        table.EffectiveTo = new DateTime(2027, 3, 31);

        Assert.Contains(ZaPayrollRateValidator.Problems(table), p => p.Contains("2027-02-28"));
    }

    [Fact]
    public void AGapBetweenEtiBandsFails()
    {
        ZaPayrollRateTable table = Copy();
        table.Eti.Tables[^1].Bands[1].To = 5400;

        Assert.Contains(ZaPayrollRateValidator.Problems(table), p => p.Contains("ETI table from 2025-04-01"));
    }

    [Fact]
    public void ARateAboveOneFails()
    {
        ZaPayrollRateTable table = Copy();
        table.Uif.EmployeeRate = 1.5m;

        Assert.Contains(ZaPayrollRateValidator.Problems(table), p => p.Contains("uif.employeeRate"));
    }

    [Fact]
    public void DatedValuesOutOfOrderFail()
    {
        ZaPayrollRateTable table = Copy();
        table.FringeBenefits.OfficialRates.Reverse();

        Assert.Contains(ZaPayrollRateValidator.Problems(table), p => p.Contains("fringeBenefits.officialRates"));
    }

    [Fact]
    public void HolidaysAndDueDatesLeftFromLastYearFail()
    {
        ZaPayrollRateTable table = Copy("ZA-2028");
        ZaPayrollRateTable lastYear = BuiltIn("ZA-2027");
        table.Holidays = lastYear.Holidays;
        table.Due = lastYear.Due;

        List<string> problems = ZaPayrollRateValidator.Problems(table);

        Assert.Contains(problems, p => p.Contains("2026-12-25") && p.Contains("outside ZA-2028"));
        Assert.Contains(problems, p => p.Contains("due.annualCloses"));
    }

    [Fact]
    public void DroppedListsARemovedHoliday()
    {
        ZaPayrollRateTable held = BuiltIn("ZA-2027");
        ZaPayrollRateTable table = Copy();
        table.Holidays.RemoveAll(h => h.Date == new DateTime(2026, 12, 25));

        Assert.Equal([$"holidays: {held.Holidays.Count} held, {table.Holidays.Count} now"], ZaPayrollRateValidator.Dropped(held, table));
    }

    [Fact]
    public void DroppedListsARemovedBracketAndEtiBand()
    {
        ZaPayrollRateTable held = BuiltIn("ZA-2027");
        ZaPayrollRateTable table = Copy();
        table.IncomeTax.Brackets.RemoveAt(table.IncomeTax.Brackets.Count - 1);
        table.Eti.Tables[^1].Bands.RemoveAt(2);

        Assert.Equal(
            ["income tax brackets: 7 held, 6 now", $"ETI bands: {held.Eti.Tables.Sum(t => t.Bands.Count)} held, {table.Eti.Tables.Sum(t => t.Bands.Count)} now"],
            ZaPayrollRateValidator.Dropped(held, table));
    }

    [Fact]
    public void ABudgetThatMovesEveryBracketDropsNothing()
    {
        ZaPayrollRateTable table = Copy();
        foreach (ZaBracket bracket in table.IncomeTax.Brackets)
        {
            bracket.From = Math.Round(bracket.From * 1.034m);
            bracket.Base = Math.Round(bracket.Base * 1.034m);
        }

        Assert.Empty(ZaPayrollRateValidator.Dropped(BuiltIn("ZA-2027"), table));
    }

    [Fact]
    public void ARevisionThatRedatesAnEtiTableAndCorrectsAHolidaysDateDropsNothing()
    {
        ZaPayrollRateTable table = Copy();
        table.Eti.Tables[^1].From = table.Eti.Tables[^1].From.AddMonths(-1);
        table.Holidays.Single(h => h.Date == new DateTime(2026, 12, 25)).Date = new DateTime(2026, 12, 28);

        Assert.Empty(ZaPayrollRateValidator.Dropped(BuiltIn("ZA-2027"), table));
    }

    [Fact]
    public void NothingIsDroppedBetweenAnEditionAndItsCopy()
    {
        Assert.Empty(ZaPayrollRateValidator.Dropped(BuiltIn("ZA-2027"), Copy()));
    }
}
