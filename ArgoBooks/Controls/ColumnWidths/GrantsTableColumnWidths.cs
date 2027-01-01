using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Grants table.
/// Columns: Grant | Funder | Amount | Period | Spent | Left | Status | Actions
/// </summary>
public partial class GrantsTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _grantColumnWidth = 240;

    [ObservableProperty]
    private double _funderColumnWidth = 190;

    [ObservableProperty]
    private double _amountColumnWidth = 120;

    [ObservableProperty]
    private double _periodColumnWidth = 180;

    [ObservableProperty]
    private double _spentColumnWidth = 120;

    [ObservableProperty]
    private double _leftColumnWidth = 120;

    [ObservableProperty]
    private double _statusColumnWidth = 160;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public GrantsTableColumnWidths()
    {
        ColumnOrder = ["Grant", "Funder", "Amount", "Period", "Spent", "Left", "Status", "Actions"];

        RegisterColumn("Grant", new ColumnDef { StarValue = 1.8, MinWidth = 160, PreferredWidth = 240 }, w => GrantColumnWidth = w);
        RegisterColumn("Funder", new ColumnDef { StarValue = 1.4, MinWidth = 130, PreferredWidth = 190 }, w => FunderColumnWidth = w);
        RegisterColumn("Amount", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => AmountColumnWidth = w);
        RegisterColumn("Period", new ColumnDef { StarValue = 1.3, MinWidth = 130, PreferredWidth = 180 }, w => PeriodColumnWidth = w);
        RegisterColumn("Spent", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => SpentColumnWidth = w);
        RegisterColumn("Left", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => LeftColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 1.2, MinWidth = 120, PreferredWidth = 160 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
