using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeTaxTestRpns;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Local Property Tax spread over the pay periods left (design 4.10, research 2.7), with Cian's 540.00 for the year (3.3).</summary>
public class IeLptTests
{
    private static readonly IePayDays Thursdays = new() { Frequency = PayFrequency.Weekly, On = true, Weekday = DayOfWeek.Thursday };

    private static IeRpn WithLpt(decimal lpt)
    {
        IeRpn rpn = Rpn();
        rpn.LptToDeduct = lpt;
        return rpn;
    }

    private static IeLptResult Lpt(IePayPeriod period, decimal yearly, decimal deducted = 0m, decimal thisPeriod = 0m, bool final = false) =>
        IeLpt.Calculate(new IeLptInput(period, WithLpt(yearly)) { DeductedThisYear = deducted, DeductedThisPeriod = thisPeriod, IsFinal = final });

    [Fact]
    public void Cian_January_Is540Over12Months_45()
    {
        IeLptResult result = Lpt(Monthly(1), 540m);

        Assert.Equal((540m, 0m, 12, 45.00m), (result.Yearly, result.DeductedBefore, result.PeriodsLeft, result.Lpt));
    }

    [Fact]
    public void Cian_JanuaryNote_StartsTheLpt()
    {
        IeNote note = IeLpt.Note("EMP-CIAN", WithLpt(540m), [], 45.00m)!;

        Assert.Equal((IeNoteKind.NewLpt, "EMP-CIAN", false, 45.00m), (note.Kind, note.EmployeeId, note.Blocks, note.Amount));
        Assert.Equal(IeLpt.MonthlySentence, IeLpt.Sentence(note, PayFrequency.Monthly));
    }

    [Fact]
    public void Note_OnlyWhenTheRpnsLptChanges()
    {
        IePayLine january = new() { Rpn = WithLpt(540m), Lpt = 45m };

        Assert.Null(IeLpt.Note("EMP-CIAN", WithLpt(540m), [january], 45m));
        Assert.Equal(55m, IeLpt.Note("EMP-CIAN", WithLpt(600m), [january], 55m)!.Amount);
        IeNote stopped = IeLpt.Note("EMP-CIAN", WithLpt(0m), [january], 0m)!;
        Assert.Equal(IeLpt.StoppedSentence, IeLpt.Sentence(stopped, PayFrequency.Monthly));
        Assert.Null(IeLpt.Note("EMP-SIOBHAN", Rpn(), [], 0m));
    }

    [Fact]
    public void ANewRpn_SpreadsTheRestOverThePeriodsLeft()
    {
        Assert.Equal(55.00m, Lpt(Monthly(7), 600m, deducted: 270m).Lpt);
    }

    [Fact]
    public void TheYearsLastPeriod_TakesTheRemainder()
    {
        IeLptResult december = Lpt(Monthly(12), 540m, deducted: 495.01m);

        Assert.Equal((1, 44.99m), (december.PeriodsLeft, december.Lpt));
    }

    [Fact]
    public void Weekly_IsSpreadOverThePayDaysLeft_HalfUp_AndTheLastWeekTakesTheRest()
    {
        IePayPeriod first = IePeriods.For(PayFrequency.Weekly, new DateTime(2027, 1, 7), Thursdays, LongServing);
        IePayPeriod last = IePeriods.For(PayFrequency.Weekly, new DateTime(2027, 12, 30), Thursdays, LongServing);

        Assert.Equal((52, 1.92m), (Lpt(first, 100m).PeriodsLeft, Lpt(first, 100m).Lpt));
        Assert.Equal((1, 2.08m), (Lpt(last, 100m, deducted: 51 * 1.92m).PeriodsLeft, Lpt(last, 100m, deducted: 51 * 1.92m).Lpt));
    }

    [Fact]
    public void AFridayWeeklyPayroll_Has53PayDaysIn2027()
    {
        Assert.Equal(53, IeLpt.PeriodsLeft(Weekly(1)));
        Assert.Equal(49, IeLpt.PeriodsLeft(Weekly(5)));
        Assert.Equal(1, IeLpt.PeriodsLeft(Weekly(53)));
    }

    [Fact]
    public void ASecondRunInThePeriod_TakesOnlyWhatThePeriodsShareLeaves()
    {
        Assert.Equal(0m, Lpt(Monthly(1), 540m, deducted: 45m, thisPeriod: 45m).Lpt);
        Assert.Equal(25.00m, Lpt(Monthly(1), 540m, deducted: 20m, thisPeriod: 20m).Lpt);
    }

    [Fact]
    public void AFinalPay_TakesOnePeriodsShare()
    {
        Assert.Equal(45.00m, Lpt(Monthly(3), 540m, deducted: 90m, final: true).Lpt);
    }

    [Fact]
    public void NoRpn_OrLptAlreadyTaken_GivesNone()
    {
        Assert.Equal(0m, IeLpt.Calculate(new IeLptInput(Monthly(1), null)).Lpt);
        Assert.Equal(0m, Lpt(Monthly(6), 300m, deducted: 320m).Lpt);
    }

    [Fact]
    public void DeductedThisYear_IncludesTheFigureFromBeforeArgoBooks()
    {
        IePayLine[] earlier = [new() { Lpt = 45m }, new() { Lpt = 45m }];

        Assert.Equal(135m, IeLpt.DeductedThisYear(earlier, new IeEarlierThisYear { TaxYear = 2027, Lpt = 45m }));
    }
}
