using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for comparing the locations.</summary>
public partial class CompareTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _locationColumnWidth = 200;

    [ObservableProperty]
    private double _netSalesColumnWidth = 260;

    [ObservableProperty]
    private double _vsAverageColumnWidth = 110;

    [ObservableProperty]
    private double _costOfSalesColumnWidth = 120;

    [ObservableProperty]
    private double _labourColumnWidth = 110;

    [ObservableProperty]
    private double _occupancyColumnWidth = 115;

    [ObservableProperty]
    private double _profitColumnWidth = 115;

    public CompareTableColumnWidths()
    {
        ColumnOrder = ["Location", "NetSales", "VsAverage", "CostOfSales", "Labour", "Occupancy", "Profit"];

        RegisterColumn("Location", new ColumnDef { StarValue = 1.4, MinWidth = 150, PreferredWidth = 200 }, w => LocationColumnWidth = w);
        RegisterColumn("NetSales", new ColumnDef { StarValue = 1.8, MinWidth = 220, PreferredWidth = 260 }, w => NetSalesColumnWidth = w);
        RegisterColumn("VsAverage", new ColumnDef { StarValue = 0.9, MinWidth = 95, PreferredWidth = 110 }, w => VsAverageColumnWidth = w);
        RegisterColumn("CostOfSales", new ColumnDef { StarValue = 0.9, MinWidth = 105, PreferredWidth = 120 }, w => CostOfSalesColumnWidth = w);
        RegisterColumn("Labour", new ColumnDef { StarValue = 0.9, MinWidth = 95, PreferredWidth = 110 }, w => LabourColumnWidth = w);
        RegisterColumn("Occupancy", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 115 }, w => OccupancyColumnWidth = w);
        RegisterColumn("Profit", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 115 }, w => ProfitColumnWidth = w);

        RecalculateWidths();
    }
}
