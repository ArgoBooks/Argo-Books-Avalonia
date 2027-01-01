using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the royalty roll-up.</summary>
public partial class RollUpTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _locationColumnWidth = 190;

    [ObservableProperty]
    private double _reportColumnWidth = 200;

    [ObservableProperty]
    private double _grossColumnWidth = 120;

    [ObservableProperty]
    private double _royaltyColumnWidth = 105;

    [ObservableProperty]
    private double _adFundColumnWidth = 105;

    [ObservableProperty]
    private double _technologyColumnWidth = 85;

    [ObservableProperty]
    private double _taxColumnWidth = 90;

    [ObservableProperty]
    private double _totalColumnWidth = 115;

    [ObservableProperty]
    private double _paymentColumnWidth = 170;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public RollUpTableColumnWidths()
    {
        ColumnOrder = ["Location", "Report", "Gross", "Royalty", "AdFund", "Technology", "Tax", "Total", "Payment", "Actions"];

        RegisterColumn("Location", new ColumnDef { StarValue = 1.4, MinWidth = 150, PreferredWidth = 190 }, w => LocationColumnWidth = w);
        RegisterColumn("Report", new ColumnDef { StarValue = 1.5, MinWidth = 160, PreferredWidth = 200 }, w => ReportColumnWidth = w);
        RegisterColumn("Gross", new ColumnDef { StarValue = 1.0, MinWidth = 105, PreferredWidth = 120 }, w => GrossColumnWidth = w);
        RegisterColumn("Royalty", new ColumnDef { StarValue = 0.9, MinWidth = 95, PreferredWidth = 105 }, w => RoyaltyColumnWidth = w);
        RegisterColumn("AdFund", new ColumnDef { StarValue = 0.9, MinWidth = 95, PreferredWidth = 105 }, w => AdFundColumnWidth = w);
        RegisterColumn("Technology", new ColumnDef { StarValue = 0.7, MinWidth = 75, PreferredWidth = 85 }, w => TechnologyColumnWidth = w);
        RegisterColumn("Tax", new ColumnDef { StarValue = 0.75, MinWidth = 80, PreferredWidth = 90 }, w => TaxColumnWidth = w);
        RegisterColumn("Total", new ColumnDef { StarValue = 0.95, MinWidth = 100, PreferredWidth = 115 }, w => TotalColumnWidth = w);
        RegisterColumn("Payment", new ColumnDef { StarValue = 1.3, MinWidth = 140, PreferredWidth = 170 }, w => PaymentColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
