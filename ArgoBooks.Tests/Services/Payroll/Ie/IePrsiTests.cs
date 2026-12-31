using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>PRSI per insurable week against the DSP's SW14 and PRSI Employer Guide examples, the research's test cases and the 2027 rules.</summary>
public class IePrsiTests
{
    private static readonly DateTime Week5 = new(2027, 1, 29);

    private static decimal D(string amount) => decimal.Parse(amount, CultureInfo.InvariantCulture);

    private static IePrsiRates Rates2027() => IeTestRates.Edition2027().Prsi;

    /// <summary>2026's January to September rates (4.2%, 9% and 11.25%) with the employer step still at 552, for the DSP's own 2026 examples.</summary>
    private static IePrsiRates Rates2026()
    {
        IePrsiRates rates = Rates2027();
        rates.RatePeriods =
        [
            new IePrsiRatePeriod
            {
                Id = "2026-01",
                From = new DateTime(2026, 1, 1),
                To = new DateTime(2026, 9, 30),
                ClassAEmployeePercent = 4.2m,
                ClassAEmployerLowPercent = 9m,
                ClassAEmployerHighPercent = 11.25m,
                ClassSEmployeePercent = 4.2m,
                ClassJEmployerPercent = 0.7m,
            },
        ];
        IePrsiFrequencyRates weekly = rates.For(IeRateFrequency.Weekly)!;
        weekly.ClassA[2].UpTo = 552m;
        weekly.ClassA[3].From = 552.01m;
        weekly.EmployerStep = 552m;
        return rates;
    }

    private static IePrsiResult Weekly(decimal pay, DateTime? payDate = null, IePrsiClass prsiClass = IePrsiClass.A, IePrsiRates? rates = null) =>
        IePrsi.Calculate(new IePrsiInput(prsiClass, PayFrequency.Weekly, payDate ?? Week5, pay, 1), rates ?? Rates2027());

    private static IePrsiResult Period(PayFrequency frequency, decimal pay, int weeks, IePrsiClass prsiClass = IePrsiClass.A) =>
        IePrsi.Calculate(new IePrsiInput(prsiClass, frequency, Week5, pay, weeks), Rates2027());

    private static IePrsiWeekLine Only(IePrsiResult result) => Assert.Single(result.Working.Weeks);

    private static (string, int, decimal, decimal, decimal, decimal) Row(IePrsiWeekLine line) =>
        (line.Subclass, line.Weeks, line.Pay, line.Employee, line.Employer, line.Credit);

    [Fact]
    public void T12_Sw14CreditExampleAt42Percent()
    {
        IePrsiWeekLine line = Only(Weekly(377m, new DateTime(2026, 3, 6), rates: Rates2026()));

        Assert.Equal("AX", line.Subclass);
        Assert.Equal(7.83m, line.Credit);
        Assert.Equal(15.83m, line.Employee + line.Credit);
        Assert.Equal(8.00m, line.Employee);
    }

    // At 377 the sixth is 4.165: rounded first it leaves a credit of 7.83, where rounding only the credit would give 7.84.
    [Theory]
    [InlineData("352.01", "15.31", "12.00", "3.31")]
    [InlineData("377.00", "16.40", "7.83", "8.57")]
    public void T13_CitizensInformationCreditAt435Percent(string pay, string before, string credit, string charge)
    {
        IePrsiWeekLine line = Only(Weekly(D(pay)));

        Assert.Equal(("AX", D(before), D(credit), D(charge)), (line.Subclass, line.Employee + line.Credit, line.Credit, line.Employee));
    }

    // The guide prints 17.47 and 22.02 for weeks 3 and 4, which are not 4.2% of 426 and 557; the employee column is recomputed as the research says.
    [Theory]
    [InlineData("350", "A0", "0.00", "31.50")]
    [InlineData("375", "AX", "7.58", "33.75")]
    [InlineData("426", "AL", "17.89", "38.34")]
    [InlineData("557", "A1", "23.39", "62.66")]
    public void T14_EmployerGuideFourWeeksAt2026Rates(string pay, string subclass, string employee, string employer)
    {
        IePrsiWeekLine line = Only(Weekly(D(pay), new DateTime(2026, 2, 6), rates: Rates2026()));

        Assert.Equal((subclass, 1, D(employee), D(employer)), (line.Subclass, line.Weeks, line.Employee, line.Employer));
    }

    [Fact]
    public void T14_TheSecondWeeksCreditIs817()
    {
        Assert.Equal(8.17m, Only(Weekly(375m, new DateTime(2026, 2, 6), rates: Rates2026())).Credit);
    }

    [Theory]
    [InlineData("600.00", "AL", "26.10", "54.90", false)]
    [InlineData("600.01", "A1", "26.10", "68.40", true)]
    public void T23_TheEmployerStepAt600(string pay, string subclass, string employee, string employer, bool overStep)
    {
        IePrsiResult result = Weekly(D(pay));

        Assert.Equal((subclass, D(employee), D(employer)), (Only(result).Subclass, result.Employee, result.Employer));
        Assert.Equal(overStep, result.OverEmployerStep);
    }

    [Fact]
    public void T21_WeeklyThousandIsChargedOnAllOfIt()
    {
        IePrsiResult result = Weekly(1_000m, new DateTime(2027, 1, 1));

        Assert.Equal(("A1", 43.50m, 114.00m), (Only(result).Subclass, result.Employee, result.Employer));
    }

    [Fact]
    public void T22_MonthlyFourThousandIsA1()
    {
        IePrsiResult result = Period(PayFrequency.Monthly, 4_000m, 5);

        Assert.Equal(("A1", 5, 174.00m, 456.00m), (Only(result).Subclass, result.Weeks, result.Employee, result.Employer));
    }

    [Theory]
    [InlineData("37.99", "J0", "0.32")]
    [InlineData("30.00", "J0", "0.26")]
    [InlineData("38.00", "A0", "3.48")]
    [InlineData("352.00", "A0", "32.21")]
    [InlineData("424.00", "AX", "38.80")]
    [InlineData("424.01", "AL", "38.80")]
    public void WeeklyClassABandsPickTheSubclass(string pay, string subclass, string employer)
    {
        IePrsiWeekLine line = Only(Weekly(D(pay)));

        Assert.Equal((subclass, D(employer)), (line.Subclass, line.Employer));
    }

    [Fact]
    public void PayUnder38AWeekIsClassJWithNothingFromTheEmployee()
    {
        IePrsiResult result = Weekly(37.99m);

        Assert.Equal((IePrsiClass.A, 0m, 0.32m), (result.Working.Class, result.Employee, result.Employer));
        Assert.Equal(37.99m, result.PayForPrsi);
    }

    [Theory]
    [InlineData("352.01", "12.00")]
    [InlineData("388.00", "6.00")]
    [InlineData("424.00", "0.00")]
    public void TheWeeklyCreditTapersToNothingAtTheTopOfAx(string pay, string credit)
    {
        Assert.Equal(D(credit), Only(Weekly(D(pay))).Credit);
    }

    [Fact]
    public void ClassAAtTheOctober2027RatesFromItsFirstPayDate()
    {
        IePrsiResult september = Weekly(650m, new DateTime(2027, 9, 30));
        IePrsiResult october = Weekly(650m, new DateTime(2027, 10, 1));

        Assert.Equal((28.28m, 74.10m, "2027-01"), (september.Employee, september.Employer, september.Working.RatePeriodId));
        Assert.Equal((29.25m, 75.08m, "2027-10"), (october.Employee, october.Employer, october.Working.RatePeriodId));
    }

    [Theory]
    [InlineData("352.01", "3.84")]
    [InlineData("377.00", "9.14")]
    [InlineData("372.00", "8.07")]
    public void TheCreditAtTheOctober2027Rate(string pay, string charge)
    {
        Assert.Equal(D(charge), Only(Weekly(D(pay), new DateTime(2027, 10, 8))).Employee);
    }

    [Fact]
    public void AMonthPaidOnOrAfter1OctoberIsChargedEntirelyAtTheNewRates()
    {
        // September's salary paid on Friday 1 October, so none of it is charged at the old rates.
        IePrsiResult result = IePrsi.Calculate(new IePrsiInput(IePrsiClass.A, PayFrequency.Monthly, new DateTime(2027, 10, 1), 3_750m, 4), Rates2027());

        Assert.Equal((168.75m, 433.13m, "2027-10"), (result.Employee, result.Employer, result.RatePeriod.Id));
    }

    [Fact]
    public void ClassSAndJRatesAfter1October2027()
    {
        var october = new DateTime(2027, 10, 29);

        IePrsiResult classS = IePrsi.Calculate(new IePrsiInput(IePrsiClass.S, PayFrequency.Monthly, october, 5_337.50m, 4), Rates2027());
        IePrsiResult classJ = Weekly(600m, october, IePrsiClass.J);

        Assert.Equal((240.19m, 0m), (classS.Employee, classS.Employer));
        Assert.Equal((0m, 5.10m), (classJ.Employee, classJ.Employer));
    }

    [Theory]
    [InlineData(PayFrequency.Biweekly, "744.00", 2, "AX", "15.03", "68.08", "17.33")]
    [InlineData(PayFrequency.FourWeekly, "1488.00", 4, "AX", "30.06", "136.15", "34.67")]
    [InlineData(PayFrequency.Monthly, "1612.00", 4, "AX", "32.62", "147.50", "37.50")]
    [InlineData(PayFrequency.Monthly, "1500.00", 5, "A0", "0.00", "137.25", "0.00")]
    [InlineData(PayFrequency.Monthly, "160.00", 5, "J0", "0.00", "1.36", "0.00")]
    [InlineData(PayFrequency.Monthly, "2000.00", 4, "AL", "87.00", "183.00", "0.00")]
    public void LongerPeriodsUseTheirOwnBandsAndCredits(PayFrequency frequency, string pay, int weeks, string subclass, string employee, string employer, string credit)
    {
        IePrsiWeekLine line = Only(Period(frequency, D(pay), weeks));

        Assert.Equal((subclass, weeks, D(pay), D(employee), D(employer), D(credit)), Row(line));
    }

    [Theory]
    [InlineData(PayFrequency.Biweekly, "1200.00", "109.80", false)]
    [InlineData(PayFrequency.Biweekly, "1200.01", "136.80", true)]
    [InlineData(PayFrequency.FourWeekly, "2400.00", "219.60", false)]
    [InlineData(PayFrequency.FourWeekly, "2400.01", "273.60", true)]
    [InlineData(PayFrequency.Monthly, "2600.00", "237.90", false)]
    [InlineData(PayFrequency.Monthly, "2600.01", "296.40", true)]
    public void LongerPeriodsHaveTheirOwnEmployerStep(PayFrequency frequency, string pay, string employer, bool overStep)
    {
        IePrsiResult result = Period(frequency, D(pay), 2);

        Assert.Equal((D(employer), overStep), (result.Employer, result.OverEmployerStep));
    }

    [Theory]
    [InlineData(PayFrequency.Weekly, "400.00", "J0", "3.40")]
    [InlineData(PayFrequency.Weekly, "500.01", "J1", "4.25")]
    [InlineData(PayFrequency.Monthly, "2167.00", "J0", "18.42")]
    [InlineData(PayFrequency.Monthly, "2167.01", "J1", "18.42")]
    public void ClassJIsTheEmployersOnly(PayFrequency frequency, string pay, string subclass, string employer)
    {
        IePrsiResult result = Period(frequency, D(pay), 1, IePrsiClass.J);

        Assert.Equal((subclass, 0m, D(employer)), (Only(result).Subclass, result.Employee, result.Employer));
        Assert.Equal(D(pay), result.PayForPrsi);
    }

    [Theory]
    [InlineData(PayFrequency.Weekly, "400.00", "S0", "17.40")]
    [InlineData(PayFrequency.Weekly, "600.00", "S1", "26.10")]
    [InlineData(PayFrequency.Biweekly, "1000.00", "S0", "43.50")]
    [InlineData(PayFrequency.Biweekly, "1000.01", "S1", "43.50")]
    [InlineData(PayFrequency.Monthly, "2167.00", "S0", "94.26")]
    [InlineData(PayFrequency.Monthly, "2167.01", "S1", "94.26")]
    public void ClassSIsTheDirectorsOnly(PayFrequency frequency, string pay, string subclass, string employee)
    {
        IePrsiResult result = Period(frequency, D(pay), 1, IePrsiClass.S);

        Assert.Equal((subclass, D(employee), 0m), (Only(result).Subclass, result.Employee, result.Employer));
    }

    [Fact]
    public void ClassMIsNilAndReportsNoPayForPrsi()
    {
        IePrsiResult result = Weekly(500m, prsiClass: IePrsiClass.M);

        Assert.Equal(("M", 1, 500m, 0m, 0m, 0m), Row(Only(result)));
        Assert.Equal(0m, result.PayForPrsi);
        Assert.False(result.Working.Exempt);
    }

    [Fact]
    public void AnEmployeeUnder16OnThePayDateIsClassMAndExemptForThatReason()
    {
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 300m, 1) { DateOfBirth = new DateTime(2011, 1, 30) };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.True(result.UnderAge);
        Assert.Equal((IePrsiClass.M, true, IePrsiExemptReason.Under16), (result.Working.Class, result.Working.Exempt, result.Working.ExemptReason));
        Assert.Equal(("M", 1, 300m, 0m, 0m, 0m), Row(Only(result)));
        Assert.Equal(0m, result.PayForPrsi);
    }

    [Fact]
    public void AnEmployeeWhoTurns16OnThePayDateIsClassA()
    {
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 300m, 1) { DateOfBirth = new DateTime(2011, 1, 29) };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.False(result.UnderAge);
        Assert.Equal(("A0", 27.45m, false), (Only(result).Subclass, result.Employer, result.Working.Exempt));
    }

    [Theory]
    [InlineData(IePrsiExemptReason.A1PortableDocument)]
    [InlineData(IePrsiExemptReason.CertificateOfCoverage)]
    [InlineData(IePrsiExemptReason.PostedWorkerOtherNotification)]
    public void APostedWorkerIsExemptWithNoClassReported(IePrsiExemptReason reason)
    {
        IePrsiResult result = IePrsi.Calculate(new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 800m, 1) { Exempt = true, ExemptReason = reason }, Rates2027());

        Assert.Empty(result.Working.Weeks);
        Assert.Equal((true, reason, 0m, 0m, 0m), (result.Working.Exempt, result.Working.ExemptReason, result.Employee, result.Employer, result.PayForPrsi));
    }

    [Theory]
    [InlineData(IePrsiExemptReason.FamilyMember)]
    [InlineData(IePrsiExemptReason.SocialWelfareScheme)]
    [InlineData(IePrsiExemptReason.Other)]
    public void OtherExemptionsReportClassMWithTheirWeeks(IePrsiExemptReason reason)
    {
        IePrsiResult result = IePrsi.Calculate(new IePrsiInput(IePrsiClass.A, PayFrequency.Monthly, Week5, 3_000m, 5) { Exempt = true, ExemptReason = reason }, Rates2027());

        Assert.Equal(("M", 5, 3_000m, 0m, 0m, 0m), Row(Only(result)));
        Assert.Equal((IePrsiClass.M, reason, 0m), (result.Working.Class, result.Working.ExemptReason, result.PayForPrsi));
    }

    [Fact]
    public void HolidayPayInAdvanceAddsItsWeeksAtTheirOwnSubclass()
    {
        // Mary in the PRSI Employer Guide: 350 and two weeks' holiday pay is 1,050 and three weeks at A0, each week's employer PRSI rounded on its own.
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 1_050m, 1) { HolidayPayInAdvance = [new IePrsiHolidayPay(700m, 2m)] };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.Equal(("A0", 3, 1_050m, 0m, 96.09m, 0m), Row(Only(result)));
    }

    [Fact]
    public void HolidayWeeksAtALowerSubclassThanTheWeeksPay()
    {
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 1_350m, 1) { HolidayPayInAdvance = [new IePrsiHolidayPay(700m, 2m)] };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.Equal(2, result.Working.Weeks.Count);
        Assert.Equal(("A1", 1, 650m, 28.28m, 74.10m, 0m), Row(result.Working.Weeks[0]));
        Assert.Equal(("A0", 2, 700m, 0m, 64.06m, 0m), Row(result.Working.Weeks[1]));
        Assert.Equal((3, 28.28m, 138.16m, 1_350m), (result.Weeks, result.Employee, result.Employer, result.PayForPrsi));
    }

    [Fact]
    public void UntakenLeaveOfAWeekAddsAWeek()
    {
        // Paul in the PRSI Employer Guide leaves with a week's leave not taken, so his final pay reports two weeks.
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, new DateTime(2027, 8, 6), 1_000m, 1) { UntakenLeave = new IePrsiUntakenLeave(500m, 5m) };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.Equal(("AL", 2, 1_000m, 43.50m, 91.50m, 0m), Row(Only(result)));
    }

    [Fact]
    public void UntakenLeaveRoundsUpToWholeWeeksSplitByDays()
    {
        // Eight days at 112.00 is a full week of 560.00 and three days of 336.00.
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 1_456m, 1) { UntakenLeave = new IePrsiUntakenLeave(896m, 8m) };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.Equal(("AL", 2, 1_120m, 48.72m, 102.48m, 0m), Row(result.Working.Weeks[0]));
        Assert.Equal(("A0", 1, 336m, 0m, 30.74m, 0m), Row(result.Working.Weeks[1]));
    }

    [Fact]
    public void UntakenLeaveOnAMonthlyFinalPayAddsWeeksAtTheWeeklyBands()
    {
        // A 3,000 a month employee leaving on Friday 15 January: 11 of January's 21 days and three PRSI weeks, then four days' leave at 138.46 a day.
        var input = new IePrsiInput(IePrsiClass.A, PayFrequency.Monthly, new DateTime(2027, 1, 15), 2_125.28m, 3) { UntakenLeave = new IePrsiUntakenLeave(553.85m, 4m) };

        IePrsiResult result = IePrsi.Calculate(input, Rates2027());

        Assert.Equal(("AX", 3, 1_571.43m, 24.10m, 143.79m, 44.26m), Row(result.Working.Weeks[0]));
        Assert.Equal(("AL", 1, 553.85m, 24.09m, 50.68m, 0m), Row(result.Working.Weeks[1]));
    }

    [Fact]
    public void BackPayAddsNoWeeksAndIsChargedWithTheWeekItIsPaidIn()
    {
        IePrsiResult withPay = Weekly(660m);
        IePrsiResult alone = IePrsi.Calculate(new IePrsiInput(IePrsiClass.A, PayFrequency.Weekly, Week5, 100m, 0), Rates2027());

        Assert.Equal(("A1", 1, 660m, 28.71m, 75.24m, 0m), Row(Only(withPay)));
        Assert.Equal(("A0", 0, 100m, 0m, 9.15m, 0m), Row(Only(alone)));
    }

    [Fact]
    public void NoPayReportsNoWeeks()
    {
        IePrsiResult result = Weekly(0m);

        Assert.Empty(result.Working.Weeks);
        Assert.Equal((0m, 0m, 0), (result.Employee, result.Employer, result.Weeks));
    }

    [Fact]
    public void APayDateNoRatePeriodCoversIsRefused()
    {
        Assert.Throws<ArgumentException>(() => Weekly(650m, new DateTime(2028, 1, 7)));
    }

    [Fact]
    public void TheWorkingCarriesTheRatePeriodAndTotals()
    {
        IePrsiWorking working = Weekly(650m).Working;

        Assert.Equal((IePrsiClass.A, false, (IePrsiExemptReason?)null, "2027-01"), (working.Class, working.Exempt, working.ExemptReason, working.RatePeriodId));
        Assert.Equal((28.28m, 74.10m), (working.Employee, working.Employer));
    }
}
