using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One EMP501 reconciliation of the Reconciliation tab, the annual or the interim.</summary>
public sealed partial class ZaReconciliationRow(string title, string status, bool submitted, Action open) : ObservableObject
{
    public string Title { get; } = title;

    public string Status { get; } = status;

    public bool IsSubmitted { get; } = submitted;

    [RelayCommand]
    private void Open() => open();
}

/// <summary>Someone who left in the tax year, whose final certificate is due within 14 days of the last day.</summary>
public sealed partial class ZaLeaverRow(string name, string detail, Func<Task> print) : ObservableObject
{
    public string Name { get; } = name;

    public string Detail { get; } = detail;

    [RelayCommand]
    private Task Print() => print();
}

/// <summary>The Reconciliation tab: the annual and interim EMP501 for the tax year, and the certificates of those who left.</summary>
public partial class ZaPayrollFilingsModalViewModel
{
    public ObservableCollection<ZaReconciliationRow> Reconciliations { get; } = [];

    public ObservableCollection<ZaLeaverRow> Leavers { get; } = [];

    public bool HasNoLeavers => Leavers.Count == 0;

    private void FillReconciliation(CompanyData data, int year)
    {
        Reconciliations.Clear();
        Leavers.Clear();
        string label = ZaTaxYear.Label(year);
        ZaDueRules? due = _editionFor(ZaTaxYear.End(year))?.Due;

        Reconciliations.Add(Reconciliation(data, year, ZaEmp501.Annual,
            "{0} annual (March {1} to February {2})".TranslateFormat(label, Year(year - 1), Year(year)), due?.AnnualOpens, due?.AnnualCloses));
        Reconciliations.Add(Reconciliation(data, year, ZaEmp501.Interim,
            "{0} interim (March to August {1})".TranslateFormat(label, Year(year - 1)), due?.InterimOpens, due?.InterimCloses));

        DateTime start = ZaTaxYear.Start(year);
        DateTime end = ZaTaxYear.End(year);
        foreach (Employee employee in data.Employees.Where(e => e.Za != null))
        {
            if ((employee.Za!.Leaving?.LastDay ?? employee.EndDate)?.Date is not { } lastDay || lastDay < start || lastDay > end)
                continue;

            int days = due?.LeaverDays is > 0 ? due.LeaverDays : 14;
            string detail = "Last day {0} · certificate due by {1}".TranslateFormat(ShortDate(data, lastDay), ShortDate(data, lastDay.AddDays(days)));
            Leavers.Add(new ZaLeaverRow(employee.Name, detail, () => PrintLeaverAsync(employee)));
        }

        OnPropertyChanged(nameof(HasNoLeavers));
    }

    private ZaReconciliationRow Reconciliation(CompanyData data, int year, string period, string title, DateTime? opens, DateTime? closes)
    {
        string kind = period == ZaEmp501.Interim ? ZaReturnKinds.Emp501Interim : ZaReturnKinds.Emp501Annual;
        string key = Year(year);
        PayrollFiledReturn? filed = data.ZaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == kind && r.Key == key);
        string status;
        if (filed != null)
        {
            int count = data.ZaPayrollFilings!.Certificates.Count(c => !c.Cancelled && c.TaxYear == year && c.Period == period);
            status = count == 1
                ? "Submitted {0} · 1 certificate".TranslateFormat(ShortDate(data, filed.FiledOn))
                : "Submitted {0} · {1} certificates".TranslateFormat(ShortDate(data, filed.FiledOn), count.ToString(CultureInfo.InvariantCulture));
        }
        else if (opens is not { } from || closes is not { } to)
            status = "SARS hasn't announced the dates yet.".Translate();
        else if (Today < from.Date)
            status = "Opens {0}, due {1}".TranslateFormat(LongDate(from), LongDate(to));
        else if (Today <= to.Date)
            status = "Open now, due {0}".TranslateFormat(LongDate(to));
        else
            status = "Was due {0}".TranslateFormat(LongDate(to));

        return new ZaReconciliationRow(title, status, filed != null, () => OpenEmp501?.Invoke(year, period));
    }

    private async Task PrintLeaverAsync(Employee employee)
    {
        if (_company() is not { } data || (employee.Za?.Leaving?.LastDay ?? employee.EndDate) is not { } lastDay)
            return;
        if (_editionFor(lastDay) is not { } edition)
        {
            StatusMessage = "Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(ZaRemittanceModalViewModel.MonthText(lastDay));
            return;
        }

        if (await ZaPayrollFiles.SaveCertificatesPdfAsync(data, [ZaCertificates.ForLeaver(data, employee, edition)], copy: false) is { } message)
            StatusMessage = message;
    }

    private static string Year(int year) => year.ToString(CultureInfo.InvariantCulture);
}
