using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.ViewModels;
using Avalonia.Threading;

namespace ArgoBooks.Services;

/// <summary>The South African payroll windows the Employees and Pay Runs pages open for a company in South Africa, in place of the Canadian ones.</summary>
public static class ZaPayrollWindows
{
    /// <summary>The South African employee window, empty for a new employee.</summary>
    public static void OpenAddEmployee() => WithPayroll(hub => hub.EmployeeModal.OpenAdd());

    /// <summary>The South African employee window for someone already on the payroll.</summary>
    public static void OpenEditEmployee(Employee employee) => WithPayroll(hub => hub.EmployeeModal.OpenEdit(employee));

    /// <summary>The window for someone who is leaving: their last pay and the papers they are owed.</summary>
    public static void OpenLeaving(Employee employee) => WithPayroll(hub => hub.FinalPayModal.Open(employee));

    /// <summary>The South African payroll setup window.</summary>
    public static void OpenSetup() => WithPayroll(hub => hub.SetupModal.Open());

    /// <summary>The South African pay run window.</summary>
    public static void OpenRunPayroll() => WithPayroll(hub => hub.PayRunModal.Open());

    /// <summary>The window that records what was paid to each government body.</summary>
    public static void OpenRecordPayments() => WithPayroll(hub => hub.RemittanceModal.Open());

    /// <summary>The South African payroll filings window: the monthly and yearly returns.</summary>
    public static void OpenFilings() => WithPayroll(hub => hub.FilingsModal.Open());

    /// <summary>Looks once for newer South African payroll rates on the website.</summary>
    public static void CheckForRateUpdate() => ZaPayrollRateUpdateService.CheckForUpdateOnce();

    internal static Func<bool> HasPayroll = () => App.HasPayrollFeatures;

    /// <summary>Offers the plan on the UI thread, because payslips are rendered on a background one.</summary>
    internal static Action OpenUpgrade = () => Dispatcher.UIThread.Post(App.OpenPayrollUpgrade);

    /// <summary>Writes the run that reverses an approved South African run, or returns null when there is nothing to reverse or the plan doesn't include payroll.</summary>
    public static PayRun? VoidRun(CompanyData data, PayRun run) => Allowed() ? ZaPayrollService.Shared.Void(data, run) : null;

    /// <summary>One employee's payslip for a South African run, as a PDF, or nothing when the plan doesn't include payroll.</summary>
    public static byte[] PayslipPdf(CompanyData data, PayRun run, PayRunLine line) =>
        Allowed() ? ZaPayslipPdfRenderer.Render([ZaPayslips.For(data, run, line)], LanguageServiceTranslationProvider.Instance) : [];

    /// <summary>Opens a Due dates row's window only with the payroll plan, as the Pay Runs page does, and otherwise offers the plan.</summary>
    public static Action<DueDateRow> NeedsPayrollPlan(Action<DueDateRow> open) => row =>
    {
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return;
        }

        open(row);
    };

    private static bool Allowed()
    {
        if (HasPayroll())
            return true;
        OpenUpgrade();
        return false;
    }

    private static void WithPayroll(Action<ZaPayrollHubViewModel> open)
    {
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return;
        }

        if (App.ZaPayrollHub is { } hub)
            open(hub);
    }
}
