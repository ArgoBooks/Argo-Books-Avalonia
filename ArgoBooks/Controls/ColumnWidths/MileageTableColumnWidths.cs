using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Mileage table.
/// Columns: Date | Where to | Purpose | Distance | Actions
/// </summary>
public partial class MileageTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _dateColumnWidth = 110;

    [ObservableProperty]
    private double _whereToColumnWidth = 220;

    [ObservableProperty]
    private double _purposeColumnWidth = 260;

    [ObservableProperty]
    private double _distanceColumnWidth = 120;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public MileageTableColumnWidths()
    {
        ColumnOrder = ["Date", "WhereTo", "Purpose", "Distance", "Actions"];

        RegisterColumn("Date", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 110 }, w => DateColumnWidth = w);
        RegisterColumn("WhereTo", new ColumnDef { StarValue = 1.6, MinWidth = 120, PreferredWidth = 220 }, w => WhereToColumnWidth = w);
        RegisterColumn("Purpose", new ColumnDef { StarValue = 2.0, MinWidth = 150, PreferredWidth = 260 }, w => PurposeColumnWidth = w);
        RegisterColumn("Distance", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 120 }, w => DistanceColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
