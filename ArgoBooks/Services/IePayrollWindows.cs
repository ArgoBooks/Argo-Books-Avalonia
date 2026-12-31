using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Services;

/// <summary>The Irish payroll windows the Employees and Pay Runs pages and the Due dates rows open for a company in Ireland; every one needs the payroll plan.</summary>
public static class IePayrollWindows
{
    /// <summary>The Irish employee window, empty for a new employee.</summary>
    public static void OpenAddEmployee() => WithPayroll(hub => hub.Employee.OpenAdd());

    /// <summary>The Irish employee window for someone already on the payroll.</summary>
    public static void OpenEditEmployee(Employee employee) => WithPayroll(hub => hub.Employee.OpenEdit(employee));

    /// <summary>The window for someone who is leaving: their last day, reason and final pay.</summary>
    public static void OpenLeaving(Employee employee) => WithPayroll(hub => hub.Leaving.Open(employee));

    /// <summary>The leaving window for the employee a Due dates row names.</summary>
    public static void OpenLeavingFor(string? employeeId) => WithPayroll(hub => hub.Leaving.OpenFor(employeeId));

    /// <summary>The Irish payroll setup window.</summary>
    public static void OpenSetup() => WithPayroll(hub => hub.Setup.Open());

    /// <summary>The Irish pay run window.</summary>
    public static void OpenRunPayroll() => WithPayroll(hub => hub.PayRun.Open());

    /// <summary>The Revenue Payroll Notifications window.</summary>
    public static void OpenRpns() => WithPayroll(hub => hub.Rpn.Open());

    /// <summary>The Revenue submissions window.</summary>
    public static void OpenSubmissions() => WithPayroll(hub => hub.Submissions.Open());

    /// <summary>The Revenue submissions window on the submission a Due dates row asks to send.</summary>
    public static void OpenSubmissionsFor(DueDateRow row) =>
        WithPayroll(hub => hub.Submissions.OpenFor(row, IeSubmissionsModalViewModel.SubmissionsTab));

    /// <summary>The Monthly statement tab for the month a Due dates row asks to check or pay.</summary>
    public static void OpenStatementFor(DueDateRow row) =>
        WithPayroll(hub => hub.Submissions.OpenFor(row, IeSubmissionsModalViewModel.StatementTab));

    /// <summary>Recording what was paid to Revenue and the pension providers, on the Monthly statement tab at the earliest month still owing.</summary>
    public static void OpenRecordPayments() => WithPayroll(hub => hub.Submissions.OpenPayments());

    /// <summary>The run's payslips with what a report can get wrong, from the Correct button on an accepted run.</summary>
    public static void OpenCorrection(PayRun run) => WithPayroll(hub => hub.Submissions.OpenCorrection(run));

    /// <summary>The MyFutureFund auto-enrolment window.</summary>
    public static void OpenMyFutureFund() => WithPayroll(hub => hub.AutoEnrolment.Open());

    /// <summary>The MyFutureFund window on the pay date a Due dates row names.</summary>
    public static void OpenMyFutureFundFor(DueDateRow row) => WithPayroll(hub => hub.AutoEnrolment.OpenFor(row));

    /// <summary>Looks once for newer Irish payroll rates on the website.</summary>
    public static void CheckForRateUpdate() => IePayrollRateUpdateService.CheckForUpdateOnce();

    /// <summary>Writes the run that reverses an approved Irish run, or returns null when there is nothing to reverse.</summary>
    public static PayRun? VoidRun(CompanyData data, PayRun run) => new IePayrollService(errorLogger: App.ErrorLogger).Void(data, run);

    /// <summary>One employee's payslip for an Irish run, as a PDF.</summary>
    public static byte[] PayslipPdf(CompanyData data, PayRun run, PayRunLine line) =>
        IePayslipPdfRenderer.Render(IePayslips.For(data, run, line), LanguageServiceTranslationProvider.Instance);

    private static void WithPayroll(Action<IePayrollHubViewModel> open)
    {
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (App.IePayrollHub is { } hub)
            open(hub);
    }
}
