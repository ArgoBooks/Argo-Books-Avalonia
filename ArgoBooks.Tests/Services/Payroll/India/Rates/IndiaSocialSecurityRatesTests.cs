using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India.Rates;

/// <summary>The PF, ESI and Code wages figures in an edition: what the validator refuses and what the built-in 2026-27 edition holds.</summary>
public class IndiaSocialSecurityRatesTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "argo-india-ssrates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cache))
        {
            Directory.Delete(_cache, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void TheTestEditionIsValid()
    {
        Assert.Empty(IndiaPayrollRateValidator.Validate(IndiaRateTestData.Table()));
    }

    [Fact]
    public void AnEditionWithoutPfEsiOrWageFiguresIsRefused()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProvidentFund = new IndiaProvidentFundRates();
        table.Esi = new IndiaEsiRates();
        table.Wages = new IndiaWageRules();

        List<string> problems = IndiaPayrollRateValidator.Validate(table);

        Assert.Contains(problems, p => p.StartsWith("providentFund.employeeRate", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("providentFund.wageCeilings is empty", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("esi.wageCeiling", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("esi.periodStartMonths", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.StartsWith("wages.excludedShareLimit", StringComparison.Ordinal));
    }

    [Fact]
    public void ACeilingThatStartsLateOrOutOfOrderIsRefused()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProvidentFund.WageCeilings =
        [
            new IndiaDatedAmount { From = table.EffectiveFrom.AddDays(10), Amount = 15_000m },
            new IndiaDatedAmount { From = table.EffectiveFrom.AddDays(5), Amount = 25_000m },
        ];

        List<string> problems = IndiaPayrollRateValidator.Validate(table);

        Assert.Contains(problems, p => p.Contains("must start on or before", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("date order", StringComparison.Ordinal));
    }

    [Fact]
    public void APercentWrittenAsAWholeNumberIsRefused()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.ProvidentFund.EmployeeRate = 12m;

        Assert.Contains(IndiaPayrollRateValidator.Validate(table), p => p.StartsWith("providentFund.employeeRate", StringComparison.Ordinal));
    }

    [Fact]
    public void TheBuiltInEditionHoldsThe2026To27Figures()
    {
        IndiaPayrollRateTable table = new IndiaPayrollRateService(new UsCachePlatformService(_cache)).GetForDate(new DateTime(2026, 12, 31))!;

        Assert.Equal(15_000m, table.ProvidentFund.CeilingOn(new DateTime(2026, 9, 16)));
        Assert.Equal(25_000m, table.ProvidentFund.CeilingOn(new DateTime(2026, 9, 17)));
        Assert.Equal(0.0833m, table.ProvidentFund.PensionRate);
        Assert.Equal(500m, table.ProvidentFund.AdminMinimum);
        Assert.Equal(58, table.ProvidentFund.PensionEndAge);
        Assert.Equal(21_000m, table.Esi.WageCeiling);
        Assert.Equal(176m, table.Esi.NoEmployeeShareDailyWage);
        Assert.Equal(new[] { 4, 10 }, table.Esi.PeriodStartMonths);
        Assert.Equal(0.5m, table.Wages.ExcludedShareLimit);
        Assert.Equal(2m, table.Wages.OvertimeMultiplier);
    }

    [Fact]
    public void FiguresNotReadOnAnOfficialPageAreListedForThePayRunToFlag()
    {
        IndiaPayrollRateTable table = IndiaRateTestData.Table();
        table.Esi.Sources = [new IndiaCentralSource { Covers = "ESI low daily wage", Url = "https://esic.gov.in", Checked = false }];
        table.Wages.Sources = [new IndiaCentralSource { Covers = "Half-of-pay rule", Url = "https://labour.gov.in", Checked = true }];

        Assert.Equal(["ESI low daily wage"], IndiaSocialSecurity.Unconfirmed(table).Select(s => s.Covers).ToArray());
    }
}
