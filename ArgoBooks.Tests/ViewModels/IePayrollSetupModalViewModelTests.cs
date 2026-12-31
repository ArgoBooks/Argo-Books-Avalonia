using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>Irish payroll setup (design IE2): the employer registration number, pay days with their week 53 lines, how Revenue and NAERSA are sent and paid, and saving with undo.</summary>
public class IePayrollSetupModalViewModelTests : ModalViewModelTestBase
{
    public IePayrollSetupModalViewModelTests()
    {
        IeSampleCompany.Fill(Company, withRuns: false);
        Company.Settings.Company.IePayroll = null;
    }

    private IePayrollSetup Saved => Company.Settings.Company.IePayroll!;

    private static IePayrollSetupModalViewModel Open()
    {
        var setup = new IePayrollSetupModalViewModel(IeSampleCompany.AsOf);
        setup.Open();
        return setup;
    }

    [Fact]
    public void ANewSetupAsksForTheEmployerNumberAndTurnsOnTheFrequenciesTheStaffArePaidOn()
    {
        var setup = Open();

        Assert.True(setup.IsOpen);
        Assert.Equal(["Add your employer registration number."], setup.Missing);
        Assert.True(setup.WeeklyOn);
        Assert.Equal(4, setup.WeeklyDayIndex);
        Assert.False(setup.FortnightlyOn);
        Assert.False(setup.FourWeeklyOn);
        Assert.True(setup.MonthlyOn);
        Assert.Equal((int)IeMonthlyPayDay.LastFriday, setup.MonthlyRuleIndex);
        Assert.False(setup.CanConnectToRos);
        Assert.Equal("Connect Argo Books to ROS (coming later)", setup.ConnectToRosText);
        Assert.False(setup.HasChanges);
    }

    [Fact]
    public void AFridayPayrollIn2027SaysWhenWeek53IsPaid()
    {
        var setup = Open();

        Assert.Equal("2027 has 53 Fridays: week 53 is paid on Friday 31 December 2027.", setup.Week53Line);

        setup.WeeklyDayIndex = 0;
        Assert.Equal(string.Empty, setup.Week53Line);

        setup.WeeklyDayIndex = 4;
        setup.WeeklyOn = false;
        Assert.Equal(string.Empty, setup.Week53Line);
    }

    [Fact]
    public void AFortnightlyOrFourWeeklyCycleThatGivesTheYearAnExtraPayDaySaysSo()
    {
        var setup = Open();

        setup.FortnightlyOn = true;
        setup.FortnightlyFirstPayDate = new DateTimeOffset(new DateTime(2027, 1, 1));
        setup.FourWeeklyOn = true;
        setup.FourWeeklyFirstPayDate = new DateTimeOffset(new DateTime(2027, 1, 1));

        Assert.Equal("2027 has 27 fortnightly pay days: the 27th, in week 53, is paid on Friday 31 December 2027.", setup.FortnightlyWeek53Line);
        Assert.Equal("2027 has 14 four-weekly pay days: the 14th, in week 53, is paid on Friday 31 December 2027.", setup.FourWeeklyWeek53Line);

        setup.FortnightlyFirstPayDate = new DateTimeOffset(new DateTime(2027, 1, 8));
        Assert.Equal(string.Empty, setup.FortnightlyWeek53Line);
    }

    [Theory]
    [InlineData("123456T", "An employer registration number is 7 digits and 1 or 2 letters, like 1234567FA.")]
    [InlineData("1234567FB", "The check letter doesn't match the digits. Check it against your registration letter.")]
    public void AWrongEmployerNumberIsRefused(string number, string error)
    {
        var setup = Open();
        setup.EmployerNumber = number;

        setup.SaveCommand.Execute(null);

        Assert.Equal(error, setup.EmployerNumberError);
        Assert.True(setup.IsOpen);
        Assert.Null(Company.Settings.Company.IePayroll);
    }

    [Fact]
    public void AFortnightlyPayrollNeedsItsFirstPayDate()
    {
        var setup = Open();
        setup.EmployerNumber = "1234567FA";
        setup.FortnightlyOn = true;

        setup.SaveCommand.Execute(null);

        Assert.Equal("Pick the first pay date, so the later ones can be counted from it.", setup.FortnightlyError);
        Assert.True(setup.IsOpen);
    }

    [Fact]
    public void SavingStoresTheSetupAndUndoPutsBackWhatWasThere()
    {
        var setup = Open();
        int saved = 0;
        setup.SetupSaved += (_, _) => saved++;
        setup.EmployerNumber = " 1234567 fa ";
        setup.AgentTain = "1234567";
        setup.FourWeeklyOn = true;
        setup.FourWeeklyFirstPayDate = new DateTimeOffset(new DateTime(2027, 1, 7));
        setup.MonthlyRuleIndex = (int)IeMonthlyPayDay.DayOfMonth;
        setup.DayOfMonthIndex = 27;
        setup.PayRevenueIndex = (int)IePayRevenue.VariableDirectDebit;
        setup.ContributionsIndex = (int)IeMffSending.TypeIntoPortal;
        setup.PayNaersaIndex = (int)IePayNaersa.Card;
        setup.ErrTimingIndex = (int)IeErrTiming.EachPaymentDate;
        setup.HasOccupationalScheme = true;

        setup.SaveCommand.Execute(null);

        Assert.False(setup.IsOpen);
        Assert.Equal(1, saved);
        Assert.Equal("1234567FA", Saved.EmployerRegistrationNumber);
        Assert.Equal("1234567", Saved.AgentTain);
        Assert.Equal(DayOfWeek.Friday, Saved.PayDaysFor(PayFrequency.Weekly)!.Weekday);
        Assert.True(Saved.PayDaysFor(PayFrequency.Weekly)!.On);
        Assert.False(Saved.PayDaysFor(PayFrequency.Biweekly)!.On);
        IePayDays fourWeekly = Saved.PayDaysFor(PayFrequency.FourWeekly)!;
        Assert.True(fourWeekly.On);
        Assert.Equal(new DateTime(2027, 1, 7), fourWeekly.FirstPayDate);
        Assert.Equal(DayOfWeek.Thursday, fourWeekly.Weekday);
        Assert.Equal(IeMonthlyPayDay.DayOfMonth, Saved.PayDaysFor(PayFrequency.Monthly)!.MonthlyRule);
        Assert.Equal(28, Saved.PayDaysFor(PayFrequency.Monthly)!.DayOfMonth);
        Assert.Equal(IeSendPayroll.UploadFiles, Saved.SendPayroll);
        Assert.Equal(IePayRevenue.VariableDirectDebit, Saved.PayRevenue);
        Assert.Equal(IeMffSending.TypeIntoPortal, Saved.MffSending);
        Assert.Equal(IePayNaersa.Card, Saved.PayNaersa);
        Assert.Equal(IeErrTiming.EachPaymentDate, Saved.ErrTiming);
        Assert.True(Saved.HasOccupationalScheme);

        Undo();

        Assert.Equal(string.Empty, Saved.EmployerRegistrationNumber);
        Assert.Empty(Saved.PayDays);
        Assert.False(Saved.HasOccupationalScheme);
        Assert.Equal(2, saved);

        Redo();

        Assert.Equal("1234567FA", Saved.EmployerRegistrationNumber);
        Assert.Equal(IePayRevenue.VariableDirectDebit, Saved.PayRevenue);
        Assert.Equal(3, saved);
    }

    [Fact]
    public void UndoKeepsTheNextEmploymentIdAnotherWindowGaveOut()
    {
        var setup = Open();
        setup.EmployerNumber = "1234567FA";
        setup.SaveCommand.Execute(null);
        Saved.NextEmploymentId = 9;

        Undo();

        Assert.Equal(string.Empty, Saved.EmployerRegistrationNumber);
        Assert.Equal(9, Saved.NextEmploymentId);
    }

    [Fact]
    public void ReopeningShowsWhatWasSaved()
    {
        var setup = Open();
        setup.EmployerNumber = "1234567FA";
        setup.WeeklyDayIndex = 3;
        setup.ErrTimingIndex = 1;
        setup.SaveCommand.Execute(null);

        setup.Open();

        Assert.Equal("1234567FA", setup.EmployerNumber);
        Assert.Equal(3, setup.WeeklyDayIndex);
        Assert.Equal(1, setup.ErrTimingIndex);
        Assert.Empty(setup.Missing);
        Assert.False(setup.HasChanges);
    }
}
