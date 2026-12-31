using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The employee window for an Irish employee (IE3 to IE5): details, pay, tax and PRSI, pension and benefits, and earlier this year.</summary>
public partial class IeEmployeeModalViewModel : ViewModelBase, ICompanyWindow
{
    private Employee? _editing;

    /// <param name="asOf">The day the window counts from, today unless a test or the screens tool picks another.</param>
    public IeEmployeeModalViewModel(DateTime? asOf = null)
    {
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    /// <summary>Raised after a save or its undo, so the pages and the pay run window refresh.</summary>
    public event EventHandler? EmployeeSaved;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>The employee being edited, or null while adding one.</summary>
    public Employee? Editing => _editing;

    public bool IsAdding => _editing == null;

    public void OpenAdd()
    {
        _editing = null;
        Title = "Add employee".Translate();
        Open();
    }

    public void OpenEdit(Employee employee)
    {
        _editing = employee;
        Title = "Edit employee: {0}".TranslateFormat(employee.Name);
        Open();
    }

    private void Open()
    {
        OnPropertyChanged(nameof(IsAdding));
        OnPropertyChanged(nameof(Editing));
        IsOpen = true;
    }

    /// <summary>Tells the pages a save happened.</summary>
    protected void RaiseEmployeeSaved() => EmployeeSaved?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Close() => IsOpen = false;

    public void CloseForCompanyChange()
    {
        IsOpen = false;
        _editing = null;
    }
}
