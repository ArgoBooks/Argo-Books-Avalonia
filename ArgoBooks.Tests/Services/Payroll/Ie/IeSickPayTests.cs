using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IePayStaff;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Statutory sick pay (design 4.11, Citizens Information's sick pay page): 70% of normal daily pay up to 110, 5 days a calendar year, 13 weeks' service.</summary>
public class IeSickPayTests
{
    private static IeSickPayRates Rates => IeTestRates.Edition2027().Wages.SickPay;

    [Fact]
    public void SetPay_IsTheWeekOverTheWorkingDays_At70Percent()
    {
        decimal siobhan = IeSickPay.NormalDailyPay(Siobhan(), PayDate, [], Rates);
        decimal darragh = IeSickPay.NormalDailyPay(Darragh(), PayDate, [], Rates);

        Assert.Equal((130m, 91.00m), (siobhan, IeSickPay.DailyRate(siobhan, Rates)));
        // 24 hours at 15.50 over his 3 days a week is 124.00 a day.
        Assert.Equal((124m, 86.80m), (darragh, IeSickPay.DailyRate(darragh, Rates)));
    }

    [Fact]
    public void TheDailyRate_IsCappedAt110()
    {
        Assert.Equal(110m, IeSickPay.DailyRate(IeSickPay.NormalDailyPay(Cian(), PayDate, [], Rates), Rates));
        Assert.Equal(110m, IeSickPay.DailyRate(157.15m, Rates));
        Assert.Equal(109.99m, IeSickPay.DailyRate(157.13m, Rates));
    }

    [Fact]
    public void VaryingPay_IsTheAverageDailyPayOfThe13WeeksBefore_WithoutOvertimeOrCommission()
    {
        Employee casual = Darragh();
        casual.Ie!.ContractedHoursPerWeek = null;
        casual.Ie.WorkingDaysPerWeek = 5m;
        DateTime firstSickDay = new(2027, 4, 5);
        var earlier = Enumerable.Range(1, 13)
            .Select(w => Paid(firstSickDay.AddDays(-7 * w + 4), (IePayItemKind.Hours, 300m), (IePayItemKind.Overtime, 50m), (IePayItemKind.Commission, 20m)))
            .Append(Paid(firstSickDay.AddDays(-7 * 14 + 4), (IePayItemKind.Hours, 900m)))
            .ToList();

        decimal normal = IeSickPay.NormalDailyPay(casual, firstSickDay, earlier, Rates);

        // 13 weeks of 300.00 over 13 weeks of 5 days is 60.00 a day; the pay of the 14th week back is left out.
        Assert.Equal(60m, normal);
        Assert.Equal(42.00m, IeSickPay.DailyRate(normal, Rates));
    }

    [Fact]
    public void DaysUsed_AreCountedPerCalendarYear_AndAVoidTakesThemBack()
    {
        IeDatedLine[] lines =
        [
            new(new DateTime(2026, 12, 18), new IePayLine { SickDays = 3m }),
            new(new DateTime(2027, 1, 15), new IePayLine { OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.SickPay, Days = 2m }] }),
            new(new DateTime(2027, 2, 12), new IePayLine { SickDays = 1m }),
            new(new DateTime(2027, 2, 19), new IePayLine { SickDays = 1m }.Negated()),
        ];

        Assert.Equal(3m, IeSickPay.DaysUsed(lines, 2026));
        Assert.Equal(2m, IeSickPay.DaysUsed(lines, 2027));
    }

    [Fact]
    public void ALinesDays_AreItsSickPayItems_OrItsSickDaysWithoutThem()
    {
        Assert.Equal(1.5m, IeSickPay.DaysOn(new IePayLine { SickDays = 4m, OtherPay = [new IeOtherPayItem { Kind = IeOtherPayKind.SickPay, Days = 1.5m }] }));
        Assert.Equal(4m, IeSickPay.DaysOn(new IePayLine { SickDays = 4m }));
    }

    [Fact]
    public void FiveDays_AreAllowed_TheSixthWarns()
    {
        IeDatedLine[] earlier = [new(new DateTime(2027, 3, 5), new IePayLine { SickDays = 3m })];

        IeSickPayCheck five = IeSickPay.Check(Siobhan(), 2m, new DateTime(2027, 4, 5), new DateTime(2027, 4, 9), earlier, Rates);
        IeSickPayCheck six = IeSickPay.Check(Siobhan(), 3m, new DateTime(2027, 4, 5), new DateTime(2027, 4, 9), earlier, Rates);

        Assert.False(five.OverAllowance);
        Assert.Empty(IeSickPay.Notes("EMP-SIOBHAN", five));
        Assert.True(six.OverAllowance);
        IeNote note = Assert.Single(IeSickPay.Notes("EMP-SIOBHAN", six));
        Assert.Equal((IeNoteKind.SickPayOverFiveDays, "EMP-SIOBHAN", false, 6m), (note.Kind, note.EmployeeId, note.Blocks, note.Amount));
    }

    [Fact]
    public void LastYearsDays_DontCountTowardsThisYear()
    {
        IeDatedLine[] earlier = [new(new DateTime(2026, 11, 6), new IePayLine { SickDays = 5m })];

        Assert.False(IeSickPay.Check(Siobhan(), 5m, new DateTime(2027, 1, 4), new DateTime(2027, 1, 8), earlier, Rates).OverAllowance);
    }

    [Fact]
    public void BeforeThirteenWeeksService_Warns_WithTheDayServiceIsReached()
    {
        IeSickPayCheck early = IeSickPay.Check(Niamh(), 1m, new DateTime(2027, 4, 11), new DateTime(2027, 4, 16), [], Rates);
        IeSickPayCheck reached = IeSickPay.Check(Niamh(), 1m, new DateTime(2027, 4, 12), new DateTime(2027, 4, 16), [], Rates);

        Assert.Equal(new DateTime(2027, 4, 12), IeSickPay.ServiceCompleteOn(new DateTime(2027, 1, 11), Rates));
        Assert.True(early.BeforeService);
        Assert.False(reached.BeforeService);
        IeNote note = Assert.Single(IeSickPay.Notes("EMP-NIAMH", early));
        Assert.Equal((IeNoteKind.SickPayBeforeThirteenWeeks, false, 1m, new DateTime(2027, 4, 12)), (note.Kind, note.Blocks, note.Amount, note.Date));
    }

    [Fact]
    public void NoStartDate_GivesNoServiceWarning()
    {
        Employee employee = Siobhan();
        employee.StartDate = null;

        IeSickPayCheck check = IeSickPay.Check(employee, 1m, PayDate, PayDate, [], Rates);

        Assert.Null(check.ServiceCompleteOn);
        Assert.False(check.BeforeService);
    }
}
