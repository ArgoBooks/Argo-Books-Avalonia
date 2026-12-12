using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>
/// Column widths for the entries table in a loan's history modal, which has a fixed width, so every column is fixed.
/// Columns: Date | Type | Amount | Interest | Principal | OwedAfter | Bank | Actions
/// </summary>
public partial class LoanEntriesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _dateColumnWidth = 100;

    [ObservableProperty]
    private double _typeColumnWidth = 120;

    [ObservableProperty]
    private double _amountColumnWidth = 100;

    [ObservableProperty]
    private double _interestColumnWidth = 90;

    [ObservableProperty]
    private double _principalColumnWidth = 100;

    [ObservableProperty]
    private double _owedAfterColumnWidth = 110;

    [ObservableProperty]
    private double _bankColumnWidth = 60;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public LoanEntriesTableColumnWidths()
    {
        ColumnOrder = ["Date", "Type", "Amount", "Interest", "Principal", "OwedAfter", "Bank", "Actions"];

        RegisterColumn("Date", new ColumnDef { IsFixed = true, FixedWidth = 100, MinWidth = 100 }, w => DateColumnWidth = w);
        RegisterColumn("Type", new ColumnDef { IsFixed = true, FixedWidth = 120, MinWidth = 120 }, w => TypeColumnWidth = w);
        RegisterColumn("Amount", new ColumnDef { IsFixed = true, FixedWidth = 100, MinWidth = 100 }, w => AmountColumnWidth = w);
        RegisterColumn("Interest", new ColumnDef { IsFixed = true, FixedWidth = 90, MinWidth = 90 }, w => InterestColumnWidth = w);
        RegisterColumn("Principal", new ColumnDef { IsFixed = true, FixedWidth = 100, MinWidth = 100 }, w => PrincipalColumnWidth = w);
        RegisterColumn("OwedAfter", new ColumnDef { IsFixed = true, FixedWidth = 110, MinWidth = 110 }, w => OwedAfterColumnWidth = w);
        RegisterColumn("Bank", new ColumnDef { IsFixed = true, FixedWidth = 60, MinWidth = 60 }, w => BankColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
