using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>An Irish employee leaving (IE13): the last day, the reason, the final pay and what goes to Revenue and NAERSA.</summary>
public partial class IeLeavingModalViewModel : ViewModelBase, ICompanyWindow
{
    private Employee? _employee;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    public IeLeavingModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    /// <summary>Raised after the leaving is saved or a final pay run is made, so the pages refresh.</summary>
    public event EventHandler? LeavingChanged;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>The employee the window is open on.</summary>
    public Employee? Employee => _employee;

    public void Open(Employee employee)
    {
        _employee = employee;
        Title = "Leaving · {0}".TranslateFormat(employee.Name);
        OnPropertyChanged(nameof(Employee));
        IsOpen = true;
    }

    /// <summary>Opens the window for the employee a Due dates row names; does nothing when nobody has the id.</summary>
    public void OpenFor(string? employeeId)
    {
        if (Data?.Employees.FirstOrDefault(e => e.Id == employeeId) is { } employee)
            Open(employee);
    }

    /// <summary>Tells the pages the leaving changed.</summary>
    protected void RaiseLeavingChanged() => LeavingChanged?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _employee = null;
    }
}
