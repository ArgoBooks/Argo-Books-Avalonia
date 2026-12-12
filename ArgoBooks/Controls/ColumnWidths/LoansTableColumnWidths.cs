using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Loans table.
/// Columns: ID | Name | Lender | Rate | Owed | LastPayment | Status | Actions
/// </summary>
public partial class LoansTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _idColumnWidth = 120;

    [ObservableProperty]
    private double _nameColumnWidth = 180;

    [ObservableProperty]
    private double _lenderColumnWidth = 160;

    [ObservableProperty]
    private double _rateColumnWidth = 70;

    [ObservableProperty]
    private double _owedColumnWidth = 120;

    [ObservableProperty]
    private double _lastPaymentColumnWidth = 120;

    [ObservableProperty]
    private double _statusColumnWidth = 100;

    [ObservableProperty]
    private double _actionsColumnWidth = 140;

    public LoansTableColumnWidths()
    {
        ColumnOrder = ["Id", "Name", "Lender", "Rate", "Owed", "LastPayment", "Status", "Actions"];

        RegisterColumn("Id", new ColumnDef { StarValue = 1.0, MinWidth = 110, PreferredWidth = 120 }, w => IdColumnWidth = w);
        RegisterColumn("Name", new ColumnDef { StarValue = 1.6, MinWidth = 120, PreferredWidth = 180 }, w => NameColumnWidth = w);
        RegisterColumn("Lender", new ColumnDef { StarValue = 1.4, MinWidth = 110, PreferredWidth = 160 }, w => LenderColumnWidth = w);
        RegisterColumn("Rate", new ColumnDef { StarValue = 0.5, MinWidth = 60, PreferredWidth = 70 }, w => RateColumnWidth = w);
        RegisterColumn("Owed", new ColumnDef { StarValue = 1.0, MinWidth = 90, PreferredWidth = 120 }, w => OwedColumnWidth = w);
        RegisterColumn("LastPayment", new ColumnDef { StarValue = 1.0, MinWidth = 90, PreferredWidth = 120 }, w => LastPaymentColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 100 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(4), MinWidth = ActionsWidth(4) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
