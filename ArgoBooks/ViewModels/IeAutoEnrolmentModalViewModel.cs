using ArgoBooks.Core.Services.DueDates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>MyFutureFund auto-enrolment (IE12): who NAERSA has enrolled, the pay date's contribution file and the payment to NAERSA.</summary>
public partial class IeAutoEnrolmentModalViewModel : ViewModelBase, ICompanyWindow
{
    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    public IeAutoEnrolmentModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    /// <summary>Raised after an AEPN import, an upload or a payment changes, so the pages refresh.</summary>
    public event EventHandler? Changed;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The pay date a Due dates row asked about, or null.</summary>
    public DueDateRow? OpenedFrom { get; private set; }

    public void Open()
    {
        OpenedFrom = null;
        IsOpen = true;
    }

    /// <summary>Opens on the pay date a Due dates row is about.</summary>
    public void OpenFor(DueDateRow row)
    {
        Open();
        OpenedFrom = row;
    }

    /// <summary>Tells the pages something changed.</summary>
    protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        OpenedFrom = null;
    }
}
