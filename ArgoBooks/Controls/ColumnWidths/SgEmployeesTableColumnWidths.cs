using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the Employees table of a Singapore company.</summary>
public partial class SgEmployeesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _employeeColumnWidth = 200;

    [ObservableProperty]
    private double _jobColumnWidth = 150;

    [ObservableProperty]
    private double _citizenshipColumnWidth = 140;

    [ObservableProperty]
    private double _cpfColumnWidth = 170;

    [ObservableProperty]
    private double _monthlyPayColumnWidth = 130;

    [ObservableProperty]
    private double _fundColumnWidth = 100;

    [ObservableProperty]
    private double _statusColumnWidth = 130;

    [ObservableProperty]
    private double _actionsColumnWidth = 120;

    public SgEmployeesTableColumnWidths()
    {
        ColumnOrder = ["Employee", "Job", "Citizenship", "Cpf", "MonthlyPay", "Fund", "Status", "Actions"];

        RegisterColumn("Employee", new ColumnDef { StarValue = 1.5, MinWidth = 150, PreferredWidth = 200 }, w => EmployeeColumnWidth = w);
        RegisterColumn("Job", new ColumnDef { StarValue = 1.1, MinWidth = 110, PreferredWidth = 150 }, w => JobColumnWidth = w);
        RegisterColumn("Citizenship", new ColumnDef { StarValue = 1, MinWidth = 110, PreferredWidth = 140 }, w => CitizenshipColumnWidth = w);
        RegisterColumn("Cpf", new ColumnDef { StarValue = 1.2, MinWidth = 130, PreferredWidth = 170 }, w => CpfColumnWidth = w);
        RegisterColumn("MonthlyPay", new ColumnDef { StarValue = 1, MinWidth = 110, PreferredWidth = 130 }, w => MonthlyPayColumnWidth = w);
        RegisterColumn("Fund", new ColumnDef { StarValue = 0.7, MinWidth = 80, PreferredWidth = 100 }, w => FundColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 130 }, w => StatusColumnWidth = w);
        // Three: edit, leaving, archive.
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3), MinWidth = ActionsWidth(3) }, w => ActionsColumnWidth = w);
    }
}
