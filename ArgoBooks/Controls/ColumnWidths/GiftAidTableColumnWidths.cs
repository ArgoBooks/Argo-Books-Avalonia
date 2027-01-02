using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Gift Aid table.
/// Columns: Donor | Declaration | Covers | Gifts | Donations | Gift Aid | Status | Actions
/// </summary>
public partial class GiftAidTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _donorColumnWidth = 220;

    [ObservableProperty]
    private double _declarationColumnWidth = 170;

    [ObservableProperty]
    private double _coversColumnWidth = 100;

    [ObservableProperty]
    private double _giftsColumnWidth = 80;

    [ObservableProperty]
    private double _donationsColumnWidth = 120;

    [ObservableProperty]
    private double _giftAidColumnWidth = 110;

    [ObservableProperty]
    private double _statusColumnWidth = 170;

    [ObservableProperty]
    private double _actionsColumnWidth = 160;

    public GiftAidTableColumnWidths()
    {
        ColumnOrder = ["Donor", "Declaration", "Covers", "Gifts", "Donations", "GiftAid", "Status", "Actions"];

        RegisterColumn("Donor", new ColumnDef { StarValue = 1.6, MinWidth = 150, PreferredWidth = 220 }, w => DonorColumnWidth = w);
        RegisterColumn("Declaration", new ColumnDef { StarValue = 1.2, MinWidth = 130, PreferredWidth = 170 }, w => DeclarationColumnWidth = w);
        RegisterColumn("Covers", new ColumnDef { StarValue = 0.7, MinWidth = 80, PreferredWidth = 100 }, w => CoversColumnWidth = w);
        RegisterColumn("Gifts", new ColumnDef { StarValue = 0.5, MinWidth = 60, PreferredWidth = 80 }, w => GiftsColumnWidth = w);
        RegisterColumn("Donations", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => DonationsColumnWidth = w);
        RegisterColumn("GiftAid", new ColumnDef { StarValue = 0.8, MinWidth = 90, PreferredWidth = 110 }, w => GiftAidColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 1.2, MinWidth = 130, PreferredWidth = 170 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(4), MinWidth = ActionsWidth(4) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
