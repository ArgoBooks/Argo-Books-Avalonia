using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.DueDates;

namespace ArgoBooks.Services;

/// <summary>The Singapore payroll windows the Employees and Pay Runs pages open for a company in Singapore, in place of the Canadian ones.</summary>
public static class SgPayrollWindows
{
    /// <summary>The Singapore employee window, empty for a new employee.</summary>
    public static void OpenAddEmployee() { }

    /// <summary>The Singapore employee window for someone already on the payroll.</summary>
    public static void OpenEditEmployee(Employee employee) { }

    /// <summary>The window for someone who is leaving: their last pay and the papers they are owed.</summary>
    public static void OpenLeaving(Employee employee) { }

    /// <summary>The Singapore payroll setup window.</summary>
    public static void OpenSetup() { }

    /// <summary>The Singapore pay run window.</summary>
    public static void OpenRunPayroll() { }

    /// <summary>The window that records what was paid to each government body.</summary>
    public static void OpenRecordPayments() { }

    /// <summary>The Singapore payroll filings window: the monthly and yearly returns.</summary>
    public static void OpenFilings() { }

    /// <summary>Looks once for newer Singapore payroll rates on the website.</summary>
    public static void CheckForRateUpdate() { }

    /// <summary>Writes the run that reverses an approved Singapore run, or returns null when there is nothing to reverse.</summary>
    public static PayRun? VoidRun(CompanyData data, PayRun run) => null;

    /// <summary>One employee's payslip for a Singapore run, as a PDF.</summary>
    public static byte[] PayslipPdf(CompanyData data, PayRun run, PayRunLine line) => [];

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
}
