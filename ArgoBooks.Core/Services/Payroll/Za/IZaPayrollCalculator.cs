using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>Everything the engine needs to work out one South African employee's pay for one period.</summary>
/// <param name="Entries">What was typed for the employee on step 2 of the pay run.</param>
/// <param name="EarlierThisTaxYear">The employee's lines from runs that still stand with earlier pay dates in the pay date's tax year, each one a pay; a voided run and its reversal are both left out.</param>
/// <param name="EarlierThisMonth">The employee's lines from runs that still stand with earlier pay dates in the pay date's calendar month, which share UIF's monthly ceiling.</param>
/// <param name="KilometresDriven">The kilometres of the mileage trips paid back with this pay.</param>
/// <param name="KilometrePay">What those trips are paid.</param>
/// <param name="FinalPeriod">The employee's final pay on leaving, which takes the whole tax period's tax.</param>
/// <param name="Edition">The edition covering the pay date.</param>
/// <param name="EarlierEditions">The editions the tax year's earlier lines were worked with, which tell a carried-forward revision from SARS's real tables.</param>
public sealed record ZaPayInput(
    Employee Employee, ZaPayrollSetup Setup, PayFrequency Frequency,
    DateTime PeriodStart, DateTime PeriodEnd, DateTime PayDate, ZaPayEntries Entries,
    IReadOnlyList<PayRunLine> EarlierThisTaxYear, IReadOnlyList<PayRunLine> EarlierThisMonth,
    decimal KilometresDriven, decimal KilometrePay, bool FinalPeriod,
    ZaPayrollRateTable Edition, IReadOnlyList<ZaPayrollRateTable> EarlierEditions)
{
    /// <summary>Each staff loan's balance at the start of the period by loan id, for loans repaid in earlier tax years too; null works it out from <see cref="EarlierThisTaxYear"/>.</summary>
    public IReadOnlyDictionary<string, decimal>? LoanBalances { get; init; }
}

/// <summary>What one employee's pay works out to.</summary>
/// <param name="Line">The South African figures to store on the pay run line.</param>
/// <param name="Notes">The review's "Worth knowing" sentences this pay gives.</param>
public sealed record ZaPayResult(ZaPayLine Line, decimal GrossPay, decimal NetPay, IReadOnlyList<ZaPayNote> Notes);

/// <summary>One "Worth knowing" sentence: an English format from <see cref="ZaPayNotes"/> to translate, and its figures already written out as the format shows them.</summary>
public sealed record ZaPayNote(string Format, IReadOnlyList<object> Args);

public interface IZaPayrollCalculator
{
    ZaPayResult Calculate(ZaPayInput input);
}
