using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>What one pay's Local Property Tax is worked out from.</summary>
/// <param name="Period">The pay's place in the tax year, which says how many pay periods are left.</param>
/// <param name="Rpn">The RPN in force, whose LPT for the year is spread; null means none.</param>
public sealed record IeLptInput(IePayPeriod Period, IeRpn? Rpn)
{
    /// <summary>The LPT this employment has deducted this tax year before this pay, the figure from before Argo Books and earlier runs on this pay period included.</summary>
    public decimal DeductedThisYear { get; init; }

    /// <summary>The part of <see cref="DeductedThisYear"/> taken by earlier runs on this same pay period, which this pay's share counts against.</summary>
    public decimal DeductedThisPeriod { get; init; }

    /// <summary>The employee's last pay, which takes one period's share and leaves the rest of the year's LPT to Revenue.</summary>
    public bool IsFinal { get; init; }
}

/// <summary>One pay's LPT and what it came from.</summary>
/// <param name="Yearly">The RPN's LPT for the year.</param>
/// <param name="DeductedBefore">What was deducted this year before this pay period.</param>
/// <param name="PeriodsLeft">The pay periods left in the tax year, this one included.</param>
public sealed record IeLptResult(decimal Yearly, decimal DeductedBefore, int PeriodsLeft, decimal Lpt);

/// <summary>Local Property Tax: the RPN's yearly amount less what was deducted, spread over the pay periods left, the last one taking the remainder.</summary>
public static class IeLpt
{
    /// <summary>The employee's name and this pay's LPT.</summary>
    public const string WeeklySentence = "{0}'s new RPN sets the Local Property Tax at €{1} a week.";
    public const string FortnightlySentence = "{0}'s new RPN sets the Local Property Tax at €{1} a fortnight.";
    public const string FourWeeklySentence = "{0}'s new RPN sets the Local Property Tax at €{1} every four weeks.";
    public const string MonthlySentence = "{0}'s new RPN sets the Local Property Tax at €{1} a month.";

    /// <summary>The employee's name, when a new RPN has no LPT to deduct.</summary>
    public const string StoppedSentence = "{0}'s new RPN stops the Local Property Tax.";

    public static IeLptResult Calculate(IeLptInput input)
    {
        decimal yearly = input.Rpn?.LptToDeduct ?? 0m;
        decimal before = input.DeductedThisYear - input.DeductedThisPeriod;
        int left = PeriodsLeft(input.Period);
        decimal remaining = yearly - before;
        decimal share = left <= 1 && !input.IsFinal ? remaining : Cents(remaining / left);
        decimal lpt = Math.Clamp(share - input.DeductedThisPeriod, 0m, Math.Max(0m, remaining - input.DeductedThisPeriod));
        return new IeLptResult(yearly, before, left, lpt);
    }

    /// <summary>The pay periods left in the tax year with this one: the months left, or the schedule's pay days from this one.</summary>
    public static int PeriodsLeft(IePayPeriod period)
    {
        DateTime payDay = period.NormalPayDay.Date;
        if (period.Frequency == PayFrequency.Monthly)
            return 13 - payDay.Month;
        int left = IePeriods.PayDays(period.Frequency, period.TaxYear, payDay.DayOfWeek, payDay).Count(d => d >= payDay);
        return Math.Max(1, left);
    }

    /// <summary>The LPT deducted in this employment in the tax year before this pay: the recorded lines and the figure from before Argo Books.</summary>
    public static decimal DeductedThisYear(IEnumerable<IePayLine> earlierThisYear, IeEarlierThisYear? beforeArgoBooks) =>
        earlierThisYear.Sum(l => l.Lpt) + (beforeArgoBooks?.Lpt ?? 0m);

    /// <summary>The note for an RPN whose LPT differs from the one stamped on the employee's last pay this year, or the first LPT of the year; null when nothing changed.</summary>
    /// <param name="earlierThisYear">This employment's recorded lines earlier in the tax year, oldest first.</param>
    /// <param name="lpt">This pay's LPT, which the note quotes.</param>
    public static IeNote? Note(string employeeId, IeRpn? rpn, IEnumerable<IePayLine> earlierThisYear, decimal lpt)
    {
        decimal now = rpn?.LptToDeduct ?? 0m;
        decimal? stamped = earlierThisYear.LastOrDefault(l => l.Rpn != null)?.Rpn!.LptToDeduct;
        bool changed = stamped is { } last ? last != now : now != 0m;
        return changed ? new IeNote(IeNoteKind.NewLpt, employeeId, Blocks: false, Amount: now == 0m ? 0m : lpt) : null;
    }

    /// <summary>The English sentence for a <see cref="IeNoteKind.NewLpt"/> note: by frequency, or the stopped one when its amount is nil.</summary>
    public static string Sentence(IeNote note, PayFrequency frequency) =>
        note.Amount == 0m
            ? StoppedSentence
            : frequency switch
            {
                PayFrequency.Weekly => WeeklySentence,
                PayFrequency.Biweekly => FortnightlySentence,
                PayFrequency.FourWeekly => FourWeeklySentence,
                _ => MonthlySentence,
            };

    private static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
