using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for a location's royalty statements.</summary>
public partial class RoyaltiesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _monthColumnWidth = 150;

    [ObservableProperty]
    private double _grossColumnWidth = 125;

    [ObservableProperty]
    private double _royaltyColumnWidth = 110;

    [ObservableProperty]
    private double _adFundColumnWidth = 110;

    [ObservableProperty]
    private double _technologyColumnWidth = 100;

    [ObservableProperty]
    private double _taxColumnWidth = 90;

    [ObservableProperty]
    private double _totalColumnWidth = 120;

    [ObservableProperty]
    private double _statusColumnWidth = 230;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public RoyaltiesTableColumnWidths()
    {
        ColumnOrder = ["Month", "Gross", "Royalty", "AdFund", "Technology", "Tax", "Total", "Status", "Actions"];

        RegisterColumn("Month", new ColumnDef { StarValue = 1.1, MinWidth = 130, PreferredWidth = 150 }, w => MonthColumnWidth = w);
        RegisterColumn("Gross", new ColumnDef { StarValue = 1.0, MinWidth = 110, PreferredWidth = 125 }, w => GrossColumnWidth = w);
        RegisterColumn("Royalty", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 110 }, w => RoyaltyColumnWidth = w);
        RegisterColumn("AdFund", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 110 }, w => AdFundColumnWidth = w);
        RegisterColumn("Technology", new ColumnDef { StarValue = 0.8, MinWidth = 90, PreferredWidth = 100 }, w => TechnologyColumnWidth = w);
        RegisterColumn("Tax", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 90 }, w => TaxColumnWidth = w);
        RegisterColumn("Total", new ColumnDef { StarValue = 1.0, MinWidth = 105, PreferredWidth = 120 }, w => TotalColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 1.6, MinWidth = 170, PreferredWidth = 230 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
