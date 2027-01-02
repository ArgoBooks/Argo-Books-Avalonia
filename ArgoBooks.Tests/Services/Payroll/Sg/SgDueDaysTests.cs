using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>CPF, IR21, IR8A and directive due dates, and CPF's late payment interest, as design 4.8, 4.9, P11 and 10.1 give them.</summary>
public class SgDueDaysTests
{
    private static readonly SgCpfRates Cpf = new()
    {
        DueDayOfNextMonth = 14,
        LateInterestMonthlyPercent = 1.5m,
        LateInterestMinimum = 5m
    };

    private static readonly SgIr8aRules Ir8a = new() { DueMonth = 3, DueDay = 1 };

    private static readonly SgIr21Rules Ir21 = new() { ShortStayDays = 60, LowIncome = 21000m, NoticeMonths = 1, DirectivePayDays = 10 };

    // MOM's 2026 and 2027 public holidays, from sg-ir8a-employment.md 13.9, on the days MOM gives them.
    private static readonly List<SgPublicHoliday> Holidays =
    [
        Holiday(2026, 1, 1, "New Year's Day"),
        Holiday(2026, 2, 17, "Chinese New Year"),
        Holiday(2026, 2, 18, "Chinese New Year"),
        Holiday(2026, 3, 21, "Hari Raya Puasa"),
        Holiday(2026, 4, 3, "Good Friday"),
        Holiday(2026, 5, 1, "Labour Day"),
        Holiday(2026, 5, 27, "Hari Raya Haji"),
        Holiday(2026, 5, 31, "Vesak Day"),
        Holiday(2026, 8, 9, "National Day"),
        Holiday(2026, 11, 8, "Deepavali"),
        Holiday(2026, 12, 25, "Christmas Day"),
        Holiday(2027, 1, 1, "New Year's Day"),
        Holiday(2027, 2, 6, "Chinese New Year"),
        Holiday(2027, 2, 7, "Chinese New Year"),
        Holiday(2027, 3, 10, "Hari Raya Puasa"),
        Holiday(2027, 3, 26, "Good Friday"),
        Holiday(2027, 5, 1, "Labour Day"),
        Holiday(2027, 5, 17, "Hari Raya Haji"),
        Holiday(2027, 5, 20, "Vesak Day"),
        Holiday(2027, 8, 9, "National Day"),
        Holiday(2027, 10, 28, "Deepavali"),
        Holiday(2027, 12, 25, "Christmas Day")
    ];

    private static SgPublicHoliday Holiday(int year, int month, int day, string name) =>
        new() { Date = new DateTime(year, month, day), Name = name };

    [Theory]
    [InlineData(2026, 1, "2026-02-16")]
    [InlineData(2026, 2, "2026-03-16")]
    [InlineData(2026, 3, "2026-04-14")]
    [InlineData(2026, 4, "2026-05-14")]
    [InlineData(2026, 5, "2026-06-15")]
    [InlineData(2026, 6, "2026-07-14")]
    [InlineData(2026, 7, "2026-08-14")]
    [InlineData(2026, 8, "2026-09-14")]
    [InlineData(2026, 9, "2026-10-14")]
    [InlineData(2026, 10, "2026-11-16")]
    [InlineData(2026, 11, "2026-12-14")]
    [InlineData(2026, 12, "2027-01-14")]
    [InlineData(2027, 1, "2027-02-15")]
    [InlineData(2027, 2, "2027-03-15")]
    [InlineData(2027, 3, "2027-04-14")]
    [InlineData(2027, 4, "2027-05-14")]
    [InlineData(2027, 5, "2027-06-14")]
    [InlineData(2027, 6, "2027-07-14")]
    [InlineData(2027, 7, "2027-08-16")]
    [InlineData(2027, 8, "2027-09-14")]
    [InlineData(2027, 9, "2027-10-14")]
    [InlineData(2027, 10, "2027-11-15")]
    [InlineData(2027, 11, "2027-12-14")]
    [InlineData(2027, 12, "2028-01-14")]
    public void Cpf_is_due_on_the_14th_of_the_next_month_or_the_next_working_day(int year, int month, string due)
    {
        Assert.Equal(DateTime.Parse(due), SgDueDays.CpfDue(Cpf, new DateTime(year, month, 1), Holidays));
    }

    [Fact]
    public void December_2026_cpf_is_due_on_thursday_14_january_2027()
    {
        DateTime due = SgDueDays.CpfDue(Cpf, new DateTime(2026, 12, 1), Holidays);

        Assert.Equal(new DateTime(2027, 1, 14), due);
        Assert.Equal(DayOfWeek.Thursday, due.DayOfWeek);
    }

    [Fact]
    public void Any_day_of_the_wage_month_gives_the_same_due_date()
    {
        Assert.Equal(new DateTime(2026, 6, 15), SgDueDays.CpfDue(Cpf, new DateTime(2026, 5, 31), Holidays));
    }

    [Fact]
    public void A_public_holiday_on_the_14th_moves_the_due_date()
    {
        List<SgPublicHoliday> holidays = [Holiday(2026, 10, 14, "Holiday")];

        Assert.Equal(new DateTime(2026, 10, 15), SgDueDays.CpfDue(Cpf, new DateTime(2026, 9, 1), holidays));
    }

    [Fact]
    public void A_holiday_on_friday_the_14th_moves_the_due_date_past_the_weekend()
    {
        List<SgPublicHoliday> holidays = [Holiday(2026, 8, 14, "Holiday")];

        Assert.Equal(new DateTime(2026, 8, 17), SgDueDays.CpfDue(Cpf, new DateTime(2026, 7, 1), holidays));
    }

    [Fact]
    public void A_sunday_holiday_makes_the_next_monday_a_holiday()
    {
        List<SgPublicHoliday> holidays = [Holiday(2026, 9, 13, "Holiday")];

        Assert.Equal(new DateTime(2026, 9, 15), SgDueDays.CpfDue(Cpf, new DateTime(2026, 8, 1), holidays));
    }

    [Fact]
    public void Ir21_is_due_a_month_before_the_last_day()
    {
        Assert.Equal(new DateTime(2027, 1, 26), SgDueDays.Ir21Due(new DateTime(2027, 2, 26)));
    }

    [Fact]
    public void Ir21_for_a_last_day_past_the_end_of_the_month_before_falls_on_its_last_day()
    {
        Assert.Equal(new DateTime(2027, 2, 28), SgDueDays.Ir21Due(new DateTime(2027, 3, 31)));
    }

    [Fact]
    public void Ir8a_for_2026_is_due_on_monday_1_march_2027()
    {
        DateTime due = SgDueDays.Ir8aDue(Ir8a, 2026);

        Assert.Equal(new DateTime(2027, 3, 1), due);
        Assert.Equal(DayOfWeek.Monday, due.DayOfWeek);
    }

    [Fact]
    public void A_directive_is_paid_within_10_days()
    {
        Assert.Equal(new DateTime(2027, 2, 11), SgDueDays.DirectivePayBy(Ir21, new DateTime(2027, 2, 1)));
    }

    [Fact]
    public void Late_interest_on_cpf_example_is_28()
    {
        // CPF's example: 3,000 for October paid on 20 November is 19 days of 30.
        Assert.Equal(28m, SgDueDays.LateInterest(Cpf, 3000m, new DateTime(2026, 10, 1), new DateTime(2026, 11, 20), Holidays));
    }

    [Fact]
    public void Late_interest_on_the_sample_december_is_129()
    {
        // Design 4.9: 14,103 for December 2026 paid on 20 January 2027 is 19 days of 31.
        Assert.Equal(129m, SgDueDays.LateInterest(Cpf, 14103m, new DateTime(2026, 12, 1), new DateTime(2027, 1, 20), Holidays));
    }

    [Fact]
    public void Late_interest_is_at_least_5()
    {
        // 100 × 1.5% × 19 ÷ 31 is 0.91, so the minimum applies.
        Assert.Equal(5m, SgDueDays.LateInterest(Cpf, 100m, new DateTime(2026, 12, 1), new DateTime(2027, 1, 20), Holidays));
    }

    [Theory]
    [InlineData(2026, 12, "2027-01-04")]
    [InlineData(2026, 12, "2027-01-14")]
    [InlineData(2026, 1, "2026-02-16")]
    [InlineData(2027, 1, "2027-02-15")]
    public void Cpf_paid_by_the_due_date_draws_no_interest(int year, int month, string paidOn)
    {
        Assert.Equal(0m, SgDueDays.LateInterest(Cpf, 100m, new DateTime(year, month, 1), DateTime.Parse(paidOn), Holidays));
    }

    [Fact]
    public void A_day_after_the_moved_due_date_counts_from_the_1st()
    {
        // January 2026 is due Mon 16 Feb; paid Tue 17 Feb is 16 days of 28: 3,000 × 1.5% × 16 ÷ 28 = 25.71.
        Assert.Equal(25m, SgDueDays.LateInterest(Cpf, 3000m, new DateTime(2026, 1, 1), new DateTime(2026, 2, 17), Holidays));
    }

    [Fact]
    public void A_holiday_on_the_14th_keeps_the_next_day_on_time()
    {
        List<SgPublicHoliday> holidays = [Holiday(2026, 10, 14, "Holiday")];

        Assert.Equal(0m, SgDueDays.LateInterest(Cpf, 3000m, new DateTime(2026, 9, 1), new DateTime(2026, 10, 15), holidays));
        Assert.Equal(20m, SgDueDays.LateInterest(Cpf, 3000m, new DateTime(2026, 9, 1), new DateTime(2026, 10, 15), []));
    }

    [Fact]
    public void Each_whole_month_late_adds_one_and_a_half_percent()
    {
        // October paid on 20 December: all of November and 19 days of December's 31, 3,000 × 1.5% × (1 + 19 ÷ 31) = 72.58.
        Assert.Equal(72m, SgDueDays.LateInterest(Cpf, 3000m, new DateTime(2026, 10, 1), new DateTime(2026, 12, 20), Holidays));
    }

    [Fact]
    public void No_cpf_owed_draws_no_interest()
    {
        Assert.Equal(0m, SgDueDays.LateInterest(Cpf, 0m, new DateTime(2026, 10, 1), new DateTime(2026, 11, 20), Holidays));
    }
}
