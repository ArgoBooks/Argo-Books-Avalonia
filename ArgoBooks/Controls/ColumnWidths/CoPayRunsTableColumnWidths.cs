using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the Pay Runs table of a Colombian company: pay date, month, employees, earned, net, PILA, nómina electrónica, actions.</summary>
public partial class CoPayRunsTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _payDateColumnWidth = 120;

    [ObservableProperty]
    private double _periodColumnWidth = 150;

    [ObservableProperty]
    private double _employeesColumnWidth = 100;

    [ObservableProperty]
    private double _earnedColumnWidth = 140;

    [ObservableProperty]
    private double _netColumnWidth = 140;

    [ObservableProperty]
    private double _pilaColumnWidth = 190;

    [ObservableProperty]
    private double _nominaColumnWidth = 210;

    [ObservableProperty]
    private double _actionsColumnWidth = 120;

    public CoPayRunsTableColumnWidths()
    {
        ColumnOrder = ["PayDate", "Period", "Employees", "Earned", "Net", "Pila", "Nomina", "Actions"];

        RegisterColumn("PayDate", new ColumnDef { StarValue = 0.8, MinWidth = 100, PreferredWidth = 120 }, w => PayDateColumnWidth = w);
        RegisterColumn("Period", new ColumnDef { StarValue = 1, MinWidth = 120, PreferredWidth = 150 }, w => PeriodColumnWidth = w);
        RegisterColumn("Employees", new ColumnDef { StarValue = 0.6, MinWidth = 90, PreferredWidth = 100 }, w => EmployeesColumnWidth = w);
        RegisterColumn("Earned", new ColumnDef { StarValue = 0.9, MinWidth = 115, PreferredWidth = 140 }, w => EarnedColumnWidth = w);
        RegisterColumn("Net", new ColumnDef { StarValue = 0.9, MinWidth = 115, PreferredWidth = 140 }, w => NetColumnWidth = w);
        RegisterColumn("Pila", new ColumnDef { StarValue = 1.2, MinWidth = 150, PreferredWidth = 190 }, w => PilaColumnWidth = w);
        RegisterColumn("Nomina", new ColumnDef { StarValue = 1.3, MinWidth = 170, PreferredWidth = 210 }, w => NominaColumnWidth = w);
        // Three: payslips, download, void.
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3), MinWidth = ActionsWidth(3) }, w => ActionsColumnWidth = w);
    }
}
