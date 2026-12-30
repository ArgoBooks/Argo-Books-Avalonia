using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>UIF on pay less commission and severance, capped at R17,712 for each calendar month.</summary>
public class ZaUifTests
{
    private static readonly DateTime ChristmasEve = new(2026, 12, 24);

    private static ZaUifRates Rates() =>
        (ZaPayrollRateService.Shared.GetForDate(ChristmasEve) ?? throw new Xunit.Sdk.XunitException("No edition covers 2026-12-24.")).Uif;

    [Fact]
    public void NaledisPayIsCappedAtTheMonthlyCeiling()
    {
        ZaUifLine line = ZaUif.ForLine(78_125m, 0m, true, 195m, ChristmasEve, Rates());

        Assert.Equal(new ZaUifLine(17_712.00m, 177.12m, 177.12m), line);
    }

    [Fact]
    public void SiphoPaysOnePercentAndTheBusinessMatchesIt()
    {
        ZaUifLine line = ZaUif.ForLine(5_400m, 0m, true, 173.33m, ChristmasEve, Rates());

        Assert.Equal(54.00m, line.Employee);
        Assert.Equal(54.00m, line.Employer);
    }

    [Fact]
    public void WeeklyPaysInOneMonthShareTheCeiling()
    {
        ZaUifRates rates = Rates();
        decimal[] employee = new[] { 0m, 5_000m, 10_000m, 15_000m }
            .Select(earlier => ZaUif.ForLine(5_000m, earlier, true, 160m, new DateTime(2026, 12, 18), rates).Employee)
            .ToArray();

        Assert.Equal(new[] { 50.00m, 50.00m, 50.00m, 27.12m }, employee);
    }

    [Fact]
    public void CommissionIsLeftOutOfTheBase()
    {
        List<ZaPayItem> items =
        [
            new() { Code = ZaIrp5Codes.Salary, Kind = ZaPayItemKind.Salary, Amount = 20_000m, Taxable = 20_000m },
            new() { Code = ZaIrp5Codes.Commission, Kind = ZaPayItemKind.Commission, Amount = 3_000m, Taxable = 3_000m },
        ];

        Assert.Equal(20_000.00m, ZaUif.Base(items, 23_000m));
    }

    [Fact]
    public void SeveranceIsLeftOutOfTheBase()
    {
        List<ZaPayItem> items =
        [
            new() { Code = ZaIrp5Codes.Salary, Kind = ZaPayItemKind.Salary, Amount = 22_000m, Taxable = 22_000m },
            new() { Code = ZaIrp5Codes.Severance, Kind = ZaPayItemKind.Severance, Amount = 50_000m, Taxable = 50_000m },
        ];

        Assert.Equal(22_000.00m, ZaUif.Base(items, 72_000m));
    }

    [Fact]
    public void SomeoneWhoDoesNotContributePaysNothing()
    {
        Assert.Equal(new ZaUifLine(0m, 0m, 0m), ZaUif.ForLine(5_400m, 0m, false, 173.33m, ChristmasEve, Rates()));
    }

    [Fact]
    public void FewerThanTwentyFourHoursInTheMonthPaysNothing()
    {
        Assert.Equal(new ZaUifLine(0m, 0m, 0m), ZaUif.ForLine(700m, 0m, true, 20m, ChristmasEve, Rates()));
    }

    [Fact]
    public void APayAfterTheCeilingIsReachedPaysNothing()
    {
        Assert.Equal(new ZaUifLine(0m, 0m, 0m), ZaUif.ForLine(5_000m, 17_712m, true, 160m, ChristmasEve, Rates()));
    }
}
