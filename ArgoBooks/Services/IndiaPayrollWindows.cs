using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.DueDates;

namespace ArgoBooks.Services;

/// <summary>
/// The India payroll windows the Employees and Pay Runs pages open for a company in India, in place of the Canadian and US ones.
/// A window not yet wired to real data opens nothing.
/// </summary>
public static class IndiaPayrollWindows
{
    /// <summary>The India employee window, empty for a new employee.</summary>
    public static void OpenAddEmployee() => App.IndiaEmployeeModalViewModel?.OpenAdd();

    /// <summary>The India employee window for someone already on the payroll.</summary>
    public static void OpenEditEmployee(Employee employee) => App.IndiaEmployeeModalViewModel?.OpenEdit(employee);

    /// <summary>The India payroll setup window: PF, ESI and Professional Tax codes, and the programs the company runs.</summary>
    public static void OpenSetup() => App.IndiaPayrollSetupModalViewModel?.Open();

    /// <summary>The salary components window: how each component is paid, counted as Code wages and taxed.</summary>
    public static void OpenSalaryComponents() => App.IndiaSalaryComponentsModalViewModel?.Open();

    /// <summary>The final settlement window for someone leaving: last pay, leave encashment, gratuity and the dues to clear.</summary>
    public static void OpenFinalSettlement(Employee employee) => App.IndiaFinalSettlementModalViewModel?.Open(employee);

    /// <summary>The India pay run window: attendance, pay and review.</summary>
    public static void OpenRunPayroll() => App.IndiaPayRunModalViewModel?.Open();

    /// <summary>The bonus and gratuity window: the year's statutory bonus and gratuity owed to each employee.</summary>
    public static void OpenBonusAndGratuity() => App.IndiaBonusGratuityModalViewModel?.Open();

    /// <summary>The window that records paying PF, ESI, TDS, Professional Tax and the welfare fund.</summary>
    public static void OpenRecordPayments() => App.IndiaRemittanceModalViewModel?.Open();

    /// <summary>The payroll filings window: the monthly, quarterly and yearly returns and statements.</summary>
    public static void OpenFilings() => App.IndiaPayrollFilingsModalViewModel?.Open();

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
