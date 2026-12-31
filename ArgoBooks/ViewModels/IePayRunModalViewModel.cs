using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Run payroll for an Irish company (IE7, IE8): the pay date, hours and pay, and the review.</summary>
public partial class IePayRunModalViewModel : ViewModelBase, ICompanyWindow
{
    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    public IePayRunModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    /// <summary>Raised after a run is approved, so the pages reload.</summary>
    public event EventHandler? PayRunChanged;

    [ObservableProperty]
    private bool _isOpen;

    public void Open() => IsOpen = true;

    /// <summary>Called when an employee or the setup changes while the window may be open, so its lines follow.</summary>
    public void EmployeeChanged()
    {
    }

    /// <summary>Tells the pages a run was approved.</summary>
    protected void RaisePayRunChanged() => PayRunChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange() => IsOpen = false;
}
