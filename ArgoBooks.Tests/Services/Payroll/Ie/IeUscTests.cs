using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeTaxTestRpns;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>USC on each basis against TDM 18D-00-01, Citizens Information (research T8 to T11) and the design's rules.</summary>
public class IeUscTests
{
    private static readonly IePayrollRateTable Rates = IeTestRates.Edition2027();

    private static IeUscRates Bands2026() => new()
    {
        Bands =
        [
            new IeUscBand { UpTo = 12_012m, RatePercent = 0.5m },
            new IeUscBand { UpTo = 28_700m, RatePercent = 2m },
            new IeUscBand { UpTo = 70_044m, RatePercent = 3m },
            new IeUscBand { RatePercent = 8m },
        ],
        ExemptionLimit = 13_000m,
        ReducedRateLimit = 60_000m,
        ReducedBands = [new IeUscBand { UpTo = 12_012m, RatePercent = 0.5m }, new IeUscBand { RatePercent = 2m }],
        EmergencyPercent = 8m,
    };

    private static IeUscResult Usc(IePayPeriod period, decimal pay, IeRpn? rpn, IeYearToDate? yearToDate = null) =>
        IeUsc.Calculate(new IeUscInput(period, pay, rpn) { YearToDate = yearToDate ?? IeYearToDate.None }, Rates);

    [Fact]
    public void T8_AYearsUscOn65000()
    {
        Assert.Equal(1_482.82m, IeUsc.Yearly(65_000m, Bands2026()));
    }

    [Fact]
    public void T8_ThroughTheCumulativeBasisInMonth12()
    {
        IeRpn rpn = Rpn();
        rpn.UscRates =
        [
            new IeRateBand { Rate = 0.5m, YearlyCutOff = 12_012m },
            new IeRateBand { Rate = 2m, YearlyCutOff = 28_700m },
            new IeRateBand { Rate = 3m, YearlyCutOff = 70_044m },
            new IeRateBand { Rate = 8m },
        ];

        IeUscResult result = Usc(Monthly(12), 5_000m, rpn, new IeYearToDate(PayForUsc: 60_000m));

        Assert.Equal([60.06m, 333.76m, 1_089.00m, 0m], result.Bands.Select(b => b.Amount));
        Assert.Equal(1_482.82m, result.UscDue);
    }

    [Fact]
    public void T9_TheReducedRateWithAFullMedicalCard()
    {
        Assert.Equal(919.82m, IeUsc.Yearly(55_000m, Bands2026(), reduced: true));
    }

    [Fact]
    public void T10_AYearsUscOn50000()
    {
        Assert.Equal(1_032.82m, IeUsc.Yearly(50_000m, Bands2026()));
    }

    [Fact]
    public void T11_IncomeAtOrUnder13000PaysNoneAndAboveItPaysOnAll()
    {
        Assert.Equal(0m, IeUsc.Yearly(12_500m, Rates.Usc));
        Assert.Equal(0m, IeUsc.Yearly(13_000m, Rates.Usc));
        Assert.Equal(89.82m, IeUsc.Yearly(13_500m, Rates.Usc));
    }

    [Fact]
    public void TheReducedRateNeedsIncomeWithinItsLimit()
    {
        Assert.Equal(IeUsc.Yearly(65_000m, Bands2026()), IeUsc.Yearly(65_000m, Bands2026(), reduced: true));
    }

    [Fact]
    public void CumulativeUscWorksOnTheCutOffsToDate()
    {
        IeUscResult week5 = Usc(Weekly(5), 650m, Rpn(), new IeYearToDate(PayForUsc: 2_600m, Usc: 40.84m));

        Assert.Equal([1_155.00m, 2_913.50m, 6_735.00m, (decimal?)null], week5.Bands.Select(b => b.CutOff));
        Assert.Equal([5.78m, 35.17m, 10.10m, 0m], week5.Bands.Select(b => b.Amount));
        Assert.Equal((3_250m, 51.05m, 40.84m, 10.21m), (week5.Taxable, week5.UscDue, week5.AlreadyDeducted, week5.Usc));

        IeUscWorking working = week5.ToWorking();
        Assert.Equal((IeUscStatus.Ordinary, 4, 3_250m, 51.05m, 10.21m), (working.Status, working.Bands.Count, working.PayToDate, working.UscToDate, working.Usc));
    }

    [Fact]
    public void TheWeek1BasisWorksOnOnePeriodsCutOffs()
    {
        IeUscResult result = Usc(Weekly(5), 372m, Rpn(IeTaxBasis.Week1), new IeYearToDate(PayForUsc: 1_488m, Usc: 15.92m));

        Assert.Equal((IeTaxBasis.Week1, 372m, 3.98m), (result.Basis, result.Taxable, result.Usc));
    }

    [Fact]
    public void CumulativeUscRefundsWhenThePayToDateFalls()
    {
        IeUscResult result = Usc(Weekly(6), 0m, Rpn(), new IeYearToDate(PayForUsc: 3_250m, Usc: 51.05m));

        Assert.Equal((44.21m, -6.84m, true), (result.UscDue, result.Usc, result.IsRefund));
    }

    [Fact]
    public void EarlierEmploymentsAndFiguresFromBeforeArgoBooksCountOnTheCumulativeBasis()
    {
        IeRpn rpn = Rpn();
        rpn.PayForUscToDate = 1_300m;
        rpn.UscDeductedToDate = 20.42m;
        IeUscInput input = new(Weekly(5), 650m, rpn)
        {
            YearToDate = new IeYearToDate(PayForUsc: 650m, Usc: 10.21m),
            EarlierThisYear = new IeEarlierThisYear { TaxYear = 2027, PayForUsc = 650m, Usc = 10.21m },
        };

        IeUscResult result = IeUsc.Calculate(input, Rates);

        Assert.Equal((3_250m, 40.84m, 10.21m), (result.PayToDate, result.AlreadyDeducted, result.Usc));
    }

    [Fact]
    public void AnExemptEmployeeOnTheWeek1BasisPaysNone()
    {
        IeRpn rpn = Rpn(IeTaxBasis.Week1);
        rpn.UscStatus = IeUscStatus.Exempt;

        Assert.Equal(0m, Usc(Weekly(5), 650m, rpn, new IeYearToDate(PayForUsc: 2_600m, Usc: 40.84m)).Usc);
    }

    [Fact]
    public void AnExemptEmployeeOnTheCumulativeBasisGetsBackTheYearsUsc()
    {
        IeRpn rpn = Rpn();
        rpn.UscStatus = IeUscStatus.Exempt;
        rpn.UscDeductedToDate = 10m;

        IeUscResult result = Usc(Weekly(5), 650m, rpn, new IeYearToDate(PayForUsc: 2_600m, Usc: 40.84m));

        Assert.Equal((IeUscStatus.Exempt, 0m, -50.84m), (result.Status, result.UscDue, result.Usc));
        Assert.Empty(result.Bands);
    }

    [Fact]
    public void AnExclusionOrderLeavesUscAsNormal()
    {
        IeRpn rpn = Rpn();
        rpn.ExclusionOrder = true;

        Assert.Equal(10.21m, Usc(Weekly(1), 650m, rpn).Usc);
    }

    [Fact]
    public void EmergencyUscIsEightPercentOfAllPay()
    {
        IeUscResult result = Usc(Monthly(1, new DateTime(2027, 1, 11)), 2_142.86m, null);

        Assert.Equal((IeTaxBasis.Emergency, 171.43m), (result.Basis, result.Usc));
        Assert.Equal(80.00m, Usc(Weekly(9), 1_000m, Rpn(IeTaxBasis.Emergency)).Usc);
    }

    [Fact]
    public void TheRpnsReducedRatesApply()
    {
        IeRpn rpn = Rpn();
        rpn.UscRates = [new IeRateBand { Rate = 0.5m, YearlyCutOff = 12_012m }, new IeRateBand { Rate = 2m }];

        Assert.Equal(64.99m, Usc(Monthly(1), 4_000m, rpn).Usc);
    }

    [Fact]
    public void AnRpnWithoutUscRatesFallsBackToTheEditionsBands()
    {
        IeRpn ordinary = Rpn();
        ordinary.UscRates = [];
        IeRpn reduced = Rpn();
        reduced.UscRates = [];
        reduced.UscStatus = IeUscStatus.Reduced;

        Assert.Equal(79.74m, Usc(Monthly(1), 4_000m, ordinary).Usc);
        Assert.Equal(64.99m, Usc(Monthly(1), 4_000m, reduced).Usc);
    }

    [Fact]
    public void HolidayPayInAdvanceAddsTheCutOffsOfTheWeeksItCovers()
    {
        IeUscInput input = new(Weekly(10), 1_950m, Rpn())
        {
            YearToDate = new IeYearToDate(PayForUsc: 5_850m, Usc: 91.89m, UnitsUsed: 9),
            AdvanceWeeks = 2m,
        };

        IeUscResult result = IeUsc.Calculate(input, Rates);

        Assert.Equal([2_772.00m, 6_992.40m, 16_164.00m, (decimal?)null], result.Bands.Select(b => b.CutOff));
        Assert.Equal((122.50m, 30.61m, 12), (result.UscDue, result.Usc, result.UnitsUsed));
    }

    [Fact]
    public void Week53WorksOnOneWeeksCutOffsAndRaisesTheYearsLimits()
    {
        IeUscResult result = Usc(Weekly(53), 650m, Rpn(), new IeYearToDate(PayForUsc: 52 * 650m, Usc: 52 * 10.21m, UnitsUsed: 52));

        Assert.Equal((IeTaxBasis.Week1, 10.21m), (result.Basis, result.Usc));
        Assert.Equal((13_250m, 60_650m), (result.ExemptionLimit, result.ReducedRateLimit));

        IeUscResult week52 = Usc(Weekly(52), 650m, Rpn());
        Assert.Equal((13_000m, 60_000m), (week52.ExemptionLimit, week52.ReducedRateLimit));
    }

    [Fact]
    public void Week53RaisesTheLimitsByNoMoreThanThePay()
    {
        IeUscResult result = Usc(Weekly(53), 100m, Rpn());

        Assert.Equal((13_100m, 60_100m), (result.ExemptionLimit, result.ReducedRateLimit));
    }

    [Fact]
    public void T21_UscOnAWeeksPayOf1000()
    {
        IeUscResult result = Usc(Weekly(1), 1_000m, Rpn());

        Assert.Equal([1.16m, 7.03m, 12.52m, 0m], result.Bands.Select(b => b.Amount));
        Assert.Equal(20.71m, result.Usc);
    }

    [Fact]
    public void T22_UscOnAMonthsPayOf4000()
    {
        IeUscResult result = Usc(Monthly(1), 4_000m, Rpn());

        Assert.Equal([5.01m, 30.48m, 44.25m, 0m], result.Bands.Select(b => b.Amount));
        Assert.Equal(79.74m, result.Usc);
    }
}
