namespace ArgoBooks.ViewModels;

/// <summary>Holds every Colombian payroll window, so the shell and the payroll pages know one object for the whole country.</summary>
public partial class CoPayrollHubViewModel : ViewModelBase, ICompanyWindow
{
    public CoPayrollHubViewModel()
    {
        Setup.SetupSaved += (_, _) => RaiseChanged();
        Employee.EmployeeSaved += (_, _) => RaiseChanged();
        PayRun.Approved += (_, _) => RaiseChanged();
        Nomina.Changed += (_, _) => RaiseChanged();
        Pila.Recorded += (_, _) => RaiseChanged();
        Prestaciones.Recorded += (_, _) => RaiseChanged();
    }

    public CoPayrollSetupModalViewModel Setup { get; } = new();

    public CoEmployeeModalViewModel Employee { get; } = new();

    public CoPayRunModalViewModel PayRun { get; } = new();

    public CoNominaModalViewModel Nomina { get; } = new();

    public CoPilaModalViewModel Pila { get; } = new();

    public CoPrestacionesModalViewModel Prestaciones { get; } = new();

    /// <summary>Raised when a Colombian payroll window changes employees, pay runs, payments or documents, so the payroll pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Closes every Colombian payroll window: each view model the hub holds in a public property.</summary>
    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();
}
