using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Tests.Services.Payroll.India.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

public class IndiaWagesTests
{
    private static readonly DateTime JanuaryStart = new(2027, 1, 1);
    private static readonly DateTime JanuaryEnd = new(2027, 1, 31);

    private static IndiaWageBreakdown Work(Employee employee, Action<PayRunLine>? enter = null, IndiaPayrollSetup? setup = null,
        DateTime? start = null, DateTime? end = null)
    {
        var line = new PayRunLine { EmployeeId = employee.Id, BasePay = employee.GrossPerPeriod(), India = new IndiaPayLine() };
        enter?.Invoke(line);
        var input = new IndiaPayInput(employee, line, end ?? JanuaryEnd, start ?? JanuaryStart, end ?? JanuaryEnd,
            IndiaRateTestData.Table("IN-2026-27"), []) { Setup = setup ?? new IndiaPayrollSetup() };
        return IndiaWages.For(input);
    }

    private static Employee Amit() => IndiaSampleStaff.Person("EMP-004", "Amit Shinde", new DateTime(2023, 3, 10), pension: true,
        IndiaSampleStaff.Salary(new DateTime(2023, 3, 10), ("basic", 9_000m), ("hra", 3_600m), ("conveyance", 2_000m), ("special", 3_400m)));

    [Fact]
    public void LeftOutItemsUnderHalfOfPayAddNothing()
    {
        IndiaCodeWages wages = Work(Amit()).CodeWages;

        Assert.Equal(18_000m, wages.Total);
        Assert.Equal(5_600m, wages.LeftOut);
        Assert.Equal(0m, wages.AddedBack);
        Assert.Equal(12_400m, wages.Wages);
    }

    [Fact]
    public void LeftOutItemsAboveHalfOfPayAreAddedBackToWages()
    {
        Employee employee = IndiaSampleStaff.Person("EMP-009", "Kiran Rao", new DateTime(2025, 4, 1), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2025, 4, 1), ("basic", 10_000m), ("hra", 15_000m), ("conveyance", 5_000m)));

        IndiaCodeWages wages = Work(employee).CodeWages;

        Assert.Equal(20_000m, wages.LeftOut);
        Assert.Equal(5_000m, wages.AddedBack);
        Assert.Equal(15_000m, wages.Wages);
    }

    [Fact]
    public void GratuityIsLeftOutOfWagesAndOfTheHalfOfPayTest()
    {
        var setup = new IndiaPayrollSetup();
        setup.Components.Add(new IndiaSalaryComponent { Id = "gratuity", Name = "Gratuity", PaidAs = IndiaComponentPaidAs.OneOff, CodeWages = IndiaCodeWagesTreatment.Gratuity });

        IndiaWageBreakdown wages = Work(Amit(), l => l.India!.OneOffs.Add(new IndiaComponentAmount { ComponentId = "gratuity", Amount = 50_000m }), setup);

        Assert.Equal(68_000m, wages.Gross);
        Assert.Equal(18_000m, wages.CodeWages.Total);
        Assert.Equal(12_400m, wages.CodeWages.Wages);
    }

    [Fact]
    public void ABigOneOffBonusCanPushLeftOutItemsPastHalf()
    {
        IndiaWageBreakdown wages = Work(Amit(), l => l.Bonus = 20_000m);

        Assert.Equal(38_000m, wages.CodeWages.Total);
        Assert.Equal(25_600m, wages.CodeWages.LeftOut);
        Assert.Equal(6_600m, wages.CodeWages.AddedBack);
        Assert.Equal(19_000m, wages.CodeWages.Wages);
        Assert.Equal(12_400m, wages.MonthlyCodeWages.Wages);
    }

    [Fact]
    public void LeavingMidMonthPaysTheDaysWorkedOutOfTheMonth()
    {
        Employee amit = Amit();
        amit.EndDate = new DateTime(2027, 1, 15);

        IndiaWageBreakdown wages = Work(amit);

        Assert.Equal([4_355m, 1_742m, 968m, 1_645m], wages.Earnings.Select(e => e.Amount).ToArray());
        Assert.Equal(8_710m, wages.Gross);
        Assert.Equal(15m, wages.DaysPaid);
        Assert.Equal(31, wages.DaysInMonth);
    }

    [Fact]
    public void AFinalSettlementForHalfAMonthIsPaidOutOfTheWholeMonth()
    {
        IndiaWageBreakdown wages = Work(Amit(), end: new DateTime(2027, 1, 15));

        Assert.Equal(8_710m, wages.Gross);
        Assert.Equal(31, wages.DaysInMonth);
    }

    [Fact]
    public void JoiningMidMonthPaysFromTheJoiningDay()
    {
        Employee employee = IndiaSampleStaff.Person("EMP-010", "Neha Pawar", new DateTime(2027, 1, 22), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2027, 1, 22), ("basic", 15_500m)));

        IndiaWageBreakdown wages = Work(employee);

        Assert.Equal(5_000m, wages.Gross);
        Assert.Equal(10, wages.DaysEmployed);
    }

    [Theory]
    [InlineData(IndiaUnpaidDayBasis.DaysInMonth, 2_00_000, 1_93_548)]
    [InlineData(IndiaUnpaidDayBasis.Thirty, 2_00_000, 1_93_333)]
    [InlineData(IndiaUnpaidDayBasis.TwentySix, 2_00_000, 1_92_308)]
    public void ADayWithoutPayComesOffAtTheSetupsRate(IndiaUnpaidDayBasis basis, int monthly, int paid)
    {
        Employee employee = IndiaSampleStaff.Person("EMP-011", "Ravi Iyer", new DateTime(2020, 1, 1), pension: false,
            IndiaSampleStaff.Salary(new DateTime(2020, 1, 1), ("basic", monthly)));

        IndiaWageBreakdown wages = Work(employee, l => l.India!.DaysWithoutPay = 1m, new IndiaPayrollSetup { UnpaidDayBasis = basis });

        Assert.Equal(paid, wages.Gross);
        Assert.Equal(30m, wages.DaysPaid);
    }

    [Fact]
    public void ARaiseInTheMiddleOfTheMonthIsSplitByDays()
    {
        Employee employee = IndiaSampleStaff.Person("EMP-012", "Sunita Desai", new DateTime(2020, 1, 1), pension: false,
            IndiaSampleStaff.Salary(new DateTime(2020, 1, 1), ("basic", 31_000m)),
            IndiaSampleStaff.Salary(new DateTime(2027, 1, 22), ("basic", 62_000m)));

        IndiaWageBreakdown wages = Work(employee);

        Assert.Equal(41_000m, wages.Gross);
        Assert.Equal(62_000m, wages.Earnings.Single().MonthlyRate);
    }

    [Fact]
    public void OvertimeUsesTheMonthlyCodeWagesBeforeDaysWithoutPay()
    {
        IndiaWageBreakdown wages = Work(Amit(), l =>
        {
            l.India!.OvertimeHours = 6m;
            l.India.DaysWithoutPay = 2m;
        });

        Assert.Equal(715m, wages.Earnings.Single(e => e.ComponentId == IndiaSalaryComponent.OvertimeId).Amount);
    }

    [Fact]
    public void OneOffPayTakesItsComponentsTreatment()
    {
        IndiaWageBreakdown wages = Work(Amit(), l =>
        {
            l.India!.OneOffs.Add(new IndiaComponentAmount { ComponentId = "commission", Amount = 1_000m });
            l.India.OneOffs.Add(new IndiaComponentAmount { ComponentId = "special", Amount = 600m });
        });

        Assert.Equal(19_600m, wages.Gross);
        Assert.Equal(13_000m, wages.CodeWages.Wages);
        Assert.Equal(6_600m, wages.CodeWages.LeftOut);
    }

    [Fact]
    public void WithoutSalaryComponentsTheBasePayIsAllWages()
    {
        var employee = new Employee { Id = "EMP-013", Name = "Old Record", PayRate = 2_40_000m, PayFrequency = PayFrequency.Monthly, India = new IndiaEmployee() };

        IndiaWageBreakdown wages = Work(employee);

        Assert.Equal(20_000m, wages.Gross);
        Assert.Equal(20_000m, wages.CodeWages.Wages);
    }

    [Fact]
    public void AComponentNoLongerInTheSetupIsNamedInTheError()
    {
        IndiaPayrollNotSupportedException error = Assert.Throws<IndiaPayrollNotSupportedException>(() =>
            Work(Amit(), l => l.India!.OneOffs.Add(new IndiaComponentAmount { ComponentId = "tips", Amount = 100m })));

        Assert.Contains("tips", error.Message);
    }

    [Fact]
    public void SomeoneNotYetEmployedEarnsNothing()
    {
        Employee employee = IndiaSampleStaff.Person("EMP-014", "Later Joiner", new DateTime(2027, 2, 1), pension: true,
            IndiaSampleStaff.Salary(new DateTime(2027, 2, 1), ("basic", 20_000m)));

        IndiaWageBreakdown wages = Work(employee);

        Assert.Equal(0m, wages.Gross);
        Assert.Equal(0, wages.DaysEmployed);
    }
}
