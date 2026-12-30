using ArgoBooks.Core.Models.Reports;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>A company is on South African payroll when its region is South Africa or any pay run line carries South African figures.</summary>
    private bool IsZaPayroll() =>
        Payroll.PayrollRegions.For(companyData) == Payroll.PayrollRegion.SouthAfrica
        || (companyData?.PayRuns ?? []).Any(r => r.Lines.Any(l => l.Za != null));

    private AccountingTableData GetZaPayrollSummaryData() => StatutoryPayrollSummary(l => l.Za?.Statutory);

    private AccountingTableData GetZaPayrollRemittanceData() => StatutoryPayrollRemittance(l => l.Za?.Statutory);
}
