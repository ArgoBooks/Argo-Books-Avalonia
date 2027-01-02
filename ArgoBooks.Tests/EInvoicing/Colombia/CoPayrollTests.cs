using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Co;
using ArgoBooks.Tests.Services.EInvoicing;
using ArgoBooks.ViewModels;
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
        // Exempt under art. 114-1, Andrés's employer pays no health of its own: the 48 only rounds the planilla up, as does 92 on the pension's 264,156.
        Assert.Equal((48m, 48m, 92m), (andres.EmployerHealth, andres.HealthRounding, andres.PensionRounding));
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
    [InlineData(0, 3_294_254)]
    [InlineData(44, 3_420_337)]
    public void Cesantias_AfterARaiseInApril_TakeTheLastSalaryUnlessThePayVaries(int nightHours, int expected)
    {
        var data = Company();
        Payroll(data);
        data.PayRuns.Clear();
        var jhon = data.Employees.Single(e => e.Id == "EMP-CO-02");

        RunTheYear(data, jhon.Id, nightHours, raiseInApril: 3_000_000m);

        // Unchanged since October, a fixed 3,000,000 with the 294,254 transport allowance is the base (CST art. 253); with night work, the year's average is.
        Assert.Equal(((decimal)expected, 360), CoPayrollService.CesantiasFor(data, jhon, 2027));
    }

    [Fact]
    public void Cesantias_ForACompanyStartingInArgoInMarch_StillCoverTheWholeYear()
    {
        var data = Company();
        Payroll(data);
        data.PayRuns.Clear();
        var daniela = data.Employees.Single(e => e.Id == "EMP-CO-04");

        RunTheYear(data, daniela.Id, nightHours: 0, fromMonth: 3);

        // January and February count from her start in 2025, so the year is a month's 1,927,746 and 294,254.
        Assert.Equal((2_222_000m, 360), CoPayrollService.CesantiasFor(data, daniela, 2027));
    }

    [Fact]
    public void Withholding_TakesFortyUvtAYearForEachDependantBeforeTheExemptIncome()
    {
        var rates = CoPayrollRates.Y2027;

        // Valentina's 6,500,000 less 552,500 of salud and pensión.
        Assert.Equal(75_769m, CoPayrollCalculator.Withholding(6_500_000m, 552_500m, rates).Amount);
        Assert.Equal(50_716m, CoPayrollCalculator.Withholding(6_500_000m, 552_500m, rates, dependants: 2).Amount);
        Assert.Equal(CoPayrollCalculator.Withholding(6_500_000m, 552_500m, rates, 4), CoPayrollCalculator.Withholding(6_500_000m, 552_500m, rates, 6));

        var data = Company();
        Payroll(data);
        data.Employees.Single(e => e.Id == "EMP-CO-01").Co!.Dependants = 2;
        var line = CoPayrollService.Build(data, January, PayDay, new Dictionary<string, CoPayInputs> { ["EMP-CO-01"] = new() }, rates).Lines.Single().Co!;
        Assert.Equal(50_716m, line.Withholding);
    }

    [Fact]
    public void Approve_PostsTheWagesAndRefusesASecondRunUntilTheFirstIsVoided()
    {
        var data = Company();
        var run = Payroll(data);
        var wages = data.Expenses.Where(e => e.Description.StartsWith("Wages - ", StringComparison.Ordinal)).ToList();

        Assert.Equal("PR-0001", run.Id);
        Assert.Equal((run.Lines.Count, run.Lines.Sum(l => l.Co!.Net)), (wages.Count, wages.Sum(e => e.Total)));

        var inputs = data.Employees.ToDictionary(e => e.Id, _ => new CoPayInputs());
        var again = CoPayrollService.Build(data, January, PayDay, inputs, CoPayrollRates.Y2027);
        Assert.Null(CoPayrollService.Approve(data, again, PayDay));
        Assert.DoesNotContain(again, data.PayRuns);

        new PayrollService().Void(data, run);
        Assert.NotNull(CoPayrollService.Approve(data, again, PayDay));
        Assert.Equal(("PR-0003", again), (again.Id, CoPayrollService.StandingRun(data, January)));
        Assert.Equal(again.Lines.Count, CoPayrollService.LinesFor(data, January).Count);
    }

    [Fact]
    public void TheRunWindow_PostsTheWagesWithUndo_AndStopsAMonthAlreadyRunOrWithoutItsRates()
    {
        var data = Company();
        Payroll(data);
        var expenses = data.Expenses.Count;
        WithCompany(data, () =>
        {
            var window = new CoPayRunModalViewModel { AsOf = new DateTime(2027, 1, 31) };
            window.Open();
            Assert.False(window.CanGoOn);
            Assert.Contains("PR-0001", window.BlockNote);

            window.MonthIndex = 2;
            Assert.True(window.CanGoOn);
            for (var step = 0; step < 3; step++)
                window.NextCommand.Execute(null);
            var february = new DateTime(2027, 2, 1);
            Assert.NotNull(CoPayrollService.StandingRun(data, february));
            Assert.Equal(expenses + 6, data.Expenses.Count);

            App.UndoRedoManager.Undo();
            Assert.Null(CoPayrollService.StandingRun(data, february));
            Assert.Equal(expenses, data.Expenses.Count);

            var nextYear = new CoPayRunModalViewModel { AsOf = new DateTime(2028, 1, 10) };
            nextYear.Open();
            Assert.False(nextYear.CanGoOn);
            Assert.Contains("2028", nextYear.BlockNote);
            nextYear.MonthIndex = 0;
            Assert.True(nextYear.CanGoOn);
        });
    }

    [Fact]
    public void RecordingTheDepositTwice_KeepsOneEntryForTheYearAtTheCesantiasOwed()
    {
        var data = Company();
        Payroll(data);
        WithCompany(data, () =>
        {
            var window = new CoPrestacionesModalViewModel { AsOf = new DateTime(2027, 2, 10) };
            window.Open();
            window.RecordDepositCommand.Execute(null);
            window.RecordDepositCommand.Execute(null);

            var deposit = Assert.Single(data.CoPayrollFilings!.Payments, p => p.AgencyId == CoPayrollService.Cesantias);
            Assert.Equal((17_147_285m, new DateTime(2027, 2, 10)), (deposit.Amount, deposit.PaidOn));
        });
    }

    [Fact]
    public void Rates_AreOnlyForTheYearsArgoHas()
    {
        Assert.Same(CoPayrollRates.Y2027, CoPayrollRates.For(new DateTime(2027, 12, 31)));
        Assert.Null(CoPayrollRates.For(new DateTime(2028, 1, 1)));
        Assert.Null(CoPayrollRates.For(new DateTime(2026, 12, 1)));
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
        // Each administrator's part goes up to the hundred on its own: 709,410.53 to Colpensiones and 330,589.47 to Protección.
        Assert.Equal((709_500m, 330_600m), (valentina.ColpensionesPart, fund.Total));
    }

    private static void WithCompany(CompanyData data, Action act)
    {
        var before = App.CompanyManager;
        App.SetCompanyManagerForTesting(CompanyManager.CreateForTesting(data));
        try
        {
            act();
        }
        finally
        {
            App.UndoRedoManager.Clear();
            App.SetCompanyManagerForTesting(before);
        }
    }

    /// <summary>Runs and approves each month of 2027 from the first one given for one employee, with a raise from April if there is one.</summary>
    private static void RunTheYear(CompanyData data, string employeeId, decimal nightHours, decimal? raiseInApril = null, int fromMonth = 1)
    {
        var employee = data.Employees.Single(e => e.Id == employeeId);
        for (var month = fromMonth; month <= 12; month++)
        {
            if (month == 4 && raiseInApril is { } raise)
                employee.Co!.MonthlySalary = raise;
            var first = new DateTime(2027, month, 1);
            var payDay = first.AddMonths(1).AddDays(-1);
            var inputs = new Dictionary<string, CoPayInputs> { [employeeId] = new() { NightHours = nightHours } };
            Assert.NotNull(CoPayrollService.Approve(data, CoPayrollService.Build(data, first, payDay, inputs, CoPayrollRates.Y2027), payDay));
        }
    }
}
