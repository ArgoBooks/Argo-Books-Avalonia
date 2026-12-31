using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Revenue Payroll Notifications (IE6): the request files, the upload in ROS, and what the import brought back.</summary>
public partial class IeRpnModalViewModel : ViewModelBase, ICompanyWindow
{
    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    public IeRpnModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    /// <summary>Raised after an import changes employees' RPNs, so the pages and the pay run window refresh.</summary>
    public event EventHandler? RpnsImported;

    [ObservableProperty]
    private bool _isOpen;

    public void Open() => IsOpen = true;

    /// <summary>Tells the pages an import happened.</summary>
    protected void RaiseRpnsImported() => RpnsImported?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange() => IsOpen = false;
}
