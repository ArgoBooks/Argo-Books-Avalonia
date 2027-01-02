using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Manages column widths for the Invoices table.
/// </summary>
public partial class InvoicesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _idColumnWidth = 100;

    [ObservableProperty]
    private double _customerColumnWidth = 180;

    [ObservableProperty]
    private double _issueDateColumnWidth = 110;

    [ObservableProperty]
    private double _dueDateColumnWidth = 110;

    [ObservableProperty]
    private double _amountColumnWidth = 120;

    [ObservableProperty]
    private double _statusColumnWidth = 100;

    [ObservableProperty]
    private double _eInvoiceColumnWidth = 160;

    [ObservableProperty]
    private double _actionsColumnWidth = 300;

    public InvoicesTableColumnWidths()
    {
        ColumnOrder = ["Id", "Customer", "IssueDate", "DueDate", "Amount", "Status", "EInvoice", "Actions"];

        RegisterColumn("Id", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 100 }, w => IdColumnWidth = w);
        RegisterColumn("Customer", new ColumnDef { StarValue = 1.4, MinWidth = 140, PreferredWidth = 180 }, w => CustomerColumnWidth = w);
        RegisterColumn("IssueDate", new ColumnDef { StarValue = 0.9, MinWidth = 90, PreferredWidth = 110 }, w => IssueDateColumnWidth = w);
        RegisterColumn("DueDate", new ColumnDef { StarValue = 0.9, MinWidth = 90, PreferredWidth = 110 }, w => DueDateColumnWidth = w);
        RegisterColumn("Amount", new ColumnDef { StarValue = 1.0, MinWidth = 100, PreferredWidth = 120 }, w => AmountColumnWidth = w);
        RegisterColumn("Status", new ColumnDef { StarValue = 0.8, MinWidth = 80, PreferredWidth = 100 }, w => StatusColumnWidth = w);
        // Spain's column also carries the AEAT's receipt code.
        RegisterColumn("EInvoice", Core.Services.Spain.SpainRelease.Ready
            ? new ColumnDef { StarValue = 1.3, MinWidth = 120, PreferredWidth = 190 }
            : new ColumnDef { StarValue = 1.1, MinWidth = 120, PreferredWidth = 160 }, w => EInvoiceColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(8), MinWidth = ActionsWidth(8) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }

    private bool _noteButtons;
    private bool _eInvoiceColumn;
    private readonly Dictionary<string, double> _usualMinWidths = [];

    private static readonly (string Column, double MinWidth)[] EInvoiceMinWidths =
        [("Id", 160), ("Customer", 160), ("IssueDate", 105), ("DueDate", 105), ("Status", 80)];

    /// <summary>Shows the tax system's status column, which only a company that issues official e-invoices has.</summary>
    public void ShowEInvoiceColumn(bool show)
    {
        if (_eInvoiceColumn == show)
            return;
        _eInvoiceColumn = show;
        // Series numbers such as FV/2027/0001 and draft numbers such as INV-2027-00031 are long, so the dates, customer and status give the number column room.
        foreach (var (column, minWidth) in EInvoiceMinWidths)
        {
            _usualMinWidths.TryAdd(column, Columns[column].MinWidth);
            Columns[column].MinWidth = show ? minWidth : _usualMinWidths[column];
        }
        Columns["Id"].StarValue = show ? 1.4 : 0.8;
        Columns["Customer"].StarValue = show ? 1.3 : 1.4;
        RecalculateWidths();
    }

    /// <inheritdoc />
    protected override bool IsInActiveSet(ColumnDef col) => col.Name != "EInvoice" || _eInvoiceColumn;

    /// <summary>Makes room in the actions column for the Credit note and Debit note buttons, which only a GST-registered company in India has.</summary>
    public void ShowNoteButtons(bool show)
    {
        _noteButtons = show;
        FitActions();
    }

    private void FitActions()
    {
        var width = ActionsWidth(8 + (_noteButtons ? 2 : 0));
        var actions = Columns["Actions"];
        if (actions.FixedWidth == width)
            return;
        actions.FixedWidth = width;
        actions.MinWidth = width;
        RecalculateWidths();
    }
}
