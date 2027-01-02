using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Donation receipts table.
/// Columns: Donor | Receipt | Gifts | Amount | Advantage | Eligible | Status | Actions
/// </summary>
public partial class DonationReceiptsTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _donorColumnWidth = 220;

    [ObservableProperty]
    private double _receiptColumnWidth = 120;

    [ObservableProperty]
    private double _giftsColumnWidth = 80;

    [ObservableProperty]
    private double _amountColumnWidth = 120;

    [ObservableProperty]
    private double _advantageColumnWidth = 120;

    [ObservableProperty]
    private double _eligibleColumnWidth = 120;

    [ObservableProperty]
    private double _statusColumnWidth = 170;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public DonationReceiptsTableColumnWidths()
    {
        ColumnOrder = ["Donor", "Receipt", "Gifts", "Amount", "Advantage", "Eligible", "Status", "Actions"];

        RegisterColumn("Donor", new ColumnDef { StarValue = 1.6, MinWidth = 150, PreferredWidth = 220 }, w => DonorColumnWidth = w);
        RegisterColumn("Receipt", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => ReceiptColumnWidth = w);
        RegisterColumn("Gifts", new ColumnDef { StarValue = 0.6, MinWidth = 70, PreferredWidth = 80 }, w => GiftsColumnWidth = w);
        RegisterColumn("Amount", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => AmountColumnWidth = w);
        RegisterColumn("Advantage", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => AdvantageColumnWidth = w);
        RegisterColumn("Eligible", new ColumnDef { StarValue = 0.9, MinWidth = 100, PreferredWidth = 120 }, w => EligibleColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 1.2, MinWidth = 130, PreferredWidth = 170 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(3), MinWidth = ActionsWidth(3) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
