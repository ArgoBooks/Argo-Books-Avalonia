using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Pensions through payroll (design 4.9, research 7): the net pay arrangement, the age-related limits on pay capped at 115,000, RACs, income continuance and the employer PRSA limit, with Cian's PRSA (3.3).</summary>
public class IePensionsTests
{
    private static readonly DateTime PayDate = IePayStaff.PayDate;
    private static readonly IePayrollRateTable Rates = IeTestRates.Edition2027();

    private static IePension Pension(IePensionType type, decimal employee, decimal employer = 0m, IeAmountKind kind = IeAmountKind.Percent, string id = "P1") => new()
    {
        Id = id,
        Type = type,
        Provider = "Irish Life",
        TracingNumber = "PB123456",
        EmployeeKind = kind,
        EmployeeAmount = employee,
        EmployerKind = kind,
        EmployerAmount = employer,
    };

    private static Employee Cian()
    {
        Employee cian = IePayStaff.Cian();
        cian.Ie!.Pensions = [Pension(IePensionType.Prsa, 5m, 3m)];
        return cian;
    }

    private static Employee Aged(int age, params IePension[] pensions)
    {
        Employee employee = IePayStaff.Cian();
        employee.Ie!.DateOfBirth = PayDate.AddYears(-age).AddDays(-1);
        employee.Ie.Pensions = [.. pensions];
        return employee;
    }

    private static IePensionResult Run(Employee employee, decimal pay, IReadOnlyList<IePayLine>? earlier = null, bool scheme = false, decimal? yearlyPay = null) =>
        IePensions.Calculate(new IePensionInput(employee, PayDate, pay, pay, Rates)
        {
            HasOccupationalScheme = scheme,
            EarlierThisYear = earlier ?? [],
            YearlyPay = yearlyPay,
        });

    [Fact]
    public void Cian_Prsa5Percent_Is187_50_Employer112_50_Provider300ByThe21st()
    {
        IePensionResult result = Run(Cian(), 3_750m);

        IePensionContribution prsa = Assert.Single(result.Contributions);
        Assert.Equal((187.50m, 112.50m, 187.50m, 300.00m), (prsa.Employee, prsa.Employer, prsa.ReliefAllowed, prsa.ProviderOwed));
        Assert.Equal((187.50m, 112.50m, 187.50m, 0m), (result.Employee, result.Employer, result.Relief, result.OverLimit));
        Assert.Null(result.EmployerPrsaExcess);
        Assert.Empty(result.Notes);
        Assert.Equal(new DateTime(2027, 2, 21), IePensions.DueBy(PayDate, Rates.Deadlines));

        IePensionLine line = Assert.Single(result.Lines);
        Assert.Equal(("P1", IePensionType.Prsa, "Irish Life", "PB123456", 187.50m, 112.50m, 187.50m),
            (line.PensionId, line.Type, line.Provider, line.TracingNumber, line.Employee, line.Employer, line.ReliefAllowed));
    }

    [Fact]
    public void Cian_ReliefComesOffPayForIncomeTaxOnly_Tax358_33()
    {
        Employee cian = Cian();
        IePayFigures pay = IePay.Work(IePayStaff.Monthly(cian));
        IePensionResult pensions = Run(cian, pay.CashPay);

        pay = pay.WithPensionRelief(pensions.Relief);

        Assert.Equal((3_750.00m, 3_562.50m, 3_750.00m, 3_750.00m), (pay.GrossPay, pay.PayForIncomeTax, pay.PayForUsc, pay.PayForPrsi));
        IeIncomeTaxResult tax = IeIncomeTax.Calculate(new IeIncomeTaxInput(IeTaxTestRpns.Monthly(1), pay.PayForIncomeTax, IeTaxTestRpns.Rpn(), true), Rates);
        Assert.Equal(358.33m, tax.Tax);
    }

    [Fact]
    public void AgeLimit_Under30_Is15Percent_TheExcessIsStillDeducted()
    {
        IePensionResult result = Run(Aged(25, Pension(IePensionType.Occupational, 20m)), 4_000m);

        Assert.Equal((15m, 800.00m, 600.00m, 200.00m), (result.LimitPercent, result.Employee, result.Relief, result.OverLimit));
        IeNote note = Assert.Single(result.Notes);
        Assert.Equal((IeNoteKind.PensionOverReliefLimit, false, 200.00m), (note.Kind, note.Blocks, note.Amount));
    }

    [Theory]
    [InlineData(29, 15)]
    [InlineData(30, 20)]
    [InlineData(45, 25)]
    [InlineData(50, 30)]
    [InlineData(55, 35)]
    [InlineData(60, 40)]
    [InlineData(70, 40)]
    public void AgeLimits_FollowTheAgeOnThePayDate(int age, int percent)
    {
        Assert.Equal((decimal)percent, Run(Aged(age, Pension(IePensionType.Avc, 1m)), 1_000m).LimitPercent);
    }

    [Fact]
    public void AgeLimit_IsWorkedToDate_SoAnEarlierExcessComesBackLater()
    {
        Employee employee = Aged(25, Pension(IePensionType.Occupational, 500m, kind: IeAmountKind.Fixed));
        IePayLine january = new()
        {
            PayForUsc = 4_000m,
            Pensions = [new IePensionLine { PensionId = "P1", Type = IePensionType.Occupational, Employee = 700m, ReliefAllowed = 600m }],
        };

        IePensionResult february = Run(employee, 4_000m, [january]);

        Assert.Equal((500m, 500m, 0m), (february.Employee, february.Relief, february.OverLimit));
    }

    [Fact]
    public void AgeLimit_IsAShareOfPayCappedAt115000()
    {
        Employee employee = Aged(62, Pension(IePensionType.Occupational, 4_000m, kind: IeAmountKind.Fixed));
        IePayLine earlier = new()
        {
            PayForUsc = 110_000m,
            Pensions = [new IePensionLine { Type = IePensionType.Occupational, Employee = 44_000m, ReliefAllowed = 44_000m }],
        };

        IePensionResult result = Run(employee, 10_000m, [earlier]);

        Assert.Equal((2_000.00m, 2_000.00m), (result.Relief, result.OverLimit));
    }

    [Fact]
    public void Rac_GetsReliefOnlyWhenTheCompanyHasNoOccupationalScheme()
    {
        Employee employee = Aged(40, Pension(IePensionType.Rac, 5m));

        Assert.Equal(200.00m, Run(employee, 4_000m).Relief);
        IePensionResult withScheme = Run(employee, 4_000m, scheme: true);
        Assert.Equal((200.00m, 0m, 0m), (withScheme.Employee, withScheme.Relief, withScheme.OverLimit));
        Assert.Empty(withScheme.Notes);
    }

    [Fact]
    public void IncomeContinuance_HasItsOwn10PercentLimit()
    {
        Employee employee = Aged(25,
            Pension(IePensionType.Occupational, 15m),
            Pension(IePensionType.IncomeContinuance, 500m, kind: IeAmountKind.Fixed, id: "P2"));

        IePensionResult result = Run(employee, 4_000m);

        Assert.Equal([600.00m, 400.00m], result.Contributions.Select(c => c.ReliefAllowed));
        Assert.Equal((1_100.00m, 1_000.00m, 100.00m), (result.Employee, result.Relief, result.OverLimit));
    }

    [Fact]
    public void PrsaAndPepp_ShareOneAgeLimit()
    {
        Employee employee = Aged(25,
            Pension(IePensionType.Prsa, 10m),
            Pension(IePensionType.Pepp, 10m, id: "P2"));

        IePensionResult result = Run(employee, 4_000m);

        Assert.Equal([400.00m, 200.00m], result.Contributions.Select(c => c.ReliefAllowed));
        Assert.Equal(200.00m, result.OverLimit);
    }

    [Fact]
    public void WithoutADateOfBirth_TheYoungestLimitApplies()
    {
        Employee employee = IePayStaff.Cian();
        employee.Ie!.Pensions = [Pension(IePensionType.Occupational, 20m)];

        Assert.Equal((15m, 600.00m), (Run(employee, 4_000m).LimitPercent, Run(employee, 4_000m).Relief));
    }

    [Fact]
    public void EmployerContributions_AreNotPay_UntilAnEmployerPrsaPassesTheYearsPay()
    {
        Employee employee = Aged(40, Pension(IePensionType.Prsa, 0m, 6_000m, IeAmountKind.Fixed));

        IePensionResult january = Run(employee, 4_000m);
        Assert.Equal((0m, 6_000m), (january.Relief, january.Employer));
        IeBenefitLine excess = Assert.IsType<IeBenefitLine>(january.EmployerPrsaExcess);
        Assert.Equal((IeBenefitKind.EmployerPrsaExcess, IePensions.EmployerPrsaExcessName, 2_000.00m), (excess.Kind, excess.Name, excess.Amount));

        Assert.Null(Run(employee, 4_000m, yearlyPay: 48_000m).EmployerPrsaExcess);

        IePayLine charged = new()
        {
            PayForUsc = 4_000m,
            Pensions = [new IePensionLine { Type = IePensionType.Prsa, Employer = 6_000m }],
            Benefits = [excess],
        };
        Assert.Equal(2_000.00m, Run(employee, 4_000m, [charged])!.EmployerPrsaExcess!.Amount);
    }

    [Fact]
    public void EmployerOccupationalContributions_AreNeverABenefit()
    {
        Assert.Null(Run(Aged(40, Pension(IePensionType.Occupational, 0m, 9_000m, IeAmountKind.Fixed)), 4_000m).EmployerPrsaExcess);
    }

    [Fact]
    public void Pensions_OutsideTheirDates_OrWithNoPay_TakeNothing()
    {
        IePension later = Pension(IePensionType.Occupational, 5m);
        later.From = new DateTime(2027, 2, 1);
        IePension ended = Pension(IePensionType.Avc, 5m, id: "P2");
        ended.To = new DateTime(2027, 1, 15);

        Assert.Empty(Run(Aged(40, later, ended), 4_000m).Contributions);
        Assert.Empty(Run(Aged(40, Pension(IePensionType.Occupational, 100m, kind: IeAmountKind.Fixed)), 0m).Contributions);
    }

    [Fact]
    public void FixedAmounts_AreTakenAsTheyAre()
    {
        IePensionResult result = Run(Aged(40, Pension(IePensionType.Occupational, 150m, 75m, IeAmountKind.Fixed)), 3_000m);

        Assert.Equal((150m, 75m, 150m), (result.Employee, result.Employer, result.Relief));
    }

    [Fact]
    public void DueBy_IsThe21stOfTheNextMonth()
    {
        Assert.Equal(new DateTime(2028, 1, 21), IePensions.DueBy(new DateTime(2027, 12, 31), Rates.Deadlines));
    }
}
