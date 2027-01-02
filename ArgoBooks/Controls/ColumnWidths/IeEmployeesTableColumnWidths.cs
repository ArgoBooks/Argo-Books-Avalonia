using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the Employees table of an Irish company.</summary>
public partial class IeEmployeesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _employeeColumnWidth = 200;

    [ObservableProperty]
    private double _jobColumnWidth = 170;

    [ObservableProperty]
    private double _ppsnColumnWidth = 120;

    [ObservableProperty]
    private double _frequencyColumnWidth = 120;

    [ObservableProperty]
    private double _payColumnWidth = 160;

    [ObservableProperty]
    private double _statusColumnWidth = 155;

    [ObservableProperty]
    private double _actionsColumnWidth = 120;

    public IeEmployeesTableColumnWidths()
    {
        ColumnOrder = ["Employee", "Job", "Ppsn", "Frequency", "Pay", "Status", "Actions"];

        RegisterColumn("Employee", new ColumnDef { StarValue = 1.5, MinWidth = 140, PreferredWidth = 200 }, w => EmployeeColumnWidth = w);
        RegisterColumn("Job", new ColumnDef { StarValue = 1.2, MinWidth = 110, PreferredWidth = 170 }, w => JobColumnWidth = w);
        RegisterColumn("Ppsn", new ColumnDef { StarValue = 0.8, MinWidth = 100, PreferredWidth = 120 }, w => PpsnColumnWidth = w);
        RegisterColumn("Frequency", new ColumnDef { StarValue = 0.8, MinWidth = 100, PreferredWidth = 120 }, w => FrequencyColumnWidth = w);
        RegisterColumn("Pay", new ColumnDef { StarValue = 1.1, MinWidth = 120, PreferredWidth = 160 }, w => PayColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.9, MinWidth = 122, PreferredWidth = 155 }, w => StatusColumnWidth = w);
        // Three: edit, leaving, archive.
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3), MinWidth = ActionsWidth(3) }, w => ActionsColumnWidth = w);
    }
}
