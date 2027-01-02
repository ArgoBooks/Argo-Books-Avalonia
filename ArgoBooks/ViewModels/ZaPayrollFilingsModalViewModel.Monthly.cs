using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One month of the Monthly tab: its EMP201, its UIF declaration and what was paid to SARS.</summary>
public sealed partial class ZaFilingMonthRow : ObservableObject
{
    private readonly Action _openEmp201;
    private readonly Action _openUif;

    public ZaFilingMonthRow(DateTime month, Action openEmp201, Action openUif)
    {
        MonthStart = month;
        _openEmp201 = openEmp201;
        _openUif = openUif;
    }

    /// <summary>The first day of the month.</summary>
    public DateTime MonthStart { get; }

    public string Month { get; init; } = string.Empty;

    public string Emp201Text { get; init; } = string.Empty;

    public bool Emp201Submitted { get; init; }

    public bool Emp201Late { get; init; }

    public bool Emp201Changed { get; init; }

    public string UifText { get; init; } = string.Empty;

    public bool UifSent { get; init; }

    public bool UifLate { get; init; }

    /// <summary>"Save file", or "Save again" once the month's declaration was sent.</summary>
    public string UifAction { get; init; } = string.Empty;

    public string PaidText { get; init; } = string.Empty;

    public bool IsPaid { get; init; }

    [RelayCommand]
    private void OpenEmp201() => _openEmp201();

    [RelayCommand]
    private void OpenUif() => _openUif();
}

/// <summary>The Monthly tab: each month's EMP201, UIF declaration and SARS payment, newest first.</summary>
public partial class ZaPayrollFilingsModalViewModel
{
    public ObservableCollection<ZaFilingMonthRow> Months { get; } = [];

    public bool HasNoMonths => Months.Count == 0;

    private void FillMonthly(CompanyData data, int year)
    {
        Months.Clear();
        DateTime start = ZaTaxYear.Start(year);
        DateTime end = ZaTaxYear.End(year);
        List<DateTime> months = ZaRuns(data)
            .Where(r => r.PayDate.Date >= start && r.PayDate.Date <= end)
            .Select(r => new DateTime(r.PayDate.Year, r.PayDate.Month, 1))
            .Distinct()
            .OrderByDescending(m => m)
            .ToList();

        foreach (DateTime month in months)
            Months.Add(MonthRow(data, month));

        OnPropertyChanged(nameof(HasNoMonths));
    }

    private ZaFilingMonthRow MonthRow(CompanyData data, DateTime month)
    {
        DateTime due = MonthlyDue(data, month);
        string dueText = ZaPayText.DayMonth(due);
        bool overdue = Today > due;

        string emp201;
        bool submitted = false, changed = false, late = false;
        try
        {
            ZaEmp201Figures figures = ZaEmp201.For(data, month, _editionFor);
            submitted = figures.Submitted != null;
            changed = figures.ChangedSinceSubmitted;
            late = !submitted && overdue;
            emp201 = changed ? "Changed since you submitted it".Translate()
                : figures.Submitted is { } filed ? "Submitted {0}".TranslateFormat(ShortDate(data, filed.FiledOn))
                : late ? "{0} was due {1}".TranslateFormat(Rand(figures.TotalPayable), dueText)
                : "{0} due {1}".TranslateFormat(Rand(figures.TotalPayable), dueText);
        }
        catch (ZaPayrollNotSupportedException)
        {
            emp201 = "Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(ZaRemittanceModalViewModel.MonthText(month));
        }

        PayrollFiledReturn? sent = ZaPayrollFiles.SentUif(data, month);
        List<PayrollPayment> payments = (data.ZaPayrollFilings?.Payments ?? [])
            .Where(p => p.AgencyId == ZaStatutoryCodes.SarsAgency && p.PeriodStart.Year == month.Year && p.PeriodStart.Month == month.Month
                        && data.Expenses.Any(e => e.Id == p.ExpenseId))
            .ToList();
        bool hasPayment = payments.Count > 0;
        decimal paid = payments.Sum(p => p.Amount);

        return new ZaFilingMonthRow(month, () => OpenEmp201?.Invoke(month), () => OpenUifDeclaration?.Invoke(month))
        {
            Month = ZaRemittanceModalViewModel.MonthText(month),
            Emp201Text = emp201,
            Emp201Submitted = submitted && !changed,
            Emp201Changed = changed,
            Emp201Late = late,
            UifText = sent != null ? "Sent {0}".TranslateFormat(sent.Reference ?? string.Empty)
                : overdue ? "Was due {0}".TranslateFormat(dueText)
                : "Due {0}".TranslateFormat(dueText),
            UifSent = sent != null,
            UifLate = sent == null && overdue,
            UifAction = sent != null ? "Save again".Translate() : "Save file".Translate(),
            PaidText = hasPayment ? Rand(paid) : "Not yet".Translate(),
            IsPaid = hasPayment,
        };
    }

    /// <summary>The day the month's EMP201, SARS payment and UIF declaration are due, with the holidays of the month it falls in.</summary>
    private DateTime MonthlyDue(CompanyData data, DateTime month)
    {
        ZaPayrollSetup setup = data.Settings.Company.ZaPayroll ?? new ZaPayrollSetup();
        if ((_editionFor(month.AddMonths(1)) ?? _editionFor(month)) is { } edition)
            return ZaRemittances.DueDate(ZaStatutoryCodes.SarsAgency, month, setup, edition);
        return month.AddMonths(1).AddDays(6);
    }
}
