using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the Pay runs table of an Irish company.</summary>
public partial class IePayRunsTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _payDateColumnWidth = 115;

    [ObservableProperty]
    private double _runColumnWidth = 180;

    [ObservableProperty]
    private double _employeesColumnWidth = 110;

    [ObservableProperty]
    private double _grossColumnWidth = 120;

    [ObservableProperty]
    private double _netColumnWidth = 120;

    [ObservableProperty]
    private double _toRevenueColumnWidth = 125;

    [ObservableProperty]
    private double _statusColumnWidth = 210;

    [ObservableProperty]
    private double _actionsColumnWidth = 210;

    public IePayRunsTableColumnWidths()
    {
        ColumnOrder = ["PayDate", "Run", "Employees", "Gross", "Net", "ToRevenue", "Status", "Actions"];

        RegisterColumn("PayDate", new ColumnDef { StarValue = 0.8, MinWidth = 100, PreferredWidth = 115 }, w => PayDateColumnWidth = w);
        RegisterColumn("Run", new ColumnDef { StarValue = 1.3, MinWidth = 140, PreferredWidth = 180 }, w => RunColumnWidth = w);
        RegisterColumn("Employees", new ColumnDef { StarValue = 0.7, MinWidth = 90, PreferredWidth = 110 }, w => EmployeesColumnWidth = w);
        RegisterColumn("Gross", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => GrossColumnWidth = w);
        RegisterColumn("Net", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => NetColumnWidth = w);
        RegisterColumn("ToRevenue", new ColumnDef { StarValue = 0.9, MinWidth = 105, PreferredWidth = 125 }, w => ToRevenueColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 1.4, MinWidth = 160, PreferredWidth = 210 }, w => StatusColumnWidth = w);
        // Three icons, then the Correct button on a run Revenue has accepted.
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3) + 90, MinWidth = ActionsWidth(3) + 90 }, w => ActionsColumnWidth = w);
    }
}
