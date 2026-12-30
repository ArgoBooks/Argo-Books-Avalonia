namespace ArgoBooks.ViewModels;

/// <summary>Holds every South African payroll window, so the shell and the payroll pages know one object for the whole country.</summary>
public partial class ZaPayrollHubViewModel : ViewModelBase, ICompanyWindow
{
    /// <summary>Raised when a South African payroll window changes employees, pay runs, payments or filings, so the payroll pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Closes every South African payroll window: each view model the hub holds in a public property.</summary>
    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();
}
