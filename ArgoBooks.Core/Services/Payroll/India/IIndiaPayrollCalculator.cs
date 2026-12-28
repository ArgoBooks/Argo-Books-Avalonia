using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>Everything the engine needs to work out one employee's pay for one month.</summary>
/// <param name="Line">The pay run line being worked out, holding what was entered for the month.</param>
/// <param name="EarlierThisTaxYear">The employee's recorded lines from earlier pay dates in the same tax year, a voided run's and its reversal's included so they cancel out.</param>
public record IndiaPayInput(
    Employee Employee,
    PayRunLine Line,
    DateTime PayDate,
    DateTime PeriodStart,
    DateTime PeriodEnd,
    IndiaPayrollRateTable Rates,
    IReadOnlyList<PayRunLine> EarlierThisTaxYear);

/// <summary>What one employee's month works out to.</summary>
public record IndiaPayResult(
    decimal GrossPay,
    IReadOnlyList<IndiaStatutoryLine> Statutory,
    decimal NetPay);

public interface IIndiaPayrollCalculator
{
    IndiaPayResult Calculate(IndiaPayInput input);
}
