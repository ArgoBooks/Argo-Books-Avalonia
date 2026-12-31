using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>Holds every Irish payroll window, so the shell and the payroll pages know one object for the whole country.</summary>
public partial class IePayrollHubViewModel : ViewModelBase, ICompanyWindow
{
    /// <summary>The Due dates rows for sending a pay run's submission and for Enhanced Reporting open the Revenue submissions window.</summary>
    public const string SubmissionsOpens = "ie-payroll-submissions";

    /// <summary>The Due dates rows for checking Revenue's monthly statement, paying Revenue and paying pension providers open the Monthly statement tab.</summary>
    public const string StatementOpens = "ie-payroll-statement";

    /// <summary>The Due dates rows for a pay date's MyFutureFund file and payment open the MyFutureFund window.</summary>
    public const string MyFutureFundOpens = "ie-payroll-myfuturefund";

    /// <summary>The Due dates rows about one employee, such as a casual worker's leave date, open the leaving window; the row id ends in ":" and the employee id.</summary>
    public const string LeavingOpens = "ie-payroll-leaving";

    /// <summary>The Due dates row for next year's RPN request opens the RPN window.</summary>
    public const string RpnOpens = "ie-payroll-rpn";

    public IePayrollHubViewModel()
    {
        Setup.SetupSaved += (_, _) => PayRun.EmployeeChanged();
        Employee.EmployeeSaved += (_, _) => PayRun.EmployeeChanged();
        Rpn.RpnsImported += (_, _) => PayRun.EmployeeChanged();

        Setup.SetupSaved += (_, _) => RaiseChanged();
        Employee.EmployeeSaved += (_, _) => RaiseChanged();
        Leaving.LeavingChanged += (_, _) => RaiseChanged();
        Rpn.RpnsImported += (_, _) => RaiseChanged();
        Submissions.Changed += (_, _) => RaiseChanged();
        AutoEnrolment.Changed += (_, _) => RaiseChanged();
        PayRun.PayRunChanged += (_, _) => RaiseChanged();

        // The openers go through the shell's hub, so a Due dates row always reaches the windows on screen.
        DueDatesModalViewModel.RegisterOpener(SubmissionsOpens, IePayrollWindows.OpenSubmissionsFor);
        DueDatesModalViewModel.RegisterOpener(StatementOpens, IePayrollWindows.OpenStatementFor);
        DueDatesModalViewModel.RegisterOpener(MyFutureFundOpens, IePayrollWindows.OpenMyFutureFundFor);
        DueDatesModalViewModel.RegisterOpener(LeavingOpens, row => IePayrollWindows.OpenLeavingFor(EmployeeIdOf(row.Id)));
        DueDatesModalViewModel.RegisterOpener(RpnOpens, _ => IePayrollWindows.OpenRpns());
    }

    public IePayrollSetupModalViewModel Setup { get; } = new();

    public IeEmployeeModalViewModel Employee { get; } = new();

    public IeLeavingModalViewModel Leaving { get; } = new();

    public IeRpnModalViewModel Rpn { get; } = new();

    public IeSubmissionsModalViewModel Submissions { get; } = new();

    public IeAutoEnrolmentModalViewModel AutoEnrolment { get; } = new();

    public IePayRunModalViewModel PayRun { get; } = new();

    /// <summary>Raised when an Irish payroll window changes employees, pay runs, payments or filings, so the payroll pages reload.</summary>
    public event EventHandler? Changed;

    public void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The employee a Due dates row is about: the part of its id after the last colon.</summary>
    public static string? EmployeeIdOf(string rowId)
    {
        int colon = rowId.LastIndexOf(':');
        return colon >= 0 && colon < rowId.Length - 1 ? rowId[(colon + 1)..] : null;
    }

    /// <summary>Closes every Irish payroll window: each view model the hub holds in a public property.</summary>
    public void CloseAll() => HeldWindows.CloseAll(this);

    public void CloseForCompanyChange() => CloseAll();
}
