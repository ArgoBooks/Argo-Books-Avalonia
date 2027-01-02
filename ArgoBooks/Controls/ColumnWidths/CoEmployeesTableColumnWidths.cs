using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the Employees table of a Colombian company.</summary>
public partial class CoEmployeesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _employeeColumnWidth = 220;

    [ObservableProperty]
    private double _jobColumnWidth = 150;

    [ObservableProperty]
    private double _documentColumnWidth = 150;

    [ObservableProperty]
    private double _contractColumnWidth = 130;

    [ObservableProperty]
    private double _monthlyPayColumnWidth = 130;

    [ObservableProperty]
    private double _riskColumnWidth = 90;

    [ObservableProperty]
    private double _statusColumnWidth = 110;

    [ObservableProperty]
    private double _actionsColumnWidth = 90;

    public CoEmployeesTableColumnWidths()
    {
        ColumnOrder = ["Employee", "Job", "Document", "Contract", "MonthlyPay", "Risk", "Status", "Actions"];

        RegisterColumn("Employee", new ColumnDef { StarValue = 1.6, MinWidth = 160, PreferredWidth = 220 }, w => EmployeeColumnWidth = w);
        RegisterColumn("Job", new ColumnDef { StarValue = 1.1, MinWidth = 110, PreferredWidth = 150 }, w => JobColumnWidth = w);
        RegisterColumn("Document", new ColumnDef { StarValue = 1.1, MinWidth = 120, PreferredWidth = 150 }, w => DocumentColumnWidth = w);
        RegisterColumn("Contract", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 130 }, w => ContractColumnWidth = w);
        RegisterColumn("MonthlyPay", new ColumnDef { StarValue = 0.9, MinWidth = 110, PreferredWidth = 130 }, w => MonthlyPayColumnWidth = w);
        RegisterColumn("Risk", new ColumnDef { StarValue = 0.6, MinWidth = 70, PreferredWidth = 90 }, w => RiskColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.7, MinWidth = 90, PreferredWidth = 110 }, w => StatusColumnWidth = w);
        // Two: edit, archive.
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);
    }
}
