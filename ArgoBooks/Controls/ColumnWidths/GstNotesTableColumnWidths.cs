using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Manages column widths for the Credit notes table.</summary>
public partial class GstNotesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _noteColumnWidth = 170;

    [ObservableProperty]
    private double _customerColumnWidth = 240;

    [ObservableProperty]
    private double _invoiceColumnWidth = 150;

    [ObservableProperty]
    private double _dateColumnWidth = 120;

    [ObservableProperty]
    private double _amountColumnWidth = 140;

    [ObservableProperty]
    private double _statusColumnWidth = 110;

    [ObservableProperty]
    private double _actionsColumnWidth = 160;

    public GstNotesTableColumnWidths()
    {
        ColumnOrder = ["Note", "Customer", "Invoice", "Date", "Amount", "Status", "Actions"];

        RegisterColumn("Note", new ColumnDef { StarValue = 1.1, MinWidth = 130, PreferredWidth = 170 }, w => NoteColumnWidth = w);
        RegisterColumn("Customer", new ColumnDef { StarValue = 1.6, MinWidth = 150, PreferredWidth = 240 }, w => CustomerColumnWidth = w);
        RegisterColumn("Invoice", new ColumnDef { StarValue = 1.0, MinWidth = 120, PreferredWidth = 150 }, w => InvoiceColumnWidth = w);
        RegisterColumn("Date", new ColumnDef { StarValue = 0.8, MinWidth = 100, PreferredWidth = 120 }, w => DateColumnWidth = w);
        RegisterColumn("Amount", new ColumnDef { StarValue = 0.9, MinWidth = 110, PreferredWidth = 140 }, w => AmountColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.7, MinWidth = 90, PreferredWidth = 110 }, w => StatusColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(4), MinWidth = ActionsWidth(4) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
