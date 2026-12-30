using ArgoBooks.Core.Models.Reports;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>A company is on Singapore payroll when its region is Singapore or any pay run line carries Singapore figures.</summary>
    private bool IsSgPayroll() =>
        Payroll.PayrollRegions.For(companyData) == Payroll.PayrollRegion.Singapore
        || (companyData?.PayRuns ?? []).Any(r => r.Lines.Any(l => l.Sg != null));

    private AccountingTableData GetSgPayrollSummaryData() => StatutoryPayrollSummary(l => l.Sg?.Statutory);

    private AccountingTableData GetSgPayrollRemittanceData() => StatutoryPayrollRemittance(l => l.Sg?.Statutory);
}
