using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Funds table.
/// Columns: Fund | Type | Purpose | Opening | Received | Spent | Balance | Actions
/// </summary>
public partial class FundsTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _fundColumnWidth = 220;

    [ObservableProperty]
    private double _typeColumnWidth = 120;

    [ObservableProperty]
    private double _purposeColumnWidth = 260;

    [ObservableProperty]
    private double _openingColumnWidth = 130;

    [ObservableProperty]
    private double _receivedColumnWidth = 130;

    [ObservableProperty]
    private double _spentColumnWidth = 130;

    [ObservableProperty]
    private double _balanceColumnWidth = 140;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public FundsTableColumnWidths()
    {
        ColumnOrder = ["Fund", "Type", "Purpose", "Opening", "Received", "Spent", "Balance", "Actions"];

        RegisterColumn("Fund", new ColumnDef { StarValue = 1.6, MinWidth = 140, PreferredWidth = 220 }, w => FundColumnWidth = w);
        RegisterColumn("Type", new ColumnDef { StarValue = 0.9, MinWidth = 90, PreferredWidth = 120 }, w => TypeColumnWidth = w);
        RegisterColumn("Purpose", new ColumnDef { StarValue = 2.0, MinWidth = 150, PreferredWidth = 260 }, w => PurposeColumnWidth = w);
        RegisterColumn("Opening", new ColumnDef { StarValue = 1.0, MinWidth = 100, PreferredWidth = 130 }, w => OpeningColumnWidth = w);
        RegisterColumn("Received", new ColumnDef { StarValue = 1.0, MinWidth = 100, PreferredWidth = 130 }, w => ReceivedColumnWidth = w);
        RegisterColumn("Spent", new ColumnDef { StarValue = 1.0, MinWidth = 100, PreferredWidth = 130 }, w => SpentColumnWidth = w);
        RegisterColumn("Balance", new ColumnDef { StarValue = 1.0, MinWidth = 100, PreferredWidth = 140 }, w => BalanceColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
