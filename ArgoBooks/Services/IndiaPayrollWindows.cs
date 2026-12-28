using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Services;

/// <summary>
/// The India payroll windows the Employees and Pay Runs pages open for a company in India, in place of the Canadian and US ones.
/// Each opens nothing until its window is wired to real data.
/// </summary>
public static class IndiaPayrollWindows
{
    /// <summary>The India employee window, empty for a new employee.</summary>
    public static void OpenAddEmployee()
    {
    }

    /// <summary>The India employee window for someone already on the payroll.</summary>
    public static void OpenEditEmployee(Employee employee)
    {
    }

    /// <summary>The India payroll setup window: PF, ESI and Professional Tax codes, and the programs the company runs.</summary>
    public static void OpenSetup()
    {
    }

    /// <summary>The India pay run window: attendance, pay and review.</summary>
    public static void OpenRunPayroll()
    {
    }

    /// <summary>The window that records paying PF, ESI, TDS, Professional Tax and the welfare fund.</summary>
    public static void OpenRecordPayments()
    {
    }

    /// <summary>The payroll filings window: the monthly, quarterly and yearly returns and statements.</summary>
    public static void OpenFilings()
    {
    }
}
