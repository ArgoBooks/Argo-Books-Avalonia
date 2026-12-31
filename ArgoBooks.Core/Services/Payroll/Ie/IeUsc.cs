using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What one pay's USC is worked from.</summary>
/// <param name="PayForUsc">This pay's pay for USC.</param>
/// <param name="Rpn">The RPN in force on the pay date, or null when there is none and emergency USC applies.</param>
public sealed record IeUscInput(IePayPeriod Period, decimal PayForUsc, IeRpn? Rpn)
{
    public IeYearToDate YearToDate { get; init; } = IeYearToDate.None;

    /// <summary>This employment's figures from before Argo Books, counted on the cumulative basis when their tax year is the pay's.</summary>
    public IeEarlierThisYear? EarlierThisYear { get; init; }

    /// <summary>The weeks after this period that holiday pay in advance covers, whose cut-offs the pay is given.</summary>
    public decimal AdvanceWeeks { get; init; }

    /// <summary>The employee's last pay, which never takes the weeks of holiday pay in advance.</summary>
    public bool IsFinal { get; init; }
}

/// <summary>Every figure one pay's USC came from.</summary>
/// <param name="Basis">The income tax basis USC followed.</param>
/// <param name="Taxable">The pay the bands were applied to: the year to date on the cumulative basis, this period's pay otherwise.</param>
/// <param name="UscDue">The bands' USC on the taxable pay.</param>
/// <param name="AlreadyDeducted">The USC the due USC is set against: the year's on the cumulative basis, this period's earlier pay otherwise.</param>
/// <param name="Usc">This pay's USC, negative for a refund.</param>
/// <param name="PayToDate">Pay for USC this year with this pay, earlier employments and the figures from before Argo Books included.</param>
/// <param name="UnitsUsed">The weeks or months of cut-offs the pay was given, for the next pay's year to date.</param>
/// <param name="ExemptionLimit">The yearly income at or under which no USC is due, raised for a week 53 pay.</param>
/// <param name="ReducedRateLimit">The yearly income up to which the reduced rates may apply, raised for a week 53 pay.</param>
public sealed record IeUscResult(
    IeTaxBasis Basis,
    IeUscStatus Status,
    decimal Taxable,
    IReadOnlyList<IeBandAmount> Bands,
    decimal UscDue,
    decimal AlreadyDeducted,
    decimal Usc,
    decimal PayToDate,
    int UnitsUsed,
    decimal ExemptionLimit,
    decimal ReducedRateLimit)
{
    public bool IsRefund => Usc < 0m;

    /// <summary>The working the pay line keeps, as a new object: USC to date holds the USC due on the span the pay was worked on.</summary>
    public IeUscWorking ToWorking() => new()
    {
        Status = Status,
        Bands = [.. Bands.Select(b => new IeUscBandLine { Rate = b.RatePercent, CutOff = b.CutOff, Pay = b.Pay, Amount = b.Amount })],
        PayToDate = PayToDate,
        UscToDate = UscDue,
        AlreadyDeducted = AlreadyDeducted,
        Usc = Usc,
    };
}

/// <summary>Universal Social Charge for one pay at the RPN's status, rates and cut-offs, on the same basis as income tax.</summary>
public static class IeUsc
{
    public static IeUscResult Calculate(IeUscInput input, IePayrollRateTable rates)
    {
        IePayPeriod period = input.Period;
        IeRpn? rpn = input.Rpn;
        IeTaxBasis basis = IeIncomeTax.BasisFor(rpn, period);
        IeUscStatus status = rpn?.UscStatus ?? IeUscStatus.Ordinary;
        IePeriodRounding rounding = rates.IncomeTax.PeriodRounding;
        decimal periodPay = input.YearToDate.PeriodPayForUsc + input.PayForUsc;
        decimal payToDate = (rpn?.PayForUscToDate ?? 0m) + (Earlier(input)?.PayForUsc ?? 0m) + input.YearToDate.PayForUsc + input.PayForUsc;
        int calendarUnits = Math.Max(period.CumulativeUnits, input.YearToDate.UnitsUsed);
        int advance = input.IsFinal || period.IsWeek53 ? 0 : IePeriods.AdvanceUnits(period.Frequency, input.AdvanceWeeks);
        (decimal exemption, decimal reduced) = Limits(period, periodPay, rates.Usc, rounding);

        IeUscResult Result(decimal taxable, List<IeBandAmount> bands, decimal due, decimal already, decimal usc, int units) =>
            new(basis, status, taxable, bands, due, already, usc, payToDate, units, exemption, reduced);

        if (basis == IeTaxBasis.Emergency)
        {
            List<IeBandAmount> flat = IeBands.Apply(periodPay, [(rates.Usc.EmergencyPercent, null)]);
            decimal due = flat.Sum(b => b.Amount);
            return Result(periodPay, flat, due, input.YearToDate.PeriodUsc, Math.Max(0m, due - input.YearToDate.PeriodUsc), calendarUnits);
        }

        if (basis == IeTaxBasis.Cumulative)
        {
            int units = Math.Min(calendarUnits + advance, IePeriods.UnitsInYear(period.Frequency));
            decimal already = rpn!.UscDeductedToDate + (Earlier(input)?.Usc ?? 0m) + input.YearToDate.Usc;

            // An exempt employee on the cumulative basis gets back all the USC deducted this year, earlier employments' included.
            List<IeBandAmount> bands = status == IeUscStatus.Exempt
                ? []
                : IeBands.Apply(payToDate, Points(rpn, rates.Usc, yearly => IePeriods.Cumulative(yearly, period.Frequency, units, rounding)));
            decimal due = bands.Sum(b => b.Amount);
            return Result(payToDate, bands, due, already, due - already, units);
        }

        if (status == IeUscStatus.Exempt)
        {
            return Result(periodPay, [], 0m, input.YearToDate.PeriodUsc, 0m, calendarUnits);
        }

        int weekUnits = period.UnitsPerPeriod + advance;
        List<IeBandAmount> periodBands = IeBands.Apply(periodPay, Points(rpn!, rates.Usc, yearly => IePeriods.Cumulative(yearly, period.Frequency, weekUnits, rounding)));
        decimal periodDue = periodBands.Sum(b => b.Amount);
        return Result(periodPay, periodBands, periodDue, input.YearToDate.PeriodUsc, Math.Max(0m, periodDue - input.YearToDate.PeriodUsc), calendarUnits);
    }

    /// <summary>A year's USC on total income at the edition's bands: none at or under the exemption limit, the reduced bands when asked for and the income is within their limit.</summary>
    public static decimal Yearly(decimal income, IeUscRates rates, bool reduced = false)
    {
        if (income <= rates.ExemptionLimit)
        {
            return 0m;
        }

        List<IeUscBand> bands = reduced && income <= rates.ReducedRateLimit ? rates.ReducedBands : rates.Bands;
        return IeBands.Apply(income, [.. bands.Select(b => (b.RatePercent, b.UpTo))]).Sum(b => b.Amount);
    }

    /// <summary>The RPN's USC rates for the span; an RPN without rates falls back to the edition's ordinary or reduced bands.</summary>
    private static List<(decimal Rate, decimal? CutOff)> Points(IeRpn rpn, IeUscRates rates, Func<decimal, decimal> span)
    {
        if (rpn.UscRates.Count > 0)
        {
            return IeBands.Points(rpn.UscRates, span);
        }

        List<IeUscBand> bands = rpn.UscStatus == IeUscStatus.Reduced ? rates.ReducedBands : rates.Bands;
        return [.. bands.Select(b => (b.RatePercent, b.UpTo is { } upTo ? span(upTo) : (decimal?)null))];
    }

    /// <summary>A week 53 pay raises the year's limits by one period's share, but never by more than the pay itself.</summary>
    private static (decimal Exemption, decimal Reduced) Limits(IePayPeriod period, decimal periodPay, IeUscRates rates, IePeriodRounding rounding)
    {
        if (!period.IsWeek53)
        {
            return (rates.ExemptionLimit, rates.ReducedRateLimit);
        }

        decimal pay = Math.Max(0m, periodPay);
        return (rates.ExemptionLimit + Math.Min(IePeriods.PeriodFigure(rates.ExemptionLimit, period.Frequency, rounding), pay),
            rates.ReducedRateLimit + Math.Min(IePeriods.PeriodFigure(rates.ReducedRateLimit, period.Frequency, rounding), pay));
    }

    private static IeEarlierThisYear? Earlier(IeUscInput input) =>
        input.EarlierThisYear is { } earlier && earlier.TaxYear == input.Period.TaxYear ? earlier : null;
}
