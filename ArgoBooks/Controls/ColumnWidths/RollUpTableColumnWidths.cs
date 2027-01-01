using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the royalty roll-up.</summary>
public partial class RollUpTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _locationColumnWidth = 205;

    [ObservableProperty]
    private double _reportColumnWidth = 160;

    [ObservableProperty]
    private double _grossColumnWidth = 118;

    [ObservableProperty]
    private double _royaltyColumnWidth = 100;

    [ObservableProperty]
    private double _adFundColumnWidth = 100;

    [ObservableProperty]
    private double _technologyColumnWidth = 106;

    [ObservableProperty]
    private double _taxColumnWidth = 96;

    [ObservableProperty]
    private double _totalColumnWidth = 112;

    [ObservableProperty]
    private double _paymentColumnWidth = 136;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public RollUpTableColumnWidths()
    {
        ColumnOrder = ["Location", "Report", "Gross", "Royalty", "AdFund", "Technology", "Tax", "Total", "Payment", "Actions"];

        RegisterColumn("Location", new ColumnDef { StarValue = 1.7, MinWidth = 130, PreferredWidth = 205 }, w => LocationColumnWidth = w);
        RegisterColumn("Report", new ColumnDef { StarValue = 1.35, MinWidth = 125, PreferredWidth = 160 }, w => ReportColumnWidth = w);
        RegisterColumn("Gross", new ColumnDef { StarValue = 0.98, MinWidth = 95, PreferredWidth = 118 }, w => GrossColumnWidth = w);
        RegisterColumn("Royalty", new ColumnDef { StarValue = 0.87, MinWidth = 85, PreferredWidth = 100 }, w => RoyaltyColumnWidth = w);
        RegisterColumn("AdFund", new ColumnDef { StarValue = 0.87, MinWidth = 85, PreferredWidth = 100 }, w => AdFundColumnWidth = w);
        RegisterColumn("Technology", new ColumnDef { StarValue = 0.9, MinWidth = 70, PreferredWidth = 106 }, w => TechnologyColumnWidth = w);
        RegisterColumn("Tax", new ColumnDef { StarValue = 0.8, MinWidth = 70, PreferredWidth = 96 }, w => TaxColumnWidth = w);
        RegisterColumn("Total", new ColumnDef { StarValue = 0.93, MinWidth = 90, PreferredWidth = 112 }, w => TotalColumnWidth = w);
        RegisterColumn("Payment", new ColumnDef { StarValue = 1.15, MinWidth = 95, PreferredWidth = 136 }, w => PaymentColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
