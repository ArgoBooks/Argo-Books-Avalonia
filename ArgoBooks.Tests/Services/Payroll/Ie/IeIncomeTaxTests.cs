using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeTaxTestRpns;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>Irish income tax on each basis against Revenue's worked examples (research T1 to T7) and the design's rules.</summary>
public class IeIncomeTaxTests
{
    private static readonly IePayrollRateTable Rates = IeTestRates.Edition2027();
    private static readonly DateTime StartedThisYear = new(2027, 1, 1);

    private static IeIncomeTaxResult Tax(IePayPeriod period, decimal pay, IeRpn? rpn, IeYearToDate? yearToDate = null, bool hasPpsn = true) =>
        IeIncomeTax.Calculate(new IeIncomeTaxInput(period, pay, rpn, hasPpsn) { YearToDate = yearToDate ?? IeYearToDate.None }, Rates);

    /// <summary>Weekly pays from week 1, each carrying the year to date into the next.</summary>
    private static List<IeIncomeTaxResult> Weeks(IeRpn rpn, params decimal[] pays)
    {
        List<IeIncomeTaxResult> results = [];
        IeYearToDate yearToDate = IeYearToDate.None;
        for (int i = 0; i < pays.Length; i++)
        {
            IeIncomeTaxResult result = Tax(Weekly(i + 1), pays[i], rpn, yearToDate);
            results.Add(result);
            yearToDate = yearToDate with { PayForIncomeTax = yearToDate.PayForIncomeTax + pays[i], IncomeTax = yearToDate.IncomeTax + result.Tax, UnitsUsed = result.UnitsUsed };
        }

        return results;
    }

    [Fact]
    public void T1_WeeklyPayAfterAPensionUnderTheNetPayArrangement()
    {
        IeIncomeTaxResult result = Tax(Weekly(1), 950m, Rpn(credits: 4_000m, cutOff: 44_000m));

        Assert.Equal([169.23m, 41.54m], result.Bands.Select(b => b.Amount));
        Assert.Equal((210.77m, 76.93m, 846.16m, 133.84m), (result.GrossTax, result.CreditsUsed, result.CutOffUsed, result.Tax));

        IeTaxWorking working = result.ToWorking();
        Assert.Equal((76.93m, 846.16m, 169.23m, 41.54m, 133.84m, false), (working.PeriodCredits, working.PeriodCutOff, working.TaxAtStandardRate, working.TaxAtHigherRate, working.Tax, working.IsRefund));
    }

    // Revenue's web pages give weekly figures; yearly figures of 52 times those make the round-up rule give them back exactly.
    [Fact]
    public void T2_WeeklyPayOverTheCutOff()
    {
        IeIncomeTaxResult result = Tax(Weekly(1), 850m, Rpn(credits: 76.92m * 52, cutOff: 846.16m * 52));

        Assert.Equal((169.23m, 1.54m, 170.77m, 93.85m), (result.Bands[0].Amount, result.Bands[1].Amount, result.GrossTax, result.Tax));
    }

    // Revenue's page divides the yearly figures (22,000 and 2,000, tax 100.00); the design rounds the week up first (26 x 846.16 and 26 x 76.93).
    [Fact]
    public void T3_CumulativeWeek26()
    {
        IeIncomeTaxResult result = Tax(Weekly(26), 1_000m, Rpn(credits: 4_000m, cutOff: 44_000m), new IeYearToDate(PayForIncomeTax: 21_500m, IncomeTax: 2_500m));

        Assert.Equal((22_500m, 22_000.16m, 2_000.18m), (result.PayToDate, result.CutOffUsed, result.CreditsUsed));
        Assert.Equal((4_400.03m, 199.94m, 2_599.79m, 99.79m), (result.Bands[0].Amount, result.Bands[1].Amount, result.TaxDue, result.Tax));
    }

    [Fact]
    public void T4_Week1BasisNeverRefunds()
    {
        List<IeIncomeTaxResult> weeks = Weeks(Rpn(IeTaxBasis.Week1, credits: 76.92m * 52, cutOff: 846.16m * 52), 400m, 850m, 250m);

        Assert.Equal([3.08m, 93.85m, 0.00m], weeks.Select(w => w.Tax));
        Assert.All(weeks, w => Assert.Equal(IeTaxBasis.Week1, w.Basis));
        Assert.Equal(0m, weeks[2].AlreadyDeducted);
    }

    [Fact]
    public void T5_ACumulativeRefundAfterAWeekWithNoPay()
    {
        List<IeIncomeTaxResult> weeks = Weeks(Rpn(credits: 110m * 52, cutOff: 807.70m * 52), 500m, 500m, 500m, 700m, 800m, 800m, 800m, 0m, 800m);

        Assert.Equal([0m, 0m, 0m, 0m, 50m, 100m, 150m, 40m, 90m], weeks.Select(w => w.TaxDue));
        Assert.Equal([0m, 0m, 0m, 0m, 50m, 50m, 50m, -110m, 50m], weeks.Select(w => w.Tax));
        Assert.True(weeks[7].IsRefund);
        Assert.True(weeks[7].ToWorking().IsRefund);
    }

    [Fact]
    public void T6_HigherCreditsMidYearAreRefundedFrom1January()
    {
        IeYearToDate twentyWeeks = new(PayForIncomeTax: 12_000m, IncomeTax: 1_200m);

        IeIncomeTaxResult week21 = Tax(Weekly(21), 600m, Rpn(credits: 72.12m * 52, cutOff: 807.70m * 52), twentyWeeks);

        Assert.Equal((1_514.52m, 2_520m, 1_005.48m, -194.52m), (week21.CreditsUsed, week21.GrossTax, week21.TaxDue, week21.Tax));
    }

    [Fact]
    public void T7_AWeekOffWithNoPayRefundsAWeeksCredits()
    {
        IeYearToDate twelveWeeks = new(PayForIncomeTax: 7_200m, IncomeTax: 516.96m);

        IeIncomeTaxResult week13 = Tax(Weekly(13), 0m, Rpn(credits: 76.92m * 52, cutOff: 846.15m * 52), twelveWeeks);

        Assert.Equal((999.96m, 440.04m, -76.92m), (week13.CreditsUsed, week13.TaxDue, week13.Tax));
    }

    [Fact]
    public void EarlierEmploymentsAndFiguresFromBeforeArgoBooksCountOnTheCumulativeBasis()
    {
        IeRpn rpn = Rpn();
        rpn.PayForIncomeTaxToDate = 2_000m;
        rpn.IncomeTaxDeductedToDate = 400m;
        IeIncomeTaxInput input = new(Weekly(5), 650m, rpn, true)
        {
            YearToDate = new IeYearToDate(PayForIncomeTax: 1_300m, IncomeTax: 96.52m),
            EarlierThisYear = new IeEarlierThisYear { TaxYear = 2027, PayForIncomeTax = 1_300m, IncomeTax = 96.52m },
        };

        IeIncomeTaxResult result = IeIncomeTax.Calculate(input, Rates);

        Assert.Equal((5_250m, 1_205.76m, 797.06m, 593.04m, 204.02m), (result.PayToDate, result.GrossTax, result.TaxDue, result.AlreadyDeducted, result.Tax));
    }

    [Fact]
    public void FiguresFromBeforeArgoBooksForAnotherYearAreLeftOut()
    {
        IeIncomeTaxInput input = new(Weekly(5), 650m, Rpn(), true)
        {
            EarlierThisYear = new IeEarlierThisYear { TaxYear = 2026, PayForIncomeTax = 30_000m, IncomeTax = 5_000m },
        };

        IeIncomeTaxResult result = IeIncomeTax.Calculate(input, Rates);

        Assert.Equal((650m, 0m), (result.PayToDate, result.AlreadyDeducted));
    }

    [Fact]
    public void TheWeek1BasisIgnoresEarlierPay()
    {
        IeRpn rpn = Rpn(IeTaxBasis.Week1);
        rpn.PayForIncomeTaxToDate = 20_000m;

        IeIncomeTaxResult result = Tax(Weekly(30), 650m, rpn, new IeYearToDate(PayForIncomeTax: 18_850m, IncomeTax: 1_399.54m));

        Assert.Equal((650m, 48.26m, 0m), (result.Taxable, result.Tax, result.AlreadyDeducted));
    }

    [Fact]
    public void ASecondRunInTheSamePeriodOnTheWeek1BasisSharesThePeriodsFigures()
    {
        IeRpn rpn = Rpn(IeTaxBasis.Week1, credits: 76.92m * 52, cutOff: 846.16m * 52);
        IeYearToDate firstRun = new(PayForIncomeTax: 400m, IncomeTax: 3.08m, PeriodPayForIncomeTax: 400m, PeriodIncomeTax: 3.08m);

        IeIncomeTaxResult bonus = Tax(Weekly(1), 450m, rpn, firstRun);

        Assert.Equal((850m, 93.85m, 90.77m), (bonus.Taxable, bonus.TaxDue, bonus.Tax));
    }

    [Fact]
    public void AZeroCreditRpnIsAppliedAsItStands()
    {
        IeIncomeTaxResult withNilCutOff = Tax(Weekly(1), 500m, Rpn(credits: 0m, cutOff: 0m));
        IeRpn higherOnly = Rpn(credits: 0m);
        higherOnly.TaxRates = [new IeRateBand { Rate = 40m }];
        IeIncomeTaxResult withOneRate = Tax(Weekly(1), 500m, higherOnly);

        Assert.Equal((IeTaxBasis.Cumulative, 200m), (withNilCutOff.Basis, withNilCutOff.Tax));
        Assert.Equal((IeTaxBasis.Cumulative, 200m), (withOneRate.Basis, withOneRate.Tax));
        Assert.Equal((0m, 200m), (withOneRate.ToWorking().TaxAtStandardRate, withOneRate.ToWorking().TaxAtHigherRate));
    }

    [Fact]
    public void AnExclusionOrderMeansNoIncomeTax()
    {
        IeRpn rpn = Rpn();
        rpn.ExclusionOrder = true;

        IeIncomeTaxResult result = Tax(Weekly(5), 650m, rpn, new IeYearToDate(PayForIncomeTax: 2_600m, IncomeTax: 193.04m));

        Assert.Equal((true, 0m, 3_250m), (result.ExclusionOrder, result.Tax, result.PayToDate));
    }

    [Fact]
    public void EmergencyTaxWithAPpsnGivesTheFirstFourWeeksACutOff()
    {
        decimal[] taxes = [.. Enumerable.Range(1, 5).Select(w => Tax(Weekly(w, StartedThisYear), 1_000m, null).Tax)];

        Assert.Equal([221.15m, 221.15m, 221.15m, 221.15m, 400.00m], taxes);
        IeIncomeTaxResult week1 = Tax(Weekly(1, StartedThisYear), 1_000m, null);
        Assert.Equal((IeTaxBasis.Emergency, 0m, 894.24m, 0m), (week1.Basis, week1.PeriodCredits, week1.PeriodCutOff, week1.CreditsUsed));
    }

    [Fact]
    public void EmergencyTaxWithoutAPpsnIsTheHigherRateOnAllPay()
    {
        IeIncomeTaxResult result = Tax(Weekly(1, StartedThisYear), 1_000m, null, hasPpsn: false);

        Assert.Equal((400.00m, 0m), (result.Tax, result.CutOffUsed));
    }

    [Fact]
    public void APpsnGivenInWeek3GivesTheCutOffFromThenWithoutReworkingEarlierWeeks()
    {
        decimal[] taxes = [.. Enumerable.Range(1, 5).Select(w => Tax(Weekly(w, StartedThisYear), 1_000m, null, hasPpsn: w >= 3).Tax)];

        Assert.Equal([400.00m, 400.00m, 221.15m, 221.15m, 400.00m], taxes);
    }

    [Fact]
    public void EmergencyWeeksCountFromTheStartDatePaidOrNot()
    {
        DateTime week10 = new(2027, 3, 8);

        Assert.Equal(221.15m, Tax(Weekly(13, week10), 1_000m, null).Tax);
        Assert.Equal(400.00m, Tax(Weekly(14, week10), 1_000m, null).Tax);
    }

    // Revenue's Employers' Guide (9.5.2, page 65) gives the cut-off to the first four fortnightly and the first two four-weekly pay days.
    [Fact]
    public void EmergencyTaxGivesFourFortnightsAndTwoFourWeekPeriodsTheirShare()
    {
        IePayDays fortnights = new() { Frequency = PayFrequency.Biweekly, On = true, FirstPayDate = StartedThisYear };
        IePayDays blocks = new() { Frequency = PayFrequency.FourWeekly, On = true, FirstPayDate = StartedThisYear };
        IeIncomeTaxResult Fortnight(int week) => Tax(IePeriods.For(PayFrequency.Biweekly, Week(week), fortnights, StartedThisYear), 2_000m, null);
        IeIncomeTaxResult Block(int week) => Tax(IePeriods.For(PayFrequency.FourWeekly, Week(week), blocks, StartedThisYear), 4_000m, null);

        Assert.Equal([442.31m, 442.31m, 442.31m, 442.31m, 800.00m], new[] { Fortnight(1), Fortnight(3), Fortnight(5), Fortnight(7), Fortnight(9) }.Select(r => r.Tax));
        Assert.Equal(1_788.48m, Fortnight(1).CutOffUsed);
        Assert.Equal([884.61m, 884.61m, 1_600.00m], new[] { Block(1), Block(5), Block(9) }.Select(r => r.Tax));
        Assert.Equal(3_576.96m, Block(1).CutOffUsed);
    }

    [Fact]
    public void AnEmergencyRpnIsTaxedOnTheEmergencyBasis()
    {
        IeIncomeTaxResult result = Tax(Monthly(2, new DateTime(2027, 1, 11)), 3_000m, Rpn(IeTaxBasis.Emergency));

        Assert.Equal((IeTaxBasis.Emergency, 1_200.00m), (result.Basis, result.Tax));
    }

    [Fact]
    public void HolidayPayInAdvanceTakesTheWeeksItCovers()
    {
        IeYearToDate nineWeeks = new(PayForIncomeTax: 5_850m, IncomeTax: 434.34m, UnitsUsed: 9);
        IeIncomeTaxInput input = new(Weekly(10), 1_950m, Rpn(), true) { YearToDate = nineWeeks, AdvanceWeeks = 2m };

        IeIncomeTaxResult week10 = IeIncomeTax.Calculate(input, Rates);

        Assert.Equal((980.88m, 10_730.88m, 579.12m, 144.78m, 12), (week10.CreditsUsed, week10.CutOffUsed, week10.TaxDue, week10.Tax, week10.UnitsUsed));

        IeYearToDate afterHoliday = new(PayForIncomeTax: 7_800m, IncomeTax: 579.12m, UnitsUsed: week10.UnitsUsed);
        Assert.Equal(0m, Tax(Weekly(11), 0m, Rpn(), afterHoliday).Tax);
        Assert.Equal(48.26m, Tax(Weekly(13), 650m, Rpn(), afterHoliday).Tax);
    }

    [Fact]
    public void HolidayPayInAdvanceOnTheWeek1BasisAddsTheWeeksFigures()
    {
        IeIncomeTaxInput input = new(Weekly(10), 1_950m, Rpn(IeTaxBasis.Week1), true) { AdvanceWeeks = 2m };

        IeIncomeTaxResult result = IeIncomeTax.Calculate(input, Rates);

        Assert.Equal((245.22m, 2_682.72m, 144.78m), (result.CreditsUsed, result.CutOffUsed, result.Tax));
    }

    [Fact]
    public void TheFinalPayNeverTakesTheWeeksOfHolidayPayInAdvance()
    {
        IeIncomeTaxInput input = new(Weekly(10), 1_950m, Rpn(), true)
        {
            YearToDate = new IeYearToDate(PayForIncomeTax: 5_850m, IncomeTax: 434.34m),
            AdvanceWeeks = 2m,
            IsFinal = true,
        };

        Assert.Equal(308.26m, IeIncomeTax.Calculate(input, Rates).Tax);
    }

    [Fact]
    public void AMonthlyLeaverGetsTheWholeMonthsFiguresForPartOfTheMonth()
    {
        IeIncomeTaxInput input = new(Monthly(3), 1_500m, Rpn(), true)
        {
            YearToDate = new IeYearToDate(PayForIncomeTax: 6_000m, IncomeTax: 491.66m),
            IsFinal = true,
        };

        IeIncomeTaxResult result = IeIncomeTax.Calculate(input, Rates);

        Assert.Equal((1_062.51m, 437.49m, -54.17m), (result.CreditsUsed, result.TaxDue, result.Tax));
    }

    [Fact]
    public void Week53IsTaxedOnTheWeek1Basis()
    {
        IeYearToDate fiftyTwoWeeks = new(PayForIncomeTax: 52 * 650m, IncomeTax: 52 * 48.26m, UnitsUsed: 52);

        IeIncomeTaxResult result = Tax(Weekly(53), 650m, Rpn(), fiftyTwoWeeks);

        Assert.Equal((IeTaxBasis.Week1, 81.74m, 894.24m, 48.26m), (result.Basis, result.CreditsUsed, result.CutOffUsed, result.Tax));
        Assert.Equal(34_450m, result.PayToDate);
    }

    [Fact]
    public void AnEmployeeNotDueWeek53StaysCumulativeAtTheYearsFigures()
    {
        IeYearToDate fiftyTwoWeeks = new(PayForIncomeTax: 52 * 650m, IncomeTax: 52 * 48.26m, UnitsUsed: 52);

        IeIncomeTaxResult result = Tax(Weekly(53, new DateTime(2027, 1, 4)), 650m, Rpn(), fiftyTwoWeeks);

        Assert.Equal((IeTaxBasis.Cumulative, 4_250.48m, 130.00m), (result.Basis, result.CreditsUsed, result.Tax));
    }

    // R-calc gives 119.43 from nearest-cent weekly figures (81.73 and 894.23); the design rounds up to 81.74 and 894.24.
    [Fact]
    public void T21_Weekly2027Week1()
    {
        IeIncomeTaxResult result = Tax(Weekly(1), 950m, Rpn());

        Assert.Equal((178.85m, 22.30m, 201.15m, 119.41m), (result.Bands[0].Amount, result.Bands[1].Amount, result.GrossTax, result.Tax));
    }

    [Fact]
    public void T22_Monthly2027Month1()
    {
        IeIncomeTaxResult result = Tax(Monthly(1), 4_000m, Rpn());

        Assert.Equal((775.00m, 50.00m, 354.17m, 470.83m), (result.Bands[0].Amount, result.Bands[1].Amount, result.CreditsUsed, result.Tax));
    }
}
