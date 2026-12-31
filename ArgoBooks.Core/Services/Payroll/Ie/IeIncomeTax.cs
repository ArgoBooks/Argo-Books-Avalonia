using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What this employment has already paid and deducted this tax year in Argo Books, before this pay.</summary>
/// <param name="PeriodPayForIncomeTax">The part of the year's pay for income tax paid earlier in this same pay period, such as by the run before a bonus run.</param>
/// <param name="PeriodIncomeTax">The income tax deducted on that earlier pay in this period.</param>
/// <param name="UnitsUsed">The most weeks or months of figures an earlier pay this year was given, which holiday pay in advance takes ahead of the calendar.</param>
public sealed record IeYearToDate(
    decimal PayForIncomeTax = 0m,
    decimal IncomeTax = 0m,
    decimal PayForUsc = 0m,
    decimal Usc = 0m,
    decimal PeriodPayForIncomeTax = 0m,
    decimal PeriodIncomeTax = 0m,
    decimal PeriodPayForUsc = 0m,
    decimal PeriodUsc = 0m,
    int UnitsUsed = 0)
{
    public static IeYearToDate None { get; } = new();
}

/// <summary>One band of income tax or USC: its rate, the cut-off it runs to (null for the top band), and the pay and amount in it.</summary>
public sealed record IeBandAmount(decimal RatePercent, decimal? CutOff, decimal Pay, decimal Amount);

/// <summary>What one pay's income tax is worked from.</summary>
/// <param name="PayForIncomeTax">This pay's pay for income tax.</param>
/// <param name="Rpn">The RPN in force on the pay date, or null when there is none and emergency tax applies.</param>
/// <param name="HasPpsn">The employee has given a PPSN, which emergency tax needs before it gives any cut-off.</param>
public sealed record IeIncomeTaxInput(IePayPeriod Period, decimal PayForIncomeTax, IeRpn? Rpn, bool HasPpsn)
{
    public IeYearToDate YearToDate { get; init; } = IeYearToDate.None;

    /// <summary>This employment's figures from before Argo Books, counted on the cumulative basis when their tax year is the pay's.</summary>
    public IeEarlierThisYear? EarlierThisYear { get; init; }

    /// <summary>The weeks after this period that holiday pay in advance covers, whose credits and cut-offs the pay is given.</summary>
    public decimal AdvanceWeeks { get; init; }

    /// <summary>The employee's last pay, which takes the whole period's figures and never the weeks of holiday pay in advance.</summary>
    public bool IsFinal { get; init; }
}

/// <summary>Every figure one pay's income tax came from.</summary>
/// <param name="Basis">The basis the pay was worked on; a week 53 pay on a cumulative RPN is on the week 1 basis.</param>
/// <param name="PeriodCredits">One period's credits from the RPN; nil under emergency tax.</param>
/// <param name="PeriodCutOff">One period's standard rate cut-off: the RPN's, or emergency tax's share of the single person cut-off.</param>
/// <param name="CreditsUsed">The credits set against the pay: to date on the cumulative basis, the period's otherwise, holiday weeks included.</param>
/// <param name="CutOffUsed">The standard rate cut-off the bands ran to, on the same span as the credits.</param>
/// <param name="Taxable">The pay the bands were applied to: the year to date on the cumulative basis, this period's pay otherwise.</param>
/// <param name="TaxDue">The bands' tax less the credits, never below zero.</param>
/// <param name="AlreadyDeducted">The tax the due tax is set against: the year's on the cumulative basis, this period's earlier pay otherwise.</param>
/// <param name="Tax">This pay's income tax, negative for a refund.</param>
/// <param name="PayToDate">Pay for income tax this year with this pay, earlier employments and the figures from before Argo Books included.</param>
/// <param name="UnitsUsed">The weeks or months of figures the pay was given, for the next pay's year to date.</param>
public sealed record IeIncomeTaxResult(
    IeTaxBasis Basis,
    bool ExclusionOrder,
    decimal PeriodCredits,
    decimal PeriodCutOff,
    decimal CreditsUsed,
    decimal CutOffUsed,
    decimal Taxable,
    IReadOnlyList<IeBandAmount> Bands,
    decimal GrossTax,
    decimal TaxDue,
    decimal AlreadyDeducted,
    decimal Tax,
    decimal PayToDate,
    int UnitsUsed)
{
    public bool IsRefund => Tax < 0m;

    /// <summary>The working the pay line keeps, as a new object: the cumulative fields hold the span the pay was worked on.</summary>
    public IeTaxWorking ToWorking() => new()
    {
        PeriodCredits = PeriodCredits,
        PeriodCutOff = PeriodCutOff,
        CumulativeCredits = CreditsUsed,
        CumulativeCutOff = CutOffUsed,
        PayToDate = PayToDate,
        TaxToDateBeforeCredits = GrossTax,
        TaxAlreadyDeducted = AlreadyDeducted,
        TaxAtStandardRate = Bands.Where(b => b.CutOff is not null).Sum(b => b.Amount),
        TaxAtHigherRate = Bands.Where(b => b.CutOff is null).Sum(b => b.Amount),
        Tax = Tax,
        IsRefund = IsRefund,
    };
}

/// <summary>Irish income tax for one pay on the cumulative, week 1 or emergency basis, from the RPN's yearly figures.</summary>
public static class IeIncomeTax
{
    /// <summary>The basis a pay is worked on, which USC follows too: emergency without an RPN or with an emergency RPN, week 1 for a week 53 pay, otherwise the RPN's.</summary>
    public static IeTaxBasis BasisFor(IeRpn? rpn, IePayPeriod period)
    {
        if (rpn is null || rpn.Basis == IeTaxBasis.Emergency)
        {
            return IeTaxBasis.Emergency;
        }

        return period.IsWeek53 ? IeTaxBasis.Week1 : rpn.Basis;
    }

    public static IeIncomeTaxResult Calculate(IeIncomeTaxInput input, IePayrollRateTable rates)
    {
        IePayPeriod period = input.Period;
        IeRpn? rpn = input.Rpn;
        IeTaxBasis basis = BasisFor(rpn, period);
        decimal payToDate = PayToDate(input);

        if (rpn is { ExclusionOrder: true })
        {
            return new IeIncomeTaxResult(basis, true, 0m, 0m, 0m, 0m, 0m, [], 0m, 0m, 0m, 0m, payToDate, period.CumulativeUnits);
        }

        int advance = input.IsFinal || period.IsWeek53 ? 0 : IePeriods.AdvanceUnits(period.Frequency, input.AdvanceWeeks);
        return basis switch
        {
            IeTaxBasis.Emergency => Emergency(input, rates, advance, payToDate),
            IeTaxBasis.Cumulative => Cumulative(input, rpn!, rates, advance, payToDate),
            _ => Week1(input, rpn!, rates, advance, payToDate),
        };
    }

    private static IeIncomeTaxResult Cumulative(IeIncomeTaxInput input, IeRpn rpn, IePayrollRateTable rates, int advance, decimal payToDate)
    {
        IePayPeriod period = input.Period;
        IePeriodRounding rounding = rates.IncomeTax.PeriodRounding;
        int units = Math.Min(Math.Max(period.CumulativeUnits, input.YearToDate.UnitsUsed) + advance, IePeriods.UnitsInYear(period.Frequency));

        decimal credits = IePeriods.Cumulative(rpn.YearlyTaxCredits, period.Frequency, units, rounding);
        List<IeBandAmount> bands = IeBands.Apply(payToDate, TaxPoints(rpn, rates, yearly => IePeriods.Cumulative(yearly, period.Frequency, units, rounding)));
        decimal gross = bands.Sum(b => b.Amount);
        decimal due = Math.Max(0m, gross - credits);
        decimal already = rpn.IncomeTaxDeductedToDate + (Earlier(input)?.IncomeTax ?? 0m) + input.YearToDate.IncomeTax;

        return new IeIncomeTaxResult(IeTaxBasis.Cumulative, false,
            IePeriods.PeriodFigure(rpn.YearlyTaxCredits, period.Frequency, rounding),
            IePeriods.PeriodFigure(rpn.YearlyStandardRateCutOff, period.Frequency, rounding),
            credits, StandardCutOff(bands), payToDate, bands, gross, due, already, due - already, payToDate, units);
    }

    private static IeIncomeTaxResult Week1(IeIncomeTaxInput input, IeRpn rpn, IePayrollRateTable rates, int advance, decimal payToDate)
    {
        IePayPeriod period = input.Period;
        IePeriodRounding rounding = rates.IncomeTax.PeriodRounding;
        int units = period.UnitsPerPeriod + advance;

        decimal credits = IePeriods.Cumulative(rpn.YearlyTaxCredits, period.Frequency, units, rounding);
        decimal taxable = input.YearToDate.PeriodPayForIncomeTax + input.PayForIncomeTax;
        List<IeBandAmount> bands = IeBands.Apply(taxable, TaxPoints(rpn, rates, yearly => IePeriods.Cumulative(yearly, period.Frequency, units, rounding)));
        decimal gross = bands.Sum(b => b.Amount);
        decimal due = Math.Max(0m, gross - credits);
        decimal already = input.YearToDate.PeriodIncomeTax;

        return new IeIncomeTaxResult(IeTaxBasis.Week1, false,
            IePeriods.PeriodFigure(rpn.YearlyTaxCredits, period.Frequency, rounding),
            IePeriods.PeriodFigure(rpn.YearlyStandardRateCutOff, period.Frequency, rounding),
            credits, StandardCutOff(bands), taxable, bands, gross, due, already, Math.Max(0m, due - already), payToDate,
            Math.Max(period.CumulativeUnits, input.YearToDate.UnitsUsed));
    }

    /// <summary>Each period of the employment stands alone: the first few get one period's share of the single person cut-off with no credits, every later one the higher rate on all pay.</summary>
    private static IeIncomeTaxResult Emergency(IeIncomeTaxInput input, IePayrollRateTable rates, int advance, decimal payToDate)
    {
        IePayPeriod period = input.Period;
        IeIncomeTaxRates taxRates = rates.IncomeTax;
        int perPeriod = period.UnitsPerPeriod;
        IeRateFrequency? frequency = IeRateFrequencies.Of(period.Frequency);
        int limit = frequency is { } f ? taxRates.EmergencyPeriodsWithCutOff(f) * perPeriod : 0;

        int first = (period.EmploymentPeriod - 1) * perPeriod + 1;
        int last = period.EmploymentPeriod * perPeriod + advance;
        int unitsWithCutOff = input.HasPpsn ? Math.Max(0, Math.Min(last, limit) - first + 1) : 0;
        decimal unit = IePeriods.Unit(taxRates.SinglePersonCutOff, period.Frequency, taxRates.PeriodRounding);
        decimal cutOff = unit * unitsWithCutOff;
        decimal periodCutOff = input.HasPpsn && period.EmploymentPeriod * perPeriod <= limit ? unit * perPeriod : 0m;

        decimal taxable = input.YearToDate.PeriodPayForIncomeTax + input.PayForIncomeTax;
        List<IeBandAmount> bands = IeBands.Apply(taxable, [(taxRates.StandardRatePercent, cutOff), (taxRates.HigherRatePercent, null)]);
        decimal gross = bands.Sum(b => b.Amount);
        decimal already = input.YearToDate.PeriodIncomeTax;

        return new IeIncomeTaxResult(IeTaxBasis.Emergency, false, 0m, periodCutOff, 0m, cutOff, taxable, bands, gross, gross, already,
            Math.Max(0m, gross - already), payToDate, Math.Max(period.CumulativeUnits, input.YearToDate.UnitsUsed));
    }

    /// <summary>The RPN's rates with their cut-offs for the span; an RPN without rates is charged at the edition's rates with its own cut-off, which is nil on a zero-credit RPN.</summary>
    private static List<(decimal Rate, decimal? CutOff)> TaxPoints(IeRpn rpn, IePayrollRateTable rates, Func<decimal, decimal> span)
    {
        if (rpn.TaxRates.Count == 0)
        {
            return [(rates.IncomeTax.StandardRatePercent, span(rpn.YearlyStandardRateCutOff)), (rates.IncomeTax.HigherRatePercent, null)];
        }

        return IeBands.Points(rpn.TaxRates, span);
    }

    private static decimal StandardCutOff(List<IeBandAmount> bands) => bands.Count > 1 ? bands[0].CutOff ?? 0m : 0m;

    private static decimal PayToDate(IeIncomeTaxInput input) =>
        (input.Rpn?.PayForIncomeTaxToDate ?? 0m) + (Earlier(input)?.PayForIncomeTax ?? 0m) + input.YearToDate.PayForIncomeTax + input.PayForIncomeTax;

    private static IeEarlierThisYear? Earlier(IeIncomeTaxInput input) =>
        input.EarlierThisYear is { } earlier && earlier.TaxYear == input.Period.TaxYear ? earlier : null;
}

/// <summary>Applies income tax or USC bands to an amount, each band's amount rounded half up to the cent before they are added.</summary>
internal static class IeBands
{
    public static List<IeBandAmount> Apply(decimal pay, IReadOnlyList<(decimal Rate, decimal? CutOff)> points)
    {
        List<IeBandAmount> bands = [];
        decimal lower = 0m;
        for (int i = 0; i < points.Count; i++)
        {
            (decimal rate, decimal? cutOff) = points[i];
            decimal? upper = i == points.Count - 1 ? null : cutOff;
            decimal top = upper ?? Math.Max(pay, lower);
            decimal inBand = Math.Max(0m, Math.Min(pay, top) - lower);
            bands.Add(new IeBandAmount(rate, upper, inBand, Round(inBand * rate / 100m)));
            lower = Math.Max(lower, top);
        }

        return bands;
    }

    /// <summary>An RPN's rates with each yearly cut-off turned into the span's by the given rule; the top rate is open.</summary>
    public static List<(decimal Rate, decimal? CutOff)> Points(IReadOnlyList<IeRateBand> rates, Func<decimal, decimal> span) =>
        [.. rates.Select((r, i) => (r.Rate, i == rates.Count - 1 || r.YearlyCutOff is null ? (decimal?)null : span(r.YearlyCutOff.Value)))];

    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
