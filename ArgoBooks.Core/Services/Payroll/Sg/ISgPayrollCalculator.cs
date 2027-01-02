using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Everything the engine needs to work out one employee's pay for one wage month.</summary>
/// <param name="Line">The pay run line being worked out, holding what was entered for the month.</param>
/// <param name="WageMonth">The first day of the month the pay is for, which CPF, the funds and SDL count it toward.</param>
/// <param name="Rates">The edition covering the wage month.</param>
/// <param name="EarlierThisYear">The employee's recorded lines from earlier wage months of the year, which the AW ceiling goes by.</param>
public record SgPayInput(
    Employee Employee,
    PayRunLine Line,
    DateTime PayDate,
    DateTime WageMonth,
    SgPayrollRateTable Rates,
    IReadOnlyList<PayRunLine> EarlierThisYear)
{
    /// <summary>The employer's payroll setup: its work week, pay day and pay items.</summary>
    public SgPayrollSetup Setup { get; init; } = new();

    /// <summary>The employee's lines from other recorded runs for the same wage month, whose CPF, funds and SDL a second run takes off.</summary>
    public IReadOnlyList<PayRunLine> EarlierThisWageMonth { get; init; } = [];
}

/// <summary>What one employee's month works out to, with the notes the review step shows.</summary>
public record SgPayResult(decimal GrossPay, decimal NetPay, SgPayLine Sg, IReadOnlyList<SgNote> Notes);

public interface ISgPayrollCalculator
{
    SgPayResult Calculate(SgPayInput input);

    /// <summary>Settles the amounts worked out on the whole month rather than one employee, such as SDL's rounding, once every line of the run is worked out.</summary>
    /// <param name="earlierThisWageMonth">Lines from the other recorded runs for the same wage month.</param>
    void SettleRun(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, SgPayrollRateTable rates)
    {
    }
}

/// <summary>What a review note is about; the ones that block stop the run from being approved.</summary>
public enum SgNoteKind
{
    NewAgeBand,
    AwCeilingReached,
    PrYear,
    NoCpfForeigner,
    FundPaidDirect,
    SdlRounded,
    OvertimeOver72,
    BonusAfterMonth,
    PayDateLate,
    DeductionOverLimit,
    AwTopUp,
    ExcessCpf,
    HeldForTaxClearance,
    SdlPaidDirect,
    MissingDateOfBirth,
    MissingPrSince,
    BadIdCheckLetter,
    MissingSetup,
}

/// <summary>Something about an employee's month worth knowing before approving, or that stops approval when it blocks.</summary>
public record SgNote(SgNoteKind Kind, string EmployeeId, bool Blocks, decimal Amount = 0, DateTime? Date = null, string? Detail = null);
