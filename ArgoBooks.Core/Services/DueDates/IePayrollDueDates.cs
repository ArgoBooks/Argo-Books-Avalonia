using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.DueDates;

/// <summary>Irish payroll's dates to send and pay by: each pay run's submission, corrections, the monthly statement, Revenue's payment, MyFutureFund by 18:30, pension providers, Enhanced Reporting, and a leave date for casual staff not paid for three months.</summary>
public sealed class IePayrollDueDates(IePayrollRateService? rates = null) : IDueDateProvider
{
    /// <summary>The Revenue submissions window on its Payroll submissions tab, which the hub registers an opener for.</summary>
    public const string SubmissionsOpens = "ie-payroll-submissions";

    /// <summary>The Revenue submissions window on its Monthly statement tab, where payments are recorded.</summary>
    public const string StatementOpens = "ie-payroll-statement";

    /// <summary>The MyFutureFund window.</summary>
    public const string MyFutureFundOpens = "ie-payroll-myfuturefund";

    /// <summary>The Leaving window; the row's id ends with a colon and the employee's id.</summary>
    public const string LeavingOpens = "ie-payroll-leaving";

    /// <summary>The start of the ids of the casual staff rows, followed by the employee's id.</summary>
    public const string CasualPrefix = "payroll-ie:casual:";

    private const string Prefix = "payroll-ie:";

    /// <summary>Revenue's guide asks for a casual employee's leave date once they go three months without pay.</summary>
    private const int CasualMonths = 3;

    public string Id => "payroll-ie";

    public IEnumerable<DueDateKind> KindsFor(CompanyData data) => PayrollRegions.For(data) == PayrollRegion.Ireland ? [DueDateKind.Payroll] : [];

    public IEnumerable<DueDateItem> DueDates(DueDateQuery query)
    {
        if ((query.Kind is { } kind && kind != DueDateKind.Payroll) || PayrollRegions.For(query.Data) != PayrollRegion.Ireland)
            return [];

        IePayrollRateService service = rates ?? IePayrollRateService.Shared;
        return [.. Submissions(query), .. Corrections(query, service), .. Statements(query, service), .. Payments(query, service), .. EnhancedReporting(query, service), .. Casual(query)];
    }

    private static IEnumerable<DueDateItem> Submissions(DueDateQuery query)
    {
        CompanyData data = query.Data;
        foreach (PayRun run in data.PayRuns.Where(r => IePayrollService.Stands(r) && IsIrish(r) && r.PayDate.Date <= query.Until))
        {
            IeSubmission? original = IePayrollSubmissionFile.Original(data, run.Id);
            yield return new DueDateItem
            {
                Id = Prefix + "submission:" + run.Id,
                Date = run.PayDate.Date,
                Kind = DueDateKind.Payroll,
                What = Tr("Send the {0} payroll to Revenue", RunName(run)),
                For = PayOf(run.PayDate),
                Task = DueDateTask.File,
                IsReady = true,
                DoneOn = SentOn(original),
                Opens = SubmissionsOpens,
            };
        }
    }

    private static IEnumerable<DueDateItem> Corrections(DueDateQuery query, IePayrollRateService service)
    {
        CompanyData data = query.Data;
        foreach (IeSubmission submission in data.IePayrollFilings?.Submissions ?? [])
        {
            if (submission.Kind == IeSubmissionKind.Original || submission.Status == IeSubmissionStatus.Deleted
                || data.PayRuns.FirstOrDefault(r => r.Id == submission.RunId) is not { } run || !IsIrish(run))
                continue;

            // A deletion is due the day it is made, and a correction by the return day, when the month's statement becomes the return.
            bool deletion = submission.Kind == IeSubmissionKind.Deletion;
            DateTime returnOn = IeMonthlyStatement.ReturnOn(run.PayDate, IeRemittances.EditionFor(service, run.PayDate).Deadlines);
            DateTime date = deletion || submission.MadeAt.Date > returnOn ? submission.MadeAt.Date : returnOn;
            if (date > query.Until)
                continue;

            yield return new DueDateItem
            {
                Id = Prefix + "correction:" + submission.SubmissionId,
                Date = date,
                Kind = DueDateKind.Payroll,
                What = deletion ? Tr("Send the deletion for the {0} payroll to Revenue", RunName(run)) : Tr("Send the correction for the {0} payroll to Revenue", RunName(run)),
                For = PayOf(run.PayDate),
                Task = DueDateTask.File,
                IsReady = true,
                DoneOn = SentOn(submission),
                Opens = SubmissionsOpens,
            };
        }
    }

    private static IEnumerable<DueDateItem> Statements(DueDateQuery query, IePayrollRateService service)
    {
        CompanyData data = query.Data;
        IEnumerable<DateTime> months = data.PayRuns
            .Where(r => IePayrollService.Stands(r) && IsIrish(r))
            .Select(r => new DateTime(r.PayDate.Year, r.PayDate.Month, 1))
            .Distinct()
            .Order();
        foreach (DateTime month in months)
        {
            IeDeadlines deadlines = IeRemittances.EditionFor(service, month).Deadlines;
            DateTime returnOn = IeMonthlyStatement.ReturnOn(month, deadlines);
            if (returnOn > query.Until)
                continue;

            // A statement nobody accepts becomes the return on its return day, so nothing is left to do after it.
            DateTime? accepted = data.IePayrollFilings?.StatementsAccepted.FirstOrDefault(s => s.Month.Date == month)?.AcceptedOn.Date;
            yield return new DueDateItem
            {
                Id = Prefix + "statement:" + month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                Date = returnOn,
                Kind = DueDateKind.Payroll,
                What = Tr("Check and accept {0}'s Revenue statement", DueText.Month(month)),
                For = PayOf(month),
                Task = DueDateTask.File,
                IsReady = query.Today.Date >= IeMonthlyStatement.ReadyBy(month, deadlines),
                DoneOn = accepted ?? (query.Today.Date > returnOn ? returnOn : null),
                Opens = StatementOpens,
            };
        }
    }

    private static IEnumerable<DueDateItem> Payments(DueDateQuery query, IePayrollRateService service)
    {
        CompanyData data = query.Data;
        IePayrollSetup? setup = data.Settings.Company.IePayroll;
        foreach (int year in PaidYears(data).Where(y => y <= query.Until.Year))
        {
            foreach (IeDue due in IeRemittances.Dues(data, year, service))
            {
                if (due.DueOn.Date > query.Until)
                    continue;

                string id = Prefix + due.Payee switch
                {
                    IePayee.Naersa => $"{IeAgencies.Naersa}:{due.PeriodStart:yyyy-MM-dd}",
                    IePayee.Revenue when due.IsQuarter => $"{IeAgencies.Revenue}:{due.PeriodStart.Year}-Q{(due.PeriodStart.Month - 1) / 3 + 1}",
                    _ => $"{due.AgencyIds[0]}:{due.PeriodStart:yyyy-MM}",
                };
                yield return new DueDateItem
                {
                    // A part paid apart from the rest of the period, as a second run's, keeps a row of its own.
                    Id = due.Paid is { ExpenseId.Length: > 0 } paid ? $"{id}:{paid.ExpenseId}" : id,
                    Date = due.DueOn.Date,
                    Kind = DueDateKind.Payroll,
                    What = What(due, setup),
                    For = due.IsQuarter ? Tr("{0} pay", DueText.Quarter(due.PeriodStart)) : PayOf(due.PeriodStart),
                    Amount = due.Amount,
                    Task = DueDateTask.Pay,
                    IsReady = due.Payee == IePayee.Naersa || due.PeriodEnd.Date < query.Today.Date,
                    DoneOn = due.Paid?.PaidOn.Date,
                    Opens = due.Payee == IePayee.Naersa ? MyFutureFundOpens : StatementOpens,
                };
            }
        }
    }

    private static IEnumerable<DueDateItem> EnhancedReporting(DueDateQuery query, IePayrollRateService service)
    {
        CompanyData data = query.Data;
        SortedSet<int> years = [.. data.PayRuns.Where(IsIrish).Select(r => r.PayDate.Year)];
        years.UnionWith(data.Employees.SelectMany(e => e.Ie?.SmallBenefits ?? []).Select(b => b.Date.Year));
        years.UnionWith((data.IePayrollFilings?.ErrFiles ?? []).Select(f => (f.Month ?? f.PaymentDate ?? default).Year));
        foreach (int year in years.Where(y => y <= query.Until.Year))
        {
            if (service.GetForDate(new DateTime(year, 1, 1)) is not { } edition)
                continue;

            foreach (IeErrPeriod period in IeEnhancedReportingFile.Periods(data, year, edition, query.Today))
            {
                DateTime? sent = period.HasChanges ? null : period.LastFile?.SentAt?.Date;
                if (period.DueBy.Date > query.Until || (!period.HasChanges && sent == null))
                    continue;

                DateTime day = period.Month ?? period.PaymentDate ?? period.DueBy;
                yield return new DueDateItem
                {
                    Id = Prefix + "err:" + period.RunReference,
                    Date = period.DueBy.Date,
                    Kind = DueDateKind.Payroll,
                    What = Tr("Enhanced Reporting to Revenue: small benefits, remote working and travel"),
                    For = PayOf(day),
                    Task = DueDateTask.File,
                    IsReady = period.Month is not { } month || month.AddMonths(1) <= query.Today.Date,
                    DoneOn = sent,
                    Opens = SubmissionsOpens,
                };
            }
        }
    }

    private static IEnumerable<DueDateItem> Casual(DueDateQuery query)
    {
        CompanyData data = query.Data;
        List<PayRun> standing = [.. data.PayRuns.Where(r => IePayrollService.Stands(r) && IsIrish(r))];
        foreach (Employee employee in data.Employees.Where(e => e.Ie is { Leaving: null } && !e.IsArchived))
        {
            DateTime? lastPaid = standing
                .Where(r => r.Lines.Any(l => l.EmployeeId == employee.Id && l.Ie != null && l.GrossPay > 0m))
                .Select(r => (DateTime?)r.PayDate.Date)
                .Max();
            if (lastPaid is not { } last)
                continue;

            // Someone paid in the latest run of their frequency is on the payroll as usual, however far ahead the list looks.
            bool missed = standing.Any(r => r.PayDate.Date > last && r.Lines.Any(l => l.Ie?.Frequency == employee.PayFrequency));
            DateTime date = last.AddMonths(CasualMonths);
            if (!missed || date > query.Until)
                continue;

            yield return new DueDateItem
            {
                Id = CasualPrefix + employee.Id,
                Date = date,
                Kind = DueDateKind.Payroll,
                What = Tr("Report a leave date: not paid for three months"),
                For = DueText.Name(employee.Name),
                Task = DueDateTask.File,
                IsReady = date <= query.Today.Date,
                Opens = LeavingOpens,
            };
        }
    }

    private static DueText What(IeDue due, IePayrollSetup? setup) => due.Payee switch
    {
        IePayee.Naersa => (setup?.MffSending ?? IeMffSending.UploadFile) switch
        {
            IeMffSending.TypeIntoPortal => Tr("Enter and pay MyFutureFund contributions in the portal by {0}", Time(due.DueOn)),
            IeMffSending.ConnectToNaersa => Tr("Send and pay MyFutureFund contributions by {0}", Time(due.DueOn)),
            _ => Tr("Upload and pay MyFutureFund contributions by {0}", Time(due.DueOn)),
        },
        IePayee.Pension => Tr("Pay {0} for {1} {2}", due.Name, DueText.Month(due.PeriodStart), due.PeriodStart.Year.ToString(CultureInfo.InvariantCulture)),
        _ when due.IsQuarter => Tr("Pay Revenue for {0}", DueText.Quarter(due.PeriodStart)),
        _ when setup?.PayRevenue == IePayRevenue.VariableDirectDebit => Tr("Revenue collects the payment for {0} by Direct Debit", DueText.Month(due.PeriodStart)),
        _ => Tr("Pay Revenue for {0}", DueText.Month(due.PeriodStart)),
    };

    /// <summary>The run as the rows name it: week 5, fortnight 3, period 2 or the month, with the run number for a second run in the period.</summary>
    private static DueText RunName(PayRun run)
    {
        IePayLine head = run.Lines.First(l => l.Ie != null).Ie!;
        string number = head.PeriodNumber.ToString(CultureInfo.InvariantCulture);
        DueText name = head.Frequency switch
        {
            PayFrequency.Weekly => Tr("week {0}", number),
            PayFrequency.Biweekly => Tr("fortnight {0}", number),
            PayFrequency.FourWeekly => Tr("period {0}", number),
            _ => DueText.Month(run.PayDate),
        };
        return head.RunSequence > 1 ? Tr("{0}, run {1}", name, head.RunSequence.ToString(CultureInfo.InvariantCulture)) : name;
    }

    /// <summary>The day a file reached Revenue, or null while it is still to send.</summary>
    private static DateTime? SentOn(IeSubmission? submission) =>
        submission is { Status: not (IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted) } sent
            ? (sent.SentAt ?? sent.Response?.ImportedAt ?? sent.MadeAt).Date
            : null;

    /// <summary>The years of the periods recorded runs owe payments for.</summary>
    private static SortedSet<int> PaidYears(CompanyData data) =>
        [.. data.PayRuns.Where(r => r.Status != PayRunStatus.Draft && IsIrish(r)).Select(r => r.PayDate.Year)];

    private static bool IsIrish(PayRun run) => run.Lines.Any(l => l.Ie != null);

    private static DueText PayOf(DateTime date) => Tr("{0} pay", DueText.Month(date));

    private static string Time(DateTime due) => due.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static DueText Tr(string english, params object[] args) => new(english, args);
}
