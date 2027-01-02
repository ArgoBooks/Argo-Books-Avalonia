using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Tests.Services.EInvoicing;
using Xunit;
using static ArgoBooks.Tests.EInvoicing.Colombia.ColombiaTestKit;

namespace ArgoBooks.Tests.EInvoicing.Colombia;

/// <summary>The bakery's payroll worked out: January's figures from the design, the PILA's rounding, the prima, the cesantías and the pension reform.</summary>
[Collection(EInvoicingStaticsCollection.Name)]
public sealed class CoPayrollTests : IDisposable
{
    private readonly ColombiaScope _scope = new();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void January_GivesTheDesignsFigures()
    {
        var data = Company();
        var run = Payroll(data);
        var lines = run.Lines.Select(l => l.Co!).ToList();
        var andres = run.Lines.Single(l => l.EmployeeId == Andres).Co!;

        Assert.Equal((2_735_556m, 2_201_302m, 88_052m, 88_052m, 2_559_452m), (andres.Earned, andres.Ibc, andres.Health, andres.Pension, andres.Net));
        Assert.Equal(21_634_467m, lines.Sum(l => l.Earned));
        Assert.Equal(20_097_756m, lines.Sum(l => l.Net));
        Assert.Equal(75_769m, lines.Sum(l => l.Withholding));
        Assert.Equal(4_135_465m, lines.Sum(l => l.Provisions));
        Assert.Equal(new DateTime(2027, 2, 9), CoPayrollService.PilaDueDate(Nit, January));
        Assert.Equal(new DateTime(2027, 2, 10), CoPayrollService.NominaDueDate(January));
    }

    [Fact]
    public void Pila_RoundsEachPersonsContributionUpToTheHundred_WithTheEmployerTakingTheRounding()
    {
        var data = Company();
        var andres = Payroll(data).Lines.Single(l => l.EmployeeId == Andres).Co!;

        // Salud 88,052 goes up to 88,100, pensión 16% of 2,201,302 to 352,300, ARL II to 23,000 and the caja to 88,100.
        Assert.Equal((88_100m, 352_300m, 23_000m, 88_100m), (andres.Health + andres.EmployerHealth, andres.Pension + andres.EmployerPension, andres.Arl, andres.Caja));
        Assert.Equal(551_500m, andres.ToPila);
        Assert.Equal(88_052m, andres.Health);
        var parts = CoPayrollService.PilaParts(data, January);
        Assert.All(parts, p => Assert.Equal(0m, p.Total % 100m));
        Assert.Equal(["eps", "afp", "arl", "ccf", "icbf", "sena"], parts.Select(p => p.Subsystem));
        Assert.Equal(4_736_200m, parts.Sum(p => p.Total));
    }

    [Fact]
    public void June_PaysTheHalfYearsPrimaFromWhatEachMonthSetAside()
    {
        var data = Company();
        Payroll(data);
        var inputs = data.Employees.ToDictionary(e => e.Id, _ => new CoPayInputs { Days = 30 });
        var february = CoPayrollService.Build(data, new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), inputs, CoPayrollRates.Y2027);
        CoPayrollService.Approve(data, february, new DateTime(2027, 2, 26));

        var june = CoPayrollService.Build(data, new DateTime(2027, 6, 1), new DateTime(2027, 6, 30), inputs, CoPayrollRates.Y2027);
        var line = june.Lines.Single(l => l.EmployeeId == Andres).Co!;
        var january = data.PayRuns[0].Lines.Single(l => l.EmployeeId == Andres).Co!;

        // January set aside a twelfth of the month's pay with its surcharges, February and June a twelfth of 2,222,000.
        Assert.Equal(january.PrimaProvision + 2 * 185_167m, line.PrimaPaid);
        Assert.Equal(line.Salary + line.TransportAllowance + line.PrimaPaid, line.Earned);
        Assert.Equal(2_201_302m - 141_368m - 132_188m, line.Ibc);
    }

    [Fact]
    public void June_ForSomeoneHiredInMarch_CountsTheMonthsBeforeArgoFromTheirStart()
    {
        var data = Company();
        Payroll(data);
        var andres = data.Employees.Single(e => e.Id == Andres);
        andres.StartDate = new DateTime(2027, 3, 16);
        data.PayRuns.Clear();

        var prima = CoPayrollService.PrimaFor(data, andres, new DateTime(2027, 6, 1), 185_167m);

        // June, April and May whole, and 15 of March's 30 days: close to 2,222,000 × 105 / 360 = 648,083.
        Assert.Equal(185_167m * 3 + 92_584m, prima);
        Assert.Equal(0m, CoPayrollService.Build(data, new DateTime(2027, 5, 1), new DateTime(2027, 5, 31),
            new Dictionary<string, CoPayInputs> { [Andres] = new() }, CoPayrollRates.Y2027).Lines.Single().Co!.PrimaPaid);
    }

    [Fact]
    public void Cesantias_ComeFromBeforeArgoOrFromTheYearsRuns()
    {
        var data = Company();
        var run = Payroll(data);
        var andres = data.Employees.Single(e => e.Id == Andres);

        Assert.Equal((2_000_000m, 360), CoPayrollService.CesantiasFor(data, andres, 2026));
        Assert.Equal((run.Lines.Single(l => l.EmployeeId == Andres).Co!.CesantiasProvision, 30), CoPayrollService.CesantiasFor(data, andres, 2027));
        Assert.Equal(240_000m, CoPayrollCalculator.CesantiasInterest(2_000_000m, 360));
    }

    [Theory]
    [InlineData("5", "2027-03-31", "0.01")]
    [InlineData("5", "2027-04-01", "0.015")]
    [InlineData("8", "2027-04-01", "0.018")]
    [InlineData("12", "2027-04-01", "0.025")]
    [InlineData("20", "2027-04-01", "0.028")]
    [InlineData("21", "2027-04-01", "0.03")]
    [InlineData("3.9", "2027-04-01", "0")]
    public void Solidarity_FollowsLey2381FromTheReformsStart(string wages, string day, string rate)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var ibc = decimal.Parse(wages, culture) * CoPayrollRates.Y2027.MinimumWage;
        Assert.Equal(decimal.Parse(rate, culture), CoPayrollRates.Y2027.SolidarityRate(ibc, DateTime.Parse(day, culture)));
    }

    [Fact]
    public void FromApril_ThePensionOnTheFirst23MinimumWagesGoesToColpensiones()
    {
        var data = Company();
        Payroll(data);
        var inputs = data.Employees.ToDictionary(e => e.Id, _ => new CoPayInputs { Days = 30 });
        var april = CoPayrollService.Build(data, new DateTime(2027, 4, 1), new DateTime(2027, 4, 30), inputs, CoPayrollRates.Y2027);
        CoPayrollService.Approve(data, april, new DateTime(2027, 4, 30));

        var parts = CoPayrollService.PilaParts(data, new DateTime(2027, 4, 1));
        var colpensiones = parts.Single(p => p.Subsystem == "colpensiones");
        var fund = parts.Single(p => p.Subsystem == "afp");
        var lines = april.Lines.Select(l => l.Co!).ToList();

        Assert.Equal(lines.Sum(l => l.Pension + l.Solidarity + l.EmployerPension), colpensiones.Total + fund.Total);
        // Valentina's 6,500,000 is the only IBC above 2.3 minimum wages, so only 16% of her excess and nobody's solidarity stays with the funds.
        var valentina = april.Lines.Single(l => l.EmployeeId == "EMP-CO-01").Co!;
        Assert.Equal(valentina.Pension + valentina.EmployerPension - 709_500m, fund.Total);
    }
}
