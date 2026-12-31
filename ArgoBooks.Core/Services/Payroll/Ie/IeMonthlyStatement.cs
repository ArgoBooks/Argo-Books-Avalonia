using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>One frequency's share of the month: the runs counted and their tax, USC, PRSI (employee's and employer's) and LPT.</summary>
public sealed record IeStatementColumn(PayFrequency Frequency)
{
    public int Runs { get; init; }

    public decimal Tax { get; init; }

    public decimal Usc { get; init; }

    public decimal Prsi { get; init; }

    public decimal Lpt { get; init; }

    public decimal Total => Tax + Usc + Prsi + Lpt;
}

public enum IeStatementWaitingKind { NotSent, NoResponse }

/// <summary>A run with a pay date in the month whose file isn't sent, or whose response isn't imported, so the totals may not match Revenue's.</summary>
public sealed record IeStatementWaiting(string RunId, string SubmissionId, DateTime PayDate, PayFrequency Frequency, int PeriodNumber, int RunSequence, IeStatementWaitingKind Kind);

/// <summary>The month's accepted payslips totalled to check against Revenue's statement, with its dates.</summary>
public sealed record IeMonthlyStatementResult(DateTime Month)
{
    /// <summary>Weekly, fortnightly, four-weekly and monthly, as far as the month has them.</summary>
    public IReadOnlyList<IeStatementColumn> Columns { get; init; } = [];

    public decimal Tax => Columns.Sum(c => c.Tax);

    public decimal Usc => Columns.Sum(c => c.Usc);

    public decimal Prsi => Columns.Sum(c => c.Prsi);

    public decimal Lpt => Columns.Sum(c => c.Lpt);

    public decimal Total => Columns.Sum(c => c.Total);

    /// <summary>The submissions sent for the month's runs, corrections included.</summary>
    public int Submissions { get; init; }

    public IReadOnlyList<IeStatementWaiting> Waiting { get; init; } = [];

    public DateTime ReadyBy { get; init; }

    /// <summary>When the statement becomes the return unless accepted or corrected first.</summary>
    public DateTime ReturnOn { get; init; }

    public IePayRevenue PayRevenue { get; init; }

    public DateTime PayBy { get; init; }

    /// <summary>What the payment covers: the month, or the whole quarter when paid quarterly.</summary>
    public decimal ToPay { get; init; }

    public DateTime? AcceptedOn { get; init; }
}

/// <summary>The Monthly statement tab: accepted submissions totalled by pay month and frequency, the statement's dates, and Mark statement accepted (design 6.4).</summary>
public static class IeMonthlyStatement
{
    /// <summary>{0} the number of submissions, {1} the month.</summary>
    public const string FromSubmissionsSentence = "From {0} submissions with pay dates in {1}.";

    public const string ReadySentence = "Revenue's statement is ready by {0}. Check it matches these figures.";

    public const string AcceptSentence = "Accept it in ROS (Employer Services › Returns › Statement of Account) by {0}, or it becomes your return as it stands.";

    /// <summary>{0} the amount, {1} the date.</summary>
    public const string PayRosSentence = "Pay €{0} on ROS by {1}.";

    public const string PayDirectDebitSentence = "Revenue collects €{0} by Variable Direct Debit on {1}.";

    public const string PayQuarterlySentence = "Pay the quarter's €{0} on ROS by {1}.";

    /// <summary>{0} the run, such as "Weekly, week 5".</summary>
    public const string ImportFirstSentence = "Import the response for {0} first: the statement counts only what Revenue accepted.";

    public const string SendFirstSentence = "Send the {0} file to Revenue first: the statement counts only what Revenue accepted.";

    public const string AcceptedSentence = "You marked this statement accepted on {0}.";

    /// <summary>The month's statement figures from the payslips Revenue accepted or was sent, and the dates that go with them.</summary>
    /// <param name="month">Any day in the month.</param>
    /// <param name="rates">The edition for the month, whose deadlines and public holidays the dates follow.</param>
    public static IeMonthlyStatementResult For(CompanyData data, DateTime month, IePayrollRateTable rates)
    {
        DateTime first = new(month.Year, month.Month, 1);
        IePayRevenue how = data.Settings.Company.IePayroll?.PayRevenue ?? IePayRevenue.RosDebitOrCard;
        (List<IeStatementColumn> columns, int submissions, List<IeStatementWaiting> waiting) = Totals(data, first);

        decimal toPay = columns.Sum(c => c.Total);
        if (how == IePayRevenue.Quarterly)
        {
            DateTime quarter = new(first.Year, (first.Month - 1) / 3 * 3 + 1, 1);
            toPay = Enumerable.Range(0, 3).Select(i => quarter.AddMonths(i)).Sum(m => Totals(data, m).Columns.Sum(c => c.Total));
        }

        return new IeMonthlyStatementResult(first)
        {
            Columns = columns,
            Submissions = submissions,
            Waiting = waiting,
            ReadyBy = ReadyBy(first, rates.Deadlines),
            ReturnOn = ReturnOn(first, rates.Deadlines),
            PayRevenue = how,
            PayBy = PaymentDue(first, how, rates),
            ToPay = toPay,
            AcceptedOn = data.IePayrollFilings?.StatementsAccepted.FirstOrDefault(s => s.Month.Date == first)?.AcceptedOn,
        };
    }

    /// <summary>The months of the year with a pay run that stands, for the Month drop-down.</summary>
    public static IReadOnlyList<DateTime> Months(CompanyData data, int year) =>
    [
        .. data.PayRuns
            .Where(r => IePayrollService.Stands(r) && r.PayDate.Year == year && r.Lines.Any(l => l.Ie != null))
            .Select(r => new DateTime(r.PayDate.Year, r.PayDate.Month, 1))
            .Distinct()
            .Order(),
    ];

    /// <summary>Stores the day the statement was accepted in ROS, replacing an earlier one for the month.</summary>
    public static IeFilingChange MarkAccepted(CompanyData data, DateTime month, DateTime acceptedOn)
    {
        DateTime first = new(month.Year, month.Month, 1);
        return IeFilingChange.Make(data, [], records =>
        {
            records.StatementsAccepted.RemoveAll(s => s.Month.Date == first);
            records.StatementsAccepted.Add(new IeStatementAccepted { Month = first, AcceptedOn = acceptedOn.Date });
        });
    }

    /// <summary>The day Revenue's statement for the month is ready: the 5th of the next month.</summary>
    public static DateTime ReadyBy(DateTime month, IeDeadlines deadlines) => DayOfNextMonth(month, deadlines.StatementDay);

    /// <summary>The day the statement becomes the return: the 14th of the next month.</summary>
    public static DateTime ReturnOn(DateTime month, IeDeadlines deadlines) => DayOfNextMonth(month, deadlines.ReturnDay);

    /// <summary>When the month's payment is due as setup pays it: by the 23rd on ROS, on the third last working day of the next month by Variable Direct Debit, or by the 23rd of the month after the quarter.</summary>
    public static DateTime PaymentDue(DateTime month, IePayRevenue how, IePayrollRateTable rates)
    {
        DateTime first = new(month.Year, month.Month, 1);
        switch (how)
        {
            case IePayRevenue.VariableDirectDebit:
                DateTime day = first.AddMonths(2).AddDays(-1);
                int counted = 0;
                while (true)
                {
                    if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !rates.IsPublicHoliday(day) && ++counted == rates.Deadlines.DirectDebitWorkingDayFromEnd)
                        return day;
                    day = day.AddDays(-1);
                }
            case IePayRevenue.Quarterly:
                DateTime quarterEnd = new(first.Year, (first.Month - 1) / 3 * 3 + 3, 1);
                return DayOfNextMonth(quarterEnd, rates.Deadlines.RosPaymentDay);
            default:
                return DayOfNextMonth(first, rates.Deadlines.RosPaymentDay);
        }
    }

    private static (List<IeStatementColumn> Columns, int Submissions, List<IeStatementWaiting> Waiting) Totals(CompanyData data, DateTime first)
    {
        HashSet<string> accepted = IeRpnFiles.AcceptedLineItemIds(data);
        List<IeSubmission> all = data.IePayrollFilings?.Submissions ?? [];
        var waiting = new List<IeStatementWaiting>();
        var counted = new List<(PayRun Run, IePayLine Line)>();
        int submissions = 0;

        foreach (PayRun run in data.PayRuns
                     .Where(r => r.PayDate.Year == first.Year && r.PayDate.Month == first.Month && string.IsNullOrEmpty(r.VoidsPayRunId) && r.Lines.Any(l => l.Ie != null))
                     .OrderBy(r => r.PayDate)
                     .ThenBy(r => r.ApprovedAt ?? r.CreatedAt))
        {
            IePayLine head = run.Lines.First(l => l.Ie != null).Ie!;
            List<IeSubmission> files = [.. all.Where(s => s.RunId == run.Id)];
            if (run.Status == PayRunStatus.Void)
            {
                // Revenue holds a voided run's payslips until its deletion file goes, so that file is listed as waiting.
                foreach (IeSubmission deletion in files.Where(s => s.Kind == IeSubmissionKind.Deletion && s.Status == IeSubmissionStatus.FileReady))
                    waiting.Add(Wait(run, head, deletion.SubmissionId, IeStatementWaitingKind.NotSent));
                continue;
            }
            if (!IePayrollService.Stands(run))
                continue;

            if (files.All(s => s.Kind != IeSubmissionKind.Original || s.Status is IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted))
                waiting.Add(Wait(run, head, files.FirstOrDefault(s => s.Kind == IeSubmissionKind.Original)?.SubmissionId ?? string.Empty, IeStatementWaitingKind.NotSent));
            foreach (IeSubmission file in files.Where(s => s.Kind != IeSubmissionKind.Original && s.Status == IeSubmissionStatus.FileReady))
                waiting.Add(Wait(run, head, file.SubmissionId, IeStatementWaitingKind.NotSent));
            foreach (IeSubmission file in files.Where(s => s.Status == IeSubmissionStatus.SentNoResponse))
                waiting.Add(Wait(run, head, file.SubmissionId, IeStatementWaitingKind.NoResponse));
            submissions += files.Count(s => s.Status is not (IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted));

            HashSet<string> deleted = IeCorrections.SentDeletions(data, run.Id);
            counted.AddRange(run.Lines.Where(l => l.Ie != null && IeCorrections.Standing(l.Ie, accepted, deleted) != null).Select(l => (run, l.Ie!)));
        }

        PayFrequency[] order = [PayFrequency.Weekly, PayFrequency.Biweekly, PayFrequency.FourWeekly, PayFrequency.Monthly];
        List<IeStatementColumn> columns =
        [
            .. counted
                .GroupBy(c => c.Line.Frequency)
                .OrderBy(g => Array.IndexOf(order, g.Key))
                .Select(g => new IeStatementColumn(g.Key)
                {
                    Runs = g.Select(c => c.Run.Id).Distinct().Count(),
                    Tax = g.Sum(c => c.Line.Tax.Tax),
                    Usc = g.Sum(c => c.Line.Usc.Usc),
                    Prsi = g.Sum(c => c.Line.Prsi.Employee + c.Line.Prsi.Employer),
                    Lpt = g.Sum(c => c.Line.Lpt),
                }),
        ];
        return (columns, submissions, waiting);
    }

    private static IeStatementWaiting Wait(PayRun run, IePayLine head, string submissionId, IeStatementWaitingKind kind) =>
        new(run.Id, submissionId, run.PayDate.Date, head.Frequency, head.PeriodNumber, head.RunSequence, kind);

    private static DateTime DayOfNextMonth(DateTime month, int day)
    {
        DateTime next = new DateTime(month.Year, month.Month, 1).AddMonths(1);
        return new DateTime(next.Year, next.Month, Math.Min(Math.Max(day, 1), DateTime.DaysInMonth(next.Year, next.Month)));
    }
}
