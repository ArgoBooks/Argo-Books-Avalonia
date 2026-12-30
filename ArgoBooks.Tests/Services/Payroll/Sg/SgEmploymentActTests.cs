using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The Employment Act's rates of pay, overtime, rest day and holiday pay, incomplete months, Part 4 cover, deduction limits and annual leave, against the design's and MOM's figures.</summary>
public class SgEmploymentActTests
{
    /// <summary>The Employment Act figures from MOM's pages (sg-ir8a-employment.md 13), so the tests don't depend on the built editions.</summary>
    internal static SgEmploymentActRates Rates() => new()
    {
        WorkmanBasicLimit = 4_500m,
        NonWorkmanBasicLimit = 2_600m,
        NonWorkmanHourlyCap = 13.60m,
        OvertimeMultiplier = 1.5m,
        HoursPerWeek = 44m,
        MonthlyOvertimeLimit = 72m,
        PayWithinDays = 7,
        OvertimePayWithinDays = 14,
        DamageLimitPercent = 25m,
        AccommodationLimitPercent = 25m,
        AdvanceLimitPercent = 25m,
        TotalDeductionLimitPercent = 50m,
        AnnualLeaveDays = [7, 8, 9, 10, 11, 12, 13, 14],
    };

    /// <summary>Basic, workman, overtime hours, the hourly basic and the overtime pay: MOM's two examples, Arjun's and Rizal's December (design 3.3 and 10.1).</summary>
    public static TheoryData<decimal, bool, decimal, decimal, decimal> OvertimeCases => new()
    {
        { 2_000m, true, 5m, 10.49m, 78.70m },
        { 2_600m, false, 2m, 13.60m, 40.80m },
        { 2_400m, true, 10m, 12.59m, 188.90m },
        { 1_800m, true, 20m, 9.44m, 283.20m },
    };

    [Theory]
    [MemberData(nameof(OvertimeCases))]
    public void OvertimeGivesMomsAndTheDesignsFigures(decimal basic, bool workman, decimal hours, decimal hourlyBasic, decimal pay)
    {
        SgEmploymentActRates ea = Rates();

        decimal hourly = SgEmploymentAct.HourlyBasic(ea, basic, workman);

        Assert.Equal(hourlyBasic, hourly);
        Assert.Equal(pay, SgEmploymentAct.OvertimePay(ea, hourly, hours));
    }

    [Fact]
    public void NonWorkmanHourlyBasicIsCappedAndAWorkmansIsNot()
    {
        SgEmploymentActRates ea = Rates();

        Assert.Equal(13.60m, SgEmploymentAct.HourlyBasic(ea, 2_600m, workman: false));
        Assert.Equal(13.60m, SgEmploymentAct.HourlyBasic(ea, 9_000m, workman: false));
        Assert.Equal(13.64m, SgEmploymentAct.HourlyBasic(ea, 2_600m, workman: true));
        Assert.Equal(10.49m, SgEmploymentAct.HourlyBasic(ea, 2_000m, workman: false));
    }

    [Fact]
    public void ChensRatesOfPayMatchHerPayTab()
    {
        Assert.Equal(20.98m, SgEmploymentAct.HourlyBasic(Rates(), 4_000m, workman: true));
        Assert.Equal(184.62m, SgEmploymentAct.DailyRate(4_000m, SgWorkWeek.FiveDays));
    }

    [Theory]
    [InlineData(SgWorkWeek.FiveDays, "184.62")]
    [InlineData(SgWorkWeek.FiveAndHalfDays, "167.83")]
    [InlineData(SgWorkWeek.SixDays, "153.85")]
    public void DailyRateDividesByTheDaysOfTheWorkWeek(SgWorkWeek week, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), SgEmploymentAct.DailyRate(4_000m, week));
    }

    [Fact]
    public void RizalsRestDayAtTheBakerysRequestForOverHalfADayIsTwoDaysBasic()
    {
        decimal daily = SgEmploymentAct.DailyRate(1_800m, SgWorkWeek.SixDays);

        Assert.Equal(69.23m, daily);
        Assert.Equal(138.46m, SgEmploymentAct.RestDayPay(daily, new SgRestDays { EmployerFull = 1m }));
    }

    [Fact]
    public void RestDayAtTheEmployeesRequestForHalfADayOrLessIsHalfADayRoundedHalfUp()
    {
        Assert.Equal(34.62m, SgEmploymentAct.RestDayPay(69.23m, new SgRestDays { EmployeeHalf = 1m }));
    }

    [Fact]
    public void RestDayPayFollowsWhoAskedAndHowLong()
    {
        Assert.Equal(69.23m, SgEmploymentAct.RestDayPay(69.23m, new SgRestDays { EmployerHalf = 1m }));
        Assert.Equal(69.23m, SgEmploymentAct.RestDayPay(69.23m, new SgRestDays { EmployeeFull = 1m }));
        Assert.Equal(311.54m, SgEmploymentAct.RestDayPay(69.23m, new SgRestDays { EmployerFull = 1m, EmployerHalf = 1m, EmployeeFull = 1m, EmployeeHalf = 1m }));
        Assert.Equal(0m, SgEmploymentAct.RestDayPay(69.23m, new SgRestDays()));
    }

    [Fact]
    public void PublicHolidayWorkedIsAnExtraDaysBasicPay()
    {
        Assert.Equal(184.62m, SgEmploymentAct.HolidayPay(184.62m, 1m));
        Assert.Equal(138.46m, SgEmploymentAct.HolidayPay(69.23m, 2m));
        Assert.Equal(0m, SgEmploymentAct.HolidayPay(69.23m, 0m));
    }

    [Fact]
    public void JoiningOnFifteenthDecember2026PaysThirteenOfTwentyThreeDays()
    {
        decimal workingDays = SgWorkCalendar.WorkingDays(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 1), SgWorkCalendarTests.Holidays(2026));
        decimal daysWorked = SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.FiveDays, DayOfWeek.Sunday, new DateTime(2026, 12, 15), new DateTime(2026, 12, 31), SgWorkCalendarTests.Holidays(2026));

        Assert.Equal(1_695.65m, SgEmploymentAct.IncompleteMonth(3_000m, workingDays, daysWorked));
    }

    [Fact]
    public void RizalsFinalFebruaryPaysTwentyThreeOfTwentyFourDays()
    {
        decimal workingDays = SgWorkCalendar.WorkingDays(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 1), SgWorkCalendarTests.Holidays(2027));
        decimal daysWorked = SgWorkCalendar.WorkingDaysBetween(SgWorkWeek.SixDays, DayOfWeek.Sunday, new DateTime(2027, 2, 1), new DateTime(2027, 2, 26), SgWorkCalendarTests.Holidays(2027));

        Assert.Equal(1_725.00m, SgEmploymentAct.IncompleteMonth(1_800m, workingDays, daysWorked));
        Assert.Equal(69.23m, SgEmploymentAct.DailyRate(1_800m, SgWorkWeek.SixDays));
    }

    [Fact]
    public void IncompleteMonthPaysTheWholeMonthAtMostAndNothingWithoutWorkingDays()
    {
        Assert.Equal(3_000m, SgEmploymentAct.IncompleteMonth(3_000m, 23m, 23m));
        Assert.Equal(3_000m, SgEmploymentAct.IncompleteMonth(3_000m, 23m, 25m));
        Assert.Equal(65.22m, SgEmploymentAct.IncompleteMonth(3_000m, 23m, 0.5m));
        Assert.Equal(0m, SgEmploymentAct.IncompleteMonth(3_000m, 23m, 0m));
        Assert.Equal(0m, SgEmploymentAct.IncompleteMonth(3_000m, 0m, 5m));
    }

    [Theory]
    [InlineData(true, false, "4500", true)]
    [InlineData(true, false, "4500.01", false)]
    [InlineData(false, false, "2600", true)]
    [InlineData(false, false, "2600.01", false)]
    [InlineData(false, true, "2000", false)]
    [InlineData(true, true, "2000", false)]
    public void Part4CoversWorkmenToFourThousandFiveHundredAndOthersToTwoThousandSixHundredButNeverManagers(bool workman, bool manager, string basic, bool covered)
    {
        decimal monthlyBasic = decimal.Parse(basic, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(covered, SgEmploymentAct.CoveredByPart4(Rates(), workman, manager, monthlyBasic));
    }

    private static SgDeduction Deduction(SgDeductionKind kind, decimal amount) => new() { Kind = kind, Name = kind.ToString(), Amount = amount };

    [Fact]
    public void DamageOverAQuarterOfPayIsFlagged()
    {
        Assert.Equal([SgNoteKind.DeductionOverLimit],
            SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Damage, 520m)], finalPay: false));
        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Damage, 500m)], finalPay: false));
    }

    [Fact]
    public void AnAdvanceInstalmentOfAQuarterOfPayIsNotFlagged()
    {
        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Advance, 500m)], finalPay: false));
        Assert.Equal([SgNoteKind.DeductionOverLimit],
            SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Advance, 520m)], finalPay: false));
    }

    [Fact]
    public void LoanInstalmentAndAccommodationOverAQuarterOfPayAreFlagged()
    {
        Assert.Equal([SgNoteKind.DeductionOverLimit],
            SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Loan, 520m)], finalPay: false));
        Assert.Equal([SgNoteKind.DeductionOverLimit],
            SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Accommodation, 520m)], finalPay: false));
        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Accommodation, 500m)], finalPay: false));
    }

    [Fact]
    public void DeductionsOverHalfOfPayAreFlaggedExceptOnAFinalPay()
    {
        IReadOnlyList<SgDeduction> deductions = [Deduction(SgDeductionKind.Damage, 500m), Deduction(SgDeductionKind.Accommodation, 500m), Deduction(SgDeductionKind.Other, 20m)];

        Assert.Equal([SgNoteKind.DeductionOverLimit], SgEmploymentAct.DeductionProblems(Rates(), 2_000m, deductions, finalPay: false));
        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, deductions, finalPay: true));
        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Other, 1_000m)], finalPay: false));
        Assert.Equal([SgNoteKind.DeductionOverLimit],
            SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Other, 1_020m)], finalPay: false));
    }

    [Fact]
    public void AbsenceAdvancesAndLoansAreLeftOutOfTheHalfOfPayLimit()
    {
        IReadOnlyList<SgDeduction> deductions =
        [
            Deduction(SgDeductionKind.Absence, 1_200m),
            Deduction(SgDeductionKind.Advance, 400m),
            Deduction(SgDeductionKind.Loan, 400m),
            Deduction(SgDeductionKind.Other, 100m),
        ];

        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, deductions, finalPay: false));
        Assert.Empty(SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [], finalPay: false));
    }

    [Fact]
    public void DamageLimitStillAppliesOnAFinalPay()
    {
        Assert.Equal([SgNoteKind.DeductionOverLimit],
            SgEmploymentAct.DeductionProblems(Rates(), 2_000m, [Deduction(SgDeductionKind.Damage, 520m)], finalPay: true));
    }

    [Theory]
    [InlineData(2026, 7, 1, 2026, 12, 31, 7)]
    [InlineData(2025, 3, 3, 2027, 1, 8, 8)]
    [InlineData(2019, 3, 3, 2026, 3, 2, 13)]
    [InlineData(2019, 3, 3, 2026, 3, 3, 14)]
    [InlineData(2000, 1, 1, 2026, 12, 31, 14)]
    [InlineData(2026, 7, 1, 2026, 6, 30, 0)]
    public void AnnualLeaveFollowsTheYearOfService(int startYear, int startMonth, int startDay, int year, int month, int day, int expected)
    {
        Assert.Equal(expected, SgEmploymentAct.AnnualLeaveDays(Rates(), new DateTime(startYear, startMonth, startDay), new DateTime(year, month, day)));
    }
}
