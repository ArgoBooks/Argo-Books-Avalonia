using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Owner Money table.
/// Columns: ID | Date | Type | Description | Amount | Bank | Actions
/// </summary>
public partial class OwnerMoneyTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _idColumnWidth = 100;

    [ObservableProperty]
    private double _dateColumnWidth = 110;

    [ObservableProperty]
    private double _typeColumnWidth = 80;

    [ObservableProperty]
    private double _descriptionColumnWidth = 240;

    [ObservableProperty]
    private double _amountColumnWidth = 120;

    [ObservableProperty]
    private double _bankColumnWidth = 70;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public OwnerMoneyTableColumnWidths()
    {
        ColumnOrder = ["Id", "Date", "Type", "Description", "Amount", "Bank", "Actions"];

        RegisterColumn("Id", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 100 }, w => IdColumnWidth = w);
        RegisterColumn("Date", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 110 }, w => DateColumnWidth = w);
        RegisterColumn("Type", new ColumnDef { StarValue = 0.6, MinWidth = 60, PreferredWidth = 80 }, w => TypeColumnWidth = w);
        RegisterColumn("Description", new ColumnDef { StarValue = 2.0, MinWidth = 150, PreferredWidth = 240 }, w => DescriptionColumnWidth = w);
        RegisterColumn("Amount", new ColumnDef { StarValue = 0.9, MinWidth = 80, PreferredWidth = 120 }, w => AmountColumnWidth = w);
        RegisterColumn("Bank", new ColumnDef { StarValue = 0.5, MinWidth = 60, PreferredWidth = 70 }, w => BankColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
