using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One agency on the US remittance window, with the date it was paid.</summary>
public partial class UsRemittanceRow : ObservableObject
{
    public UsRemittanceRow(UsAgencyOwed owed, Action<UsRemittanceRow> record)
    {
        Owed = owed;
        AgencyName = owed.AgencyName;
        AmountText = CurrencyService.Format(owed.Amount);
        DueText = "Due {0}".TranslateFormat(owed.DueDate.ToString("d MMMM yyyy"));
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

/// <summary>The window listing what is owed to each US agency, with a Record button for each.</summary>
public partial class UsRemittanceModalViewModel : ObservableObject
{
    public ObservableCollection<UsRemittanceRow> Rows { get; } = [];

    public string SampleFiguresNote { get; } = "Sample figures. US taxes aren't worked out yet.".Translate();

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _hasRows;

    /// <summary>Raised after a payment is recorded, undone or redone, so the Pay runs page can refresh.</summary>
    public event EventHandler? Recorded;

    /// <summary>The soonest agency's name and date, with how many more follow it.</summary>
    public static string NextDueText(IReadOnlyList<UsAgencyOwed> owed)
    {
        if (owed.Count == 0)
        {
            return "Nothing owing".Translate();
        }

        string date = owed[0].DueDate.ToString("d MMMM");
        return owed.Count == 1
            ? "{0} by {1}".TranslateFormat(owed[0].AgencyName, date)
            : "{0} by {1}, + {2} more".TranslateFormat(owed[0].AgencyName, date, owed.Count - 1);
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
            foreach (UsAgencyOwed owed in UsRemittances.Owed(data, DateTime.Today))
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
        var expense = UsRemittances.Record(data, owed, (row.PaidOn ?? DateTimeOffset.Now).Date);
        App.CompanyManager?.MarkAsChanged();
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Record payroll remittance".Translate(),
            () =>
            {
                UsRemittances.Undo(data, owed, expense);
                App.CompanyManager?.MarkAsChanged();
                Recorded?.Invoke(this, EventArgs.Empty);
            },
            () =>
            {
                UsRemittances.Redo(data, owed, expense);
                App.CompanyManager?.MarkAsChanged();
                Recorded?.Invoke(this, EventArgs.Empty);
            }));

        Reload();
        Recorded?.Invoke(this, EventArgs.Empty);
    }
}
