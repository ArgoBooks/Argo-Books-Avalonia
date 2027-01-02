using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Engine;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Us.Engine.UsEngineTestData;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>The state quarterly figures for tipped pay.</summary>
public class UsStateTipFormsTests
{
    private const string Tips = "withholding tips";
    private const string TippedEmployees = "withholding tipped employees";

    private static readonly DateTime February = new(2027, 2, 12);

    private static decimal Amount(IReadOnlyList<UsFormLine> lines, string line) => lines.Single(l => l.Line == line).Amount;

    private static CompanyData Data(DateTime payDate, params PayRunLine[] lines)
    {
        var data = new CompanyData();
        data.PayRuns.Add(new PayRun { Id = "PR-001", PayDate = payDate, Status = PayRunStatus.Approved, Lines = [.. lines] });
        return data;
    }

    private static PayRunLine Line(string employeeId, string state, decimal taxedCard = 0m, decimal taxedCash = 0m) => new()
    {
        EmployeeId = employeeId,
        EmployeeName = employeeId,
        Province = state,
        GrossPay = 500m + taxedCard + taxedCash,
        Us = new UsPayLine
        {
            CardTips = taxedCard,
            CashTips = taxedCash,
            TaxedCardTips = taxedCard,
            TaxedCashTips = taxedCash,
            Taxes = [new UsTaxLine { Code = UsTaxCodes.State(state), TaxableWages = 500m + taxedCard + taxedCash }],
        },
    };

    private static PayRunLine Calculated(UsPayrollRateTable rates, string state, decimal cash)
    {
        var input = Input(Employee(state), rates, 500m) with { Amounts = new UsPayAmounts(500m, 0m, 0m, 0m, 0m, 0m, 0m, cash) };
        var result = new UsPayrollEngine(new FakeStates(new FakeStateWithholding(state, 0.03m))).Calculate(input);
        return new PayRunLine
        {
            EmployeeId = "EMP-001",
            EmployeeName = "EMP-001",
            Province = state,
            GrossPay = 500m + cash,
            Us = new UsPayLine { CashTips = cash, TaxedCashTips = cash, Taxes = [.. result.Taxes] },
        };
    }

    private static UsPayrollRateService TipTotalRates(string code, bool totals)
    {
        UsStateRates state = State(code);
        state.QuarterlyTipTotals = totals;
        return UsTestPayroll.Rates(UsTestPayroll.Edition("2027-01", state));
    }

    private static IReadOnlyList<UsFormLine> Quarter(CompanyData data, string state, UsPayrollRateService rates, int quarter = 1) =>
        UsFormFigures.StateQuarter(data, state, 2027, quarter, UsFormKind.StateWithholding, rates);

    [Fact]
    public void StateWagesIncludeCashTipsEvenWhereNotWithheld()
    {
        UsStateRates mississippi = State("MS");
        mississippi.CashTipsNotWithheld = true;
        UsPayrollRateTable edition = Edition(mississippi);
        CompanyData data = Data(PayDate, Calculated(edition, "MS", cash: 100m));

        var lines = UsFormFigures.StateQuarter(data, "MS", PayDate.Year, UsDueDates.Quarter(PayDate),
            UsFormKind.StateWithholding, UsTestPayroll.Rates(edition));

        Assert.Equal(600m, Amount(lines, "withholding gross"));
        Assert.Equal(600m, Amount(lines, "withholding wages"));
    }

    [Fact]
    public void WashingtonProgramsLeaveOutTips()
    {
        var washington = new UsStateRates
        {
            State = "WA",
            Name = "Washington",
            HasIncomeTax = false,
            Unemployment = new UsUnemploymentRates { WageBase = 10000m, NewEmployerRate = 0.03m },
            Programs = [new UsProgramRates { Code = "test", Name = "Test program", EmployeeRate = 0.01m, ExcludesTips = true, Agency = new UsAgencyRef("state:WA", "Test agency") }],
        };
        UsPayrollRateTable edition = Edition(washington);
        CompanyData data = Data(PayDate, Calculated(edition, "WA", cash: 100m));

        var lines = UsFormFigures.StateQuarter(data, "WA", PayDate.Year, UsDueDates.Quarter(PayDate),
            UsFormKind.StateUnemployment, UsTestPayroll.Rates(edition));

        Assert.Equal(500m, Amount(lines, $"{UsTaxCodes.Program("WA", "test")} wages"));
        Assert.Equal(600m, Amount(lines, "unemployment wages"));
    }

    [Fact]
    public void GeorgiaQuarterShowsTipTotals()
    {
        CompanyData data = Data(February,
            Line("EMP-001", "GA", taxedCard: 60m, taxedCash: 40m),
            Line("EMP-002", "GA", taxedCash: 50m),
            Line("EMP-003", "GA"));

        var lines = Quarter(data, "GA", TipTotalRates("GA", totals: true));

        Assert.Equal(150m, Amount(lines, Tips));
        Assert.Equal(2m, Amount(lines, TippedEmployees));
        Assert.True(UsFormFigures.IsCount(lines.Single(l => l.Line == TippedEmployees)));
        Assert.False(UsFormFigures.IsCount(lines.Single(l => l.Line == Tips)));
    }

    [Fact]
    public void GeorgiaCountsTipsUnderTheMonthlyMinimum()
    {
        PayRunLine small = Line("EMP-002", "GA");
        small.GrossPay += 15m;
        small.Us!.CashTips = 15m;
        CompanyData data = Data(February, Line("EMP-001", "GA", taxedCash: 50m), small);

        var lines = Quarter(data, "GA", TipTotalRates("GA", totals: true));

        Assert.Equal(65m, Amount(lines, Tips));
        Assert.Equal(2m, Amount(lines, TippedEmployees));
    }

    [Fact]
    public void GeorgiaQuarterWithoutTipsShowsNoTipLines()
    {
        CompanyData data = Data(February, Line("EMP-001", "GA"));

        var lines = Quarter(data, "GA", TipTotalRates("GA", totals: true));

        Assert.DoesNotContain(lines, l => l.Line is Tips or TippedEmployees);
    }

    [Fact]
    public void OtherStatesShowNoTipLines()
    {
        CompanyData data = Data(February, Line("EMP-001", "TX", taxedCash: 100m), Line("EMP-002", "TX", taxedCash: 50m));

        var lines = Quarter(data, "TX", TipTotalRates("TX", totals: false));

        Assert.DoesNotContain(lines, l => l.Line is Tips or TippedEmployees);
    }
}
