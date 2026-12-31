using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Everything the engine needs to work out one employee's pay for one pay period.</summary>
/// <param name="Line">The pay run line being worked out, holding what was entered for the period.</param>
/// <param name="PeriodNumber">The pay period in the tax year, counted from 1, whose week or month the cumulative figures go by.</param>
/// <param name="PayDate">The day the pay is available to the employee, which decides the tax year and the PRSI rates.</param>
/// <param name="Run">The run the line belongs to.</param>
/// <param name="Rates">The edition covering the pay date.</param>
public record IePayInput(
    Employee Employee,
    PayRunLine Line,
    PayFrequency Frequency,
    int PeriodNumber,
    DateTime PayDate,
    PayRun Run,
    IePayrollRateTable Rates)
{
    /// <summary>The employer's payroll setup, which says whether it runs an occupational pension scheme.</summary>
    public IePayrollSetup Setup { get; init; } = new();

    /// <summary>This employment's recorded lines from earlier in the tax year, which the cumulative tax, USC and LPT go by.</summary>
    public IReadOnlyList<PayRunLine> EarlierThisYear { get; init; } = [];

    /// <summary>The RPN in force on the pay date; null means emergency tax.</summary>
    public IeRpn? Rpn { get; init; }

    /// <summary>The employee's AEPN entry; null when the employee isn't enrolled in MyFutureFund.</summary>
    public IeAepnEntry? Aepn { get; init; }

    /// <summary>The payroll's normal pay day for the frequency was changed this tax year or last, which rules out week 53.</summary>
    public bool PayDayChanged { get; init; }

    /// <summary>Every recorded pay of the employee with its pay date, voids and other years included, which sick days, leave, last year's debts and a new enrolment go by.</summary>
    public IReadOnlyList<IeDatedLine> EarlierLines { get; init; } = [];
}

/// <summary>What one employee's period works out to, with the notes the review step shows.</summary>
public record IePayResult(decimal GrossPay, decimal NetPay, IePayLine Ie, IReadOnlyList<IeNote> Notes);

public interface IIePayrollCalculator
{
    IePayResult Calculate(IePayInput input);

    /// <summary>Settles what goes by the whole run rather than one employee, such as a line repeated in the run, once every line is worked out.</summary>
    void SettleRun(PayRun run, IePayrollRateTable rates)
    {
    }
}

/// <summary>What a review note is about; the ones that block stop the run from being approved.</summary>
public enum IeNoteKind
{
    EmergencyTax,
    ClassSDirector,
    CompanyCarNotionalPay,
    NewLpt,
    SendByPayDate,
    TaxRefund,
    EmployerPrsiStep,
    Week53,
    PrsiRateChange,
    BelowMinimumWage,
    MyFutureFundDeadline,
    SickPayOverFiveDays,
    SickPayBeforeThirteenWeeks,
    StaleRpn,
    NoEmployerNumber,
    BadPpsnCheckLetter,
    RpnTaxYearMismatch,
    NegativeNetPay,
    GrossBelowPayForIncomeTax,
    GrossBelowPayForUsc,
    UscPayBelowTaxPay,
    EmergencyWithNoTax,
    UscOnExemptEmployee,
    MissingEmploymentId,
    RepeatedLine,
    NewEnrolment,
    BenefitShortfall,
    OwedBecomesBenefit,
    MyFutureFundShortfall,
    UnderSixteenClassM,
    PensionOverReliefLimit,
    SmallBenefitTaxed,
    RpnCeased,
    StaleAepn,

    /// <summary>Overtime hours entered for a salaried employee with neither an overtime rate nor contracted hours, so they can't be paid.</summary>
    OvertimeWithoutRate,
}

/// <summary>Something about an employee's period worth knowing before approving, or that stops approval when it blocks.</summary>
public record IeNote(IeNoteKind Kind, string EmployeeId, bool Blocks, decimal Amount = 0, DateTime? Date = null, string? Detail = null);
