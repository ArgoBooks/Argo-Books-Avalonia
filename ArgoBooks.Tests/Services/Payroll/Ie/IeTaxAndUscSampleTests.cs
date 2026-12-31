using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Ie;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Ie.IeTaxTestRpns;

namespace ArgoBooks.Tests.Services.Payroll.Ie;

/// <summary>The income tax and USC of the design's sample company, Corrib Bakehouse: weekly runs for weeks 1 to 5 and the January monthly run.</summary>
public class IeTaxAndUscSampleTests
{
    private static readonly IePayrollRateTable Rates = IeTestRates.Edition2027();

    private sealed record Pay(IeIncomeTaxResult Tax, IeUscResult Usc);

    /// <summary>One employee's weekly pays from week 1, the last one optionally the final pay.</summary>
    private static List<Pay> WeeklyPays(IeRpn rpn, decimal[] pays, bool lastIsFinal = false)
    {
        List<Pay> results = [];
        IeYearToDate yearToDate = IeYearToDate.None;
        for (int i = 0; i < pays.Length; i++)
        {
            IePayPeriod period = Weekly(i + 1);
            bool final = lastIsFinal && i == pays.Length - 1;
            IeIncomeTaxResult tax = IeIncomeTax.Calculate(new IeIncomeTaxInput(period, pays[i], rpn, true) { YearToDate = yearToDate, IsFinal = final }, Rates);
            IeUscResult usc = IeUsc.Calculate(new IeUscInput(period, pays[i], rpn) { YearToDate = yearToDate, IsFinal = final }, Rates);
            results.Add(new Pay(tax, usc));
            yearToDate = yearToDate with
            {
                PayForIncomeTax = yearToDate.PayForIncomeTax + pays[i],
                IncomeTax = yearToDate.IncomeTax + tax.Tax,
                PayForUsc = yearToDate.PayForUsc + pays[i],
                Usc = yearToDate.Usc + usc.Usc,
                UnitsUsed = tax.UnitsUsed,
            };
        }

        return results;
    }

    private static List<Pay> Siobhan() => WeeklyPays(Rpn(), [650m, 650m, 650m, 650m, 650m]);

    private static List<Pay> Darragh() => WeeklyPays(Rpn(IeTaxBasis.Week1), [372m, 372m, 372m, 372m, 372m]);

    private static List<Pay> Tomas() => WeeklyPays(Rpn(), [560m, 560m, 560m, 560m, 896m], lastIsFinal: true);

    private static Pay January(decimal payForIncomeTax, decimal payForUsc, IeRpn? rpn, DateTime? start = null)
    {
        IePayPeriod period = Monthly(1, start);
        return new Pay(
            IeIncomeTax.Calculate(new IeIncomeTaxInput(period, payForIncomeTax, rpn, true), Rates),
            IeUsc.Calculate(new IeUscInput(period, payForUsc, rpn), Rates));
    }

    [Fact]
    public void SiobhanWeek5IsCumulative()
    {
        Pay week5 = Siobhan()[4];

        Assert.Equal((3_250m, 650m, 408.70m, 241.30m, 193.04m, 48.26m),
            (week5.Tax.PayToDate, week5.Tax.GrossTax, week5.Tax.CreditsUsed, week5.Tax.TaxDue, week5.Tax.AlreadyDeducted, week5.Tax.Tax));
        Assert.Equal((51.05m, 40.84m, 10.21m), (week5.Usc.UscDue, week5.Usc.AlreadyDeducted, week5.Usc.Usc));
    }

    [Fact]
    public void DarraghOnTheWeek1BasisPaysNoTaxAndGetsNoRefund()
    {
        Pay week5 = Darragh()[4];

        Assert.Equal((74.40m, 81.74m, 0m, 0m), (week5.Tax.GrossTax, week5.Tax.CreditsUsed, week5.Tax.TaxDue, week5.Tax.Tax));
        Assert.Equal(3.98m, week5.Usc.Usc);
    }

    [Fact]
    public void TomassFinalPayGetsTheWholeWeeksFigures()
    {
        Pay final = Tomas()[4];

        Assert.Equal((3_136m, 627.20m, 218.50m, 121.04m, 97.46m),
            (final.Tax.PayToDate, final.Tax.GrossTax, final.Tax.TaxDue, final.Tax.AlreadyDeducted, final.Tax.Tax));
        Assert.Equal((47.63m, 30.94m, 16.69m), (final.Usc.UscDue, final.Usc.AlreadyDeducted, final.Usc.Usc));
    }

    // A half cent in the 0.5% band lands on alternate weeks for Tomás, so the run's USC alternates.
    [Fact]
    public void Weeks1To4TakeTheSameTaxAndAlternatingUsc()
    {
        List<Pay> siobhan = Siobhan(), darragh = Darragh(), tomas = Tomas();
        IEnumerable<int> weeks = Enumerable.Range(0, 4);

        Assert.Equal([78.52m, 78.52m, 78.52m, 78.52m], weeks.Select(w => siobhan[w].Tax.Tax + darragh[w].Tax.Tax + tomas[w].Tax.Tax));
        Assert.Equal([21.93m, 21.92m, 21.93m, 21.92m], weeks.Select(w => siobhan[w].Usc.Usc + darragh[w].Usc.Usc + tomas[w].Usc.Usc));
    }

    [Fact]
    public void Week5RunTotals()
    {
        Pay[] week5 = [Siobhan()[4], Darragh()[4], Tomas()[4]];

        Assert.Equal(145.72m, week5.Sum(p => p.Tax.Tax));
        Assert.Equal(30.88m, week5.Sum(p => p.Usc.Usc));
    }

    [Fact]
    public void Week1PaidOnNewYearsEveIsTaxedAsWeek1Of2027()
    {
        IePayPeriod thursday = IePeriods.For(PayFrequency.Weekly, new DateTime(2026, 12, 31), WeeklyFridays, LongServing);

        IeIncomeTaxResult tax = IeIncomeTax.Calculate(new IeIncomeTaxInput(thursday, 650m, Rpn(), true), Rates);

        Assert.Equal((2027, 48.26m), (thursday.TaxYear, tax.Tax));
    }

    [Fact]
    public void AoifesCarIsTaxedButHerCreditsAreAMonths()
    {
        Pay aoife = January(5_337.50m, 5_337.50m, Rpn());

        Assert.Equal((775.00m, 585.00m, 354.17m, 1_005.83m), (aoife.Tax.Bands[0].Amount, aoife.Tax.Bands[1].Amount, aoife.Tax.CreditsUsed, aoife.Tax.Tax));
        Assert.Equal(119.87m, aoife.Usc.Usc);
    }

    [Fact]
    public void CiansPrsaComesOffPayForIncomeTaxButNotUsc()
    {
        Pay cian = January(3_562.50m, 3_750m, Rpn());

        Assert.Equal((712.50m, 358.33m), (cian.Tax.GrossTax, cian.Tax.Tax));
        Assert.Equal([5.01m, 30.48m, 36.75m, 0m], cian.Usc.Bands.Select(b => b.Amount));
        Assert.Equal(72.24m, cian.Usc.Usc);
    }

    [Fact]
    public void NiamhIsOnEmergencyTaxInHerFirstMonth()
    {
        Pay niamh = January(2_142.86m, 2_142.86m, null, new DateTime(2027, 1, 11));

        Assert.Equal((IeTaxBasis.Emergency, 3_875.00m, 0m, 428.57m), (niamh.Tax.Basis, niamh.Tax.CutOffUsed, niamh.Tax.CreditsUsed, niamh.Tax.Tax));
        Assert.Equal((IeTaxBasis.Emergency, 171.43m), (niamh.Usc.Basis, niamh.Usc.Usc));
    }

    [Fact]
    public void NiamhOnACumulativeRpnWouldHavePaidLess()
    {
        Pay niamh = January(2_142.86m, 2_142.86m, Rpn(), new DateTime(2027, 1, 11));

        Assert.Equal((74.40m, 27.85m), (niamh.Tax.Tax, niamh.Usc.Usc));
    }

    [Fact]
    public void JanuaryMonthlyRunTotals()
    {
        Pay[] january =
        [
            January(5_337.50m, 5_337.50m, Rpn()),
            January(3_562.50m, 3_750m, Rpn()),
            January(2_142.86m, 2_142.86m, null, new DateTime(2027, 1, 11)),
        ];

        Assert.Equal(1_792.73m, january.Sum(p => p.Tax.Tax));
        Assert.Equal(363.54m, january.Sum(p => p.Usc.Usc));
    }
}
