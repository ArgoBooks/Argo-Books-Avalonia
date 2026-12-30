using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>Holds every Singapore payroll window, so the shell and the payroll pages know one object for the whole country.</summary>
public partial class SgPayrollHubViewModel : ViewModelBase, ICompanyWindow
{
    public SgPayrollHubViewModel()
    {
        Setup.PayItemsRequested += (_, _) => PayItems.Open();
        Setup.SetupSaved += (_, _) => PayRun.EmployeeChanged();
        Employee.EmployeeSaved += (_, _) => PayRun.EmployeeChanged();

        // The openers go through the shell's hub, so a Due dates row always reaches the windows on screen.
        DueDatesModalViewModel.RegisterOpener(SgPayrollDueDates.Opens, SgPayrollWindows.NeedsPayrollPlan(row => App.SgPayrollHub?.Remittance.OpenFor(row)));
        DueDatesModalViewModel.RegisterOpener(SgPayrollDueDates.FilingsOpens, SgPayrollWindows.NeedsPayrollPlan(row => App.SgPayrollHub?.Filings.OpenFor(row)));
        DueDatesModalViewModel.RegisterOpener(SgPayrollDueDates.LeavingOpens,
            SgPayrollWindows.NeedsPayrollPlan(row => App.SgPayrollHub?.Leaving.OpenFor(SgPayrollDueDates.EmployeeIdOf(row.Id))));
    }

    public SgPayrollSetupModalViewModel Setup { get; } = new();

    public SgPayItemsModalViewModel PayItems { get; } = new();

    public SgEmployeeModalViewModel Employee { get; } = new();

    public SgPayRunModalViewModel PayRun { get; } = new();

    public SgRemittanceModalViewModel Remittance { get; } = new();

    public SgPayrollFilingsModalViewModel Filings { get; } = new();

    public SgLeavingModalViewModel Leaving { get; } = new();

    /// <summary>Raised when a Singapore payroll window changes employees, pay runs, payments or filings, so the payroll pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Closes every Singapore payroll window: each view model the hub holds in a public property.</summary>
    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();
}
