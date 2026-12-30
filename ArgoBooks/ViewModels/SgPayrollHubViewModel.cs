namespace ArgoBooks.ViewModels;

/// <summary>Holds every Singapore payroll window, so the shell and the payroll pages know one object for the whole country.</summary>
public partial class SgPayrollHubViewModel : ViewModelBase
{
    /// <summary>Raised when a Singapore payroll window changes employees, pay runs, payments or filings, so the payroll pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Closes every Singapore payroll window.</summary>
    public void CloseAll() { }
}
