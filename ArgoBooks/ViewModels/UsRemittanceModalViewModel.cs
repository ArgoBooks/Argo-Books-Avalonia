using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One agency or plan on the US remittance window, with the date it was paid.</summary>
public partial class UsRemittanceRow : ObservableObject
{
    public UsRemittanceRow(UsAgencyOwed owed, Action<UsRemittanceRow> record)
    {
        Owed = owed;
        AgencyName = UsRemittanceModalViewModel.DisplayName(owed);
        AmountText = CurrencyService.Format(owed.Amount);
        var due = owed.DueDate.ToString("d MMMM yyyy");
        DueText = owed.NextDayThreshold is { } threshold
            ? "Due {0}, the next business day, because a pay date's taxes reached {1}".TranslateFormat(due, CurrencyService.Format(threshold))
            : "Due {0}".TranslateFormat(due);
        _paidOn = DateTimeOffset.Now;
        RecordCommand = new RelayCommand(() => record(this));
    }

    public UsAgencyOwed Owed { get; }

    public string AgencyName { get; }

    public string AmountText { get; }

    public string DueText { get; }

    public IRelayCommand RecordCommand { get; }

    [ObservableProperty]
    private DateTimeOffset? _paidOn;
}

/// <summary>The window listing what is owed to each US agency and plan, with a Record button for each.</summary>
public partial class UsRemittanceModalViewModel : ObservableObject
{
    private readonly UsPayrollRateService? _rates;

    public UsRemittanceModalViewModel(UsPayrollRateService? rates = null)
    {
        _rates = rates;
    }

    public ObservableCollection<UsRemittanceRow> Rows { get; } = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _hasRows;

    /// <summary>Raised after a payment is recorded, undone or redone, so the Pay runs page can refresh.</summary>
    public event EventHandler? Recorded;

    /// <summary>What falls due on the soonest due date, across every agency owed that day.</summary>
    public static decimal NextDueAmount(IReadOnlyList<UsAgencyOwed> owed) =>
        owed.Count == 0 ? 0m : owed.TakeWhile(o => o.DueDate == owed[0].DueDate).Sum(o => o.Amount);

    /// <summary>The soonest due date and who is paid on it, date first so a narrow card still shows it.</summary>
    public static string NextDueText(IReadOnlyList<UsAgencyOwed> owed)
    {
        if (owed.Count == 0)
        {
            return "Nothing owing".Translate();
        }

        string date = owed[0].DueDate.ToString("d MMMM");
        int sameDay = owed.TakeWhile(o => o.DueDate == owed[0].DueDate).Count();
        return sameDay == 1
            ? "By {0} to {1}".TranslateFormat(date, DisplayName(owed[0]))
            : "By {0} to {1} agencies".TranslateFormat(date, sameDay);
    }

    /// <summary>The agency's name in the app's language: the names the app gives are translated, and an agency's own name is shown as the edition spells it.</summary>
    public static string DisplayName(UsAgencyOwed owed)
    {
        if (owed.AgencyId == UsRemittances.FutaAgencyId)
            return "IRS (FUTA)".Translate();
        if (owed.AgencyId == UsRemittances.FutaCreditReductionId)
            return "IRS (FUTA credit reduction)".Translate();
        if (owed.AgencyId == UsRemittances.PlanAgencyId(UsDeductionKind.Traditional401k))
            return "401(k) plan".Translate();
        if (owed.AgencyId == UsRemittances.PlanAgencyId(UsDeductionKind.SimpleIra))
            return "SIMPLE IRA plan".Translate();
        if (owed.AgencyId == UsRemittances.PlanAgencyId(UsDeductionKind.Section125Health))
            return "Health insurance (Section 125)".Translate();
        if (owed.AgencyId == UsRemittances.PlanAgencyId(UsDeductionKind.Hsa))
            return "HSA provider".Translate();
        return owed.AgencyName;
    }

    public void Open()
    {
        if (App.CompanyManager?.CompanyData == null)
        {
            return;
        }

        Reload();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private void Reload()
    {
        Rows.Clear();
        if (App.CompanyManager?.CompanyData is { } data)
        {
            var owing = UsRemittances.Owed(data, DateTime.Today, _rates)
                .Concat(UsRemittances.PlansOwed(data, DateTime.Today, _rates))
                .OrderBy(o => o.DueDate)
                .ThenBy(DisplayName, StringComparer.CurrentCulture);
            foreach (UsAgencyOwed owed in owing)
            {
                Rows.Add(new UsRemittanceRow(owed, Record));
            }
        }

        HasRows = Rows.Count > 0;
    }

    private void Record(UsRemittanceRow row)
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        UsAgencyOwed owed = row.Owed;
        DateTime paidOn = (row.PaidOn ?? DateTimeOffset.Now).Date;
        var expense = UsRemittances.Record(data, owed, paidOn);
        App.CompanyManager?.MarkAsChanged();
        HistoryFields.Note(HistoryFields.UsPaid(owed.AgencyName, owed.Amount, paidOn));
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Record payroll remittance".Translate(),
            () =>
            {
                UsRemittances.Undo(data, owed, expense);
                App.CompanyManager?.MarkAsChanged();
                Reload();
                Recorded?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                UsRemittances.Redo(data, owed, expense);
                App.CompanyManager?.MarkAsChanged();
                Reload();
                Recorded?.Invoke(this, EventArgs.Empty);
            }));

        Reload();
        Recorded?.Invoke(this, EventArgs.Empty);
    }
}
