using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Everything the engine needs to work out one employee's pay for one month.</summary>
/// <param name="Line">The pay run line being worked out, holding what was entered for the month.</param>
/// <param name="Rates">The edition covering the wage month, which PF, ESI, Professional Tax and the welfare fund go by.</param>
/// <param name="EarlierThisTaxYear">The employee's recorded lines from earlier pay dates in the pay date's tax year, which salary TDS goes by, a voided run's and its reversal's included so they cancel out.</param>
public record IndiaPayInput(
    Employee Employee,
    PayRunLine Line,
    DateTime PayDate,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    IndiaPayrollRateTable Rates,
    IReadOnlyList<PayRunLine> EarlierThisTaxYear)
{
    /// <summary>The employer's payroll setup: its programs, salary components and how days without pay are taken off.</summary>
    public IndiaPayrollSetup Setup { get; init; } = new();

    /// <summary>The most people the business employed in each state in any month of the twelve to this one, for the welfare funds' headcount tests.</summary>
    public IReadOnlyDictionary<string, int> StaffByState { get; init; } = new Dictionary<string, int>();

    /// <summary>The edition covering the pay date where it isn't <see cref="Rates"/>, as for March's wages paid in April.</summary>
    public IndiaPayrollRateTable? PayDateRates { get; init; }

    /// <summary>The employee's recorded lines for the wage month's tax year up to the wage month, where they aren't <see cref="EarlierThisTaxYear"/>.</summary>
    public IReadOnlyList<PayRunLine>? EarlierThisWageYear { get; init; }

    /// <summary>The edition salary TDS goes by, since tax on salary is deducted at the rates of the year it is paid in.</summary>
    public IndiaPayrollRateTable TdsRates => PayDateRates ?? Rates;

    /// <summary>The earlier lines PF, ESI, Professional Tax and the welfare fund count, which go by the year the wages are for.</summary>
    public IReadOnlyList<PayRunLine> EarlierInWageYear => EarlierThisWageYear ?? EarlierThisTaxYear;
}

/// <summary>What one employee's month works out to.</summary>
public record IndiaPayResult(
    decimal GrossPay,
    IReadOnlyList<IndiaStatutoryLine> Statutory,
    decimal NetPay)
{
    /// <summary>The month's pay by component, with its days and Code wages; null when the calculator doesn't break pay down.</summary>
    public IndiaWageBreakdown? Wages { get; init; }
}

public interface IIndiaPayrollCalculator
{
    IndiaPayResult Calculate(IndiaPayInput input);

    /// <summary>Settles the amounts worked out on the whole month rather than one employee, once every line of the run is worked out.</summary>
    /// <param name="earlierThisWageMonth">Lines from the other recorded runs for the same wage month, such as a final settlement paid earlier in it.</param>
    void SettleRun(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, IndiaPayrollRateTable rates)
    {
    }
}
