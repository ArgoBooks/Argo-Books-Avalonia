using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the Employees table of an India company.</summary>
public partial class IndiaEmployeesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _employeeColumnWidth = 200;

    [ObservableProperty]
    private double _jobColumnWidth = 160;

    [ObservableProperty]
    private double _workStateColumnWidth = 130;

    [ObservableProperty]
    private double _monthlyPayColumnWidth = 130;

    [ObservableProperty]
    private double _taxRegimeColumnWidth = 110;

    [ObservableProperty]
    private double _statusColumnWidth = 130;

    [ObservableProperty]
    private double _actionsColumnWidth = 120;

    public IndiaEmployeesTableColumnWidths()
    {
        ColumnOrder = ["Employee", "Job", "WorkState", "MonthlyPay", "TaxRegime", "Status", "Actions"];

        RegisterColumn("Employee", new ColumnDef { StarValue = 1.5, MinWidth = 150, PreferredWidth = 200 }, w => EmployeeColumnWidth = w);
        RegisterColumn("Job", new ColumnDef { StarValue = 1.2, MinWidth = 120, PreferredWidth = 160 }, w => JobColumnWidth = w);
        RegisterColumn("WorkState", new ColumnDef { StarValue = 1, MinWidth = 110, PreferredWidth = 130 }, w => WorkStateColumnWidth = w);
        RegisterColumn("MonthlyPay", new ColumnDef { StarValue = 1, MinWidth = 110, PreferredWidth = 130 }, w => MonthlyPayColumnWidth = w);
        RegisterColumn("TaxRegime", new ColumnDef { StarValue = 0.8, MinWidth = 90, PreferredWidth = 110 }, w => TaxRegimeColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 130 }, w => StatusColumnWidth = w);
        // Three: edit, final settlement, archive.
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3), MinWidth = ActionsWidth(3) }, w => ActionsColumnWidth = w);
    }
}
