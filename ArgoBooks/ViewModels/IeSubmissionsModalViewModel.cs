using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.DueDates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Revenue submissions (IE10, IE11): each run's payroll submission with its corrections, and the month's statement with the payment to Revenue.</summary>
public partial class IeSubmissionsModalViewModel : ViewModelBase, ICompanyWindow
{
    public const int SubmissionsTab = 0;

    public const int StatementTab = 1;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    public IeSubmissionsModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    /// <summary>Raised after a submission, a response, a correction or a payment changes, so the pages refresh.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSubmissions))]
    [NotifyPropertyChangedFor(nameof(ShowsStatement))]
    private int _tab;

    public bool ShowsSubmissions => Tab == SubmissionsTab;

    public bool ShowsStatement => Tab == StatementTab;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The run whose payslips Correct opened, or null.</summary>
    public PayRun? Correcting { get; private set; }

    /// <summary>The month or quarter a Due dates row asked about, or null.</summary>
    public DueDateRow? OpenedFrom { get; private set; }

    public void Open() => Open(SubmissionsTab);

    public void Open(int tab)
    {
        Correcting = null;
        OpenedFrom = null;
        Tab = tab;
        IsOpen = true;
    }

    /// <summary>The Monthly statement tab, where the payment to Revenue is recorded.</summary>
    public void OpenStatement() => Open(StatementTab);

    /// <summary>The run's payslips with what a report can get wrong, for the Correct button on an accepted run (design 6.3).</summary>
    public void OpenCorrection(PayRun run)
    {
        Open(SubmissionsTab);
        Correcting = run;
    }

    /// <summary>Opens on what a Due dates row is about: a submission to send or the month's statement and payment.</summary>
    public void OpenFor(DueDateRow row, int tab)
    {
        Open(tab);
        OpenedFrom = row;
    }

    /// <summary>Tells the pages something changed.</summary>
    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        Correcting = null;
        OpenedFrom = null;
    }
}
