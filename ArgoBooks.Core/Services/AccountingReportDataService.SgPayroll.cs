using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Services.Payroll.Sg;

namespace ArgoBooks.Core.Services;

public partial class AccountingReportDataService
{
    /// <summary>The order of the summary's columns for amounts taken off pay: CPF, then the funds by name, then Community Chest.</summary>
    private static readonly string[] SgWithheldOrder =
    [
        SgPayrollEngine.CpfName, SgPayrollEngine.CpfAwTopUpName, SgPayrollEngine.CdacName, SgPayrollEngine.EcfName,
        SgPayrollEngine.MbmfName, SgPayrollEngine.SindaName, SgPayrollEngine.CommunityChestName,
    ];

    /// <summary>A company is on Singapore payroll when its region is Singapore or any pay run line carries Singapore figures.</summary>
    private bool IsSgPayroll() =>
        Payroll.PayrollRegions.For(companyData) == Payroll.PayrollRegion.Singapore
        || (companyData?.PayRuns ?? []).Any(r => r.Lines.Any(l => l.Sg != null));

    private AccountingTableData GetSgPayrollSummaryData() => InSgWithheldOrder(StatutoryPayrollSummary(l => l.Sg?.Statutory));

    private AccountingTableData GetSgPayrollRemittanceData() => StatutoryPayrollRemittance(l => l.Sg?.Statutory);

    // The shared summary orders these columns by whichever employee the runs list first, so Singapore sorts them to keep them in one place every month.
    private static AccountingTableData InSgWithheldOrder(AccountingTableData table)
    {
        const int first = 2;
        List<string> headers = table.ColumnHeaders;
        int net = headers.IndexOf("Net");
        if (net - first < 2)
            return table;

        List<int> order = [.. Enumerable.Range(first, net - first).OrderBy(i => SgWithheldRank(headers[i]))];
        List<string> names = [.. order.Select(i => headers[i])];
        for (int k = 0; k < order.Count; k++)
            headers[first + k] = names[k];

        // A row's values start at the column after the label, so a header's cell sits one place to its left.
        foreach (AccountingRow row in table.Rows.Where(r => r.Values.Count >= net))
        {
            List<string> cells = [.. order.Select(i => row.Values[i - 1])];
            for (int k = 0; k < cells.Count; k++)
                row.Values[first - 1 + k] = cells[k];
        }

        return table;
    }

    private static int SgWithheldRank(string name)
    {
        int rank = Array.IndexOf(SgWithheldOrder, name);
        return rank < 0 ? SgWithheldOrder.Length : rank;
    }
}
