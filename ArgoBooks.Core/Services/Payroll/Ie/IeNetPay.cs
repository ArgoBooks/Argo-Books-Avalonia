using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What one pay's net pay is worked out from: the pay and every deduction, each the full amount due.</summary>
public sealed record IeNetPayInput(string EmployeeId)
{
    /// <summary>The taxable pay that is paid out, before deductions.</summary>
    public decimal CashPay { get; init; }

    /// <summary>The benefits in kind, whose tax, USC and PRSI the cash pay has to carry.</summary>
    public decimal NotionalPay { get; init; }

    /// <summary>Tax-free allowances paid with the pay, which add to net pay.</summary>
    public decimal TaxFree { get; init; }

    public decimal SalarySacrifice { get; init; }

    /// <summary>This pay's income tax, negative for a refund.</summary>
    public decimal IncomeTax { get; init; }

    /// <summary>This pay's USC, negative for a refund.</summary>
    public decimal Usc { get; init; }

    public decimal EmployeePrsi { get; init; }

    public decimal Lpt { get; init; }

    /// <summary>The employee's pension contributions.</summary>
    public decimal Pensions { get; init; }

    /// <summary>The employee's MyFutureFund contribution with any earlier shortfall taken back.</summary>
    public decimal MyFutureFund { get; init; }

    /// <summary>Deductions after tax such as a union fee or a loan repayment.</summary>
    public decimal OtherDeductions { get; init; }

    /// <summary>What the employee owes from earlier pays this year that were too small for the deductions on their benefits.</summary>
    public decimal OwedFromEarlier { get; init; }

    /// <summary>The input with the pay figures' cash pay, notional pay, tax-free allowances, salary sacrifice and other deductions.</summary>
    public static IeNetPayInput From(string employeeId, IePayFigures pay) => new(employeeId)
    {
        CashPay = pay.CashPay,
        NotionalPay = pay.NotionalPay,
        TaxFree = pay.TaxFree,
        SalarySacrifice = pay.SalarySacrifice,
        OtherDeductions = pay.OtherDeductions,
    };
}

/// <summary>One pay's net pay, what it couldn't cover and what it took back.</summary>
/// <param name="OwedByEmployee">The tax, USC, PRSI and LPT on benefits the cash pay couldn't cover, carried to later pay.</param>
/// <param name="Recovered">What this pay took back of what was owed from earlier pays.</param>
/// <param name="MyFutureFundTaken">The part of the MyFutureFund contribution net pay covered, for <see cref="IeMffContribution.ToLine"/>.</param>
/// <param name="MyFutureFundShortfall">The part it couldn't cover, sent with INPA.</param>
public sealed record IeNetPayResult(decimal NetPay, decimal OwedByEmployee, decimal Recovered, decimal MyFutureFundTaken, decimal MyFutureFundShortfall, IReadOnlyList<IeNote> Notes)
{
    /// <summary>Approval is blocked while net pay is below zero.</summary>
    public bool IsNegative => NetPay < 0m;

    public void ApplyTo(IePayLine line)
    {
        line.NetPay = NetPay;
        line.OwedByEmployee = OwedByEmployee;
        line.Recovered = Recovered;
    }
}

/// <summary>Net pay: cash pay less every deduction, taken in order when the pay can't cover them all.</summary>
public static class IeNetPay
{
    /// <summary>The employee's name and the amount carried as owed.</summary>
    public const string BenefitShortfallSentence = "{0}'s cash pay doesn't cover the tax, USC and PRSI on the benefits. The €{1} not covered is owed back and comes off later pay.";

    /// <summary>The employee's name and the part of the contribution not taken.</summary>
    public const string MyFutureFundShortfallSentence = "{0}'s net pay is €{1} short of the MyFutureFund contribution. The file sends what was taken with reason INPA, and the next pay takes the rest.";

    /// <summary>The employee's name and how far net pay is below zero.</summary>
    public const string NegativeSentence = "{0}'s net pay is €{1} below zero. Lower the deductions before approving.";

    /// <summary>Tax, USC, PRSI and LPT are taken in full, then pensions, then MyFutureFund, then other deductions, and last what is owed from earlier pays.</summary>
    public static IeNetPayResult Calculate(IeNetPayInput input)
    {
        var notes = new List<IeNote>();
        decimal left = input.CashPay - input.SalarySacrifice + input.TaxFree - input.IncomeTax - input.Usc - input.EmployeePrsi - input.Lpt;

        // Revenue still gets the full tax on benefits, so what the cash pay can't cover becomes a debt of the employee instead of a negative pay.
        decimal owed = 0m;
        if (left < 0m && input.NotionalPay > 0m)
        {
            owed = -left;
            left = 0m;
            notes.Add(new IeNote(IeNoteKind.BenefitShortfall, input.EmployeeId, Blocks: false, Amount: owed));
        }

        left -= input.Pensions;

        decimal mffDue = Math.Max(0m, input.MyFutureFund);
        decimal mffTaken = Math.Clamp(left, 0m, mffDue);
        decimal mffShortfall = mffDue - mffTaken;
        if (mffShortfall > 0m)
            notes.Add(new IeNote(IeNoteKind.MyFutureFundShortfall, input.EmployeeId, Blocks: false, Amount: mffShortfall));
        left -= mffTaken;

        left -= input.OtherDeductions;

        decimal recovered = Math.Clamp(left, 0m, Math.Max(0m, input.OwedFromEarlier));
        left -= recovered;

        if (left < 0m)
            notes.Add(new IeNote(IeNoteKind.NegativeNetPay, input.EmployeeId, Blocks: true, Amount: -left));

        return new IeNetPayResult(left, owed, recovered, mffTaken, mffShortfall, notes);
    }

    /// <summary>What the employee still owes after the lines: each line's amount carried less what it took back.</summary>
    public static decimal OwedBalance(IEnumerable<IePayLine> lines) => lines.Sum(l => l.OwedByEmployee - l.Recovered);
}
