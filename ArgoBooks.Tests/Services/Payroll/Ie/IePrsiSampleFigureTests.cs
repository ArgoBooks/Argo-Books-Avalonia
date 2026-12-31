using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Every PRSI figure in the design's sample company, Corrib Bakehouse, for the weekly runs of January 2027 and the January monthly run.</summary>
public class IePrsiSampleFigureTests
{
    private static readonly DateTime Week5 = new(2027, 1, 29);

    private static IePrsiRates Rates => IeTestRates.Edition2027().Prsi;

    private static IePrsiResult Weekly(decimal pay, DateTime payDate, IePrsiUntakenLeave? leave = null) =>
        IePrsi.Calculate(new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, payDate, pay, IePrsiWeeks.InPeriod(Rates, PayFrequency.Weekly, payDate)) { UntakenLeave = leave }, Rates);

    private static IePrsiResult Monthly(IePrsiClass prsiClass, decimal pay, DateTime? started = null) =>
        IePrsi.Calculate(new IePrsiInput(prsiClass, PayFrequency.Monthly, Week5, pay, IePrsiWeeks.InPeriod(Rates, PayFrequency.Monthly, Week5, started)), Rates);

    private static IePrsiResult Siobhan(DateTime payDate) => Weekly(650m, payDate);

    private static IePrsiResult Darragh(DateTime payDate) => Weekly(24m * 15.50m, payDate);

    private static IePrsiResult Tomas(DateTime payDate) => payDate == Week5
        ? Weekly(896m, payDate, new IePrsiUntakenLeave(336m, 3m))
        : Weekly(560m, payDate);

    private static (string, int) SubclassAndWeeks(IePrsiResult result) => (Assert.Single(result.Working.Weeks).Subclass, result.Weeks);

    [Fact]
    public void SiobhanWeek5()
    {
        IePrsiResult result = Siobhan(Week5);

        Assert.Equal((28.28m, 74.10m), (result.Employee, result.Employer));
        Assert.Equal(("A1", 1), SubclassAndWeeks(result));
    }

    [Fact]
    public void DarraghWeek5IsAxWithACreditOf867()
    {
        IePrsiResult result = Darragh(Week5);
        IePrsiWeekLine line = Assert.Single(result.Working.Weeks);

        Assert.Equal((7.51m, 34.04m), (result.Employee, result.Employer));
        Assert.Equal(("AX", 1, 8.67m, 16.18m), (line.Subclass, line.Weeks, line.Credit, line.Employee + line.Credit));
    }

    [Fact]
    public void TomasFinalPayAddsAnA0WeekForHisLeave()
    {
        IePrsiResult result = Tomas(Week5);

        Assert.Equal((24.36m, 81.98m, 2), (result.Employee, result.Employer, result.Weeks));
        Assert.Collection(result.Working.Weeks,
            al => Assert.Equal(("AL", 1, 560m, 24.36m, 51.24m), (al.Subclass, al.Weeks, al.Pay, al.Employee, al.Employer)),
            a0 => Assert.Equal(("A0", 1, 336m, 0m, 30.74m), (a0.Subclass, a0.Weeks, a0.Pay, a0.Employee, a0.Employer)));
    }

    [Fact]
    public void Week5Totals()
    {
        IePrsiResult[] week5 = [Siobhan(Week5), Darragh(Week5), Tomas(Week5)];

        Assert.Equal((60.15m, 190.12m), (week5.Sum(r => r.Employee), week5.Sum(r => r.Employer)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(15)]
    [InlineData(22)]
    public void Weeks1To4AreEach6015And15938(int day)
    {
        var payDate = new DateTime(2027, 1, day);
        IePrsiResult[] week = [Siobhan(payDate), Darragh(payDate), Tomas(payDate)];

        Assert.Equal((60.15m, 159.38m), (week.Sum(r => r.Employee), week.Sum(r => r.Employer)));
        Assert.Equal("AL", Assert.Single(week[2].Working.Weeks).Subclass);
    }

    [Fact]
    public void AoifeIsS1For5WeeksWithNothingFromTheEmployer()
    {
        IePrsiResult result = Monthly(IePrsiClass.S, 5_337.50m);

        Assert.Equal((232.18m, 0.00m), (result.Employee, result.Employer));
        Assert.Equal(("S1", 5), SubclassAndWeeks(result));
    }

    [Fact]
    public void CianIsA1For5Weeks()
    {
        IePrsiResult result = Monthly(IePrsiClass.A, 3_750m);

        Assert.Equal((163.13m, 427.50m), (result.Employee, result.Employer));
        Assert.Equal(("A1", 5), SubclassAndWeeks(result));
    }

    [Fact]
    public void NiamhIsAlFor4WeeksFromHerStart()
    {
        IePrsiResult result = Monthly(IePrsiClass.A, 2_142.86m, new DateTime(2027, 1, 11));

        Assert.Equal((93.21m, 196.07m), (result.Employee, result.Employer));
        Assert.Equal(("AL", 4), SubclassAndWeeks(result));
    }

    [Fact]
    public void TheMonthlyRunAndJanuarysPrsiToRevenue()
    {
        IePrsiResult[] monthly = [Monthly(IePrsiClass.S, 5_337.50m), Monthly(IePrsiClass.A, 3_750m), Monthly(IePrsiClass.A, 2_142.86m, new DateTime(2027, 1, 11))];
        IePrsiResult[] weekly = [.. new[] { 1, 8, 15, 22, 29 }.Select(d => new DateTime(2027, 1, d)).SelectMany(d => new[] { Siobhan(d), Darragh(d), Tomas(d) })];

        Assert.Equal((488.52m, 623.57m), (monthly.Sum(r => r.Employee), monthly.Sum(r => r.Employer)));
        Assert.Equal(1_112.09m, monthly.Sum(r => r.Employee + r.Employer));
        Assert.Equal(1_128.39m, weekly.Sum(r => r.Employee + r.Employer));
    }
}
