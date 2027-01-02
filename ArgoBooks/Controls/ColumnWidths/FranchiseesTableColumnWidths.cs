using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.Controls.ColumnWidths;

/// <summary>Column widths for the franchisees.</summary>
public partial class FranchiseesTableColumnWidths : TableColumnWidthsBase
{
    [ObservableProperty]
    private double _locationColumnWidth = 190;

    [ObservableProperty]
    private double _franchiseeColumnWidth = 240;

    [ObservableProperty]
    private double _agreementColumnWidth = 210;

    [ObservableProperty]
    private double _termColumnWidth = 140;

    [ObservableProperty]
    private double _collectionColumnWidth = 160;

    [ObservableProperty]
    private double _templateColumnWidth = 160;

    [ObservableProperty]
    private double _actionsColumnWidth = 84;

    public FranchiseesTableColumnWidths()
    {
        ColumnOrder = ["Location", "Franchisee", "Agreement", "Term", "Collection", "Template", "Actions"];

        RegisterColumn("Location", new ColumnDef { StarValue = 1.3, MinWidth = 150, PreferredWidth = 190 }, w => LocationColumnWidth = w);
        RegisterColumn("Franchisee", new ColumnDef { StarValue = 1.7, MinWidth = 180, PreferredWidth = 240 }, w => FranchiseeColumnWidth = w);
        RegisterColumn("Agreement", new ColumnDef { StarValue = 1.5, MinWidth = 160, PreferredWidth = 210 }, w => AgreementColumnWidth = w);
        RegisterColumn("Term", new ColumnDef { StarValue = 1.0, MinWidth = 120, PreferredWidth = 140 }, w => TermColumnWidth = w);
        RegisterColumn("Collection", new ColumnDef { StarValue = 1.1, MinWidth = 130, PreferredWidth = 160 }, w => CollectionColumnWidth = w);
        RegisterColumn("Template", new ColumnDef { StarValue = 1.1, MinWidth = 130, PreferredWidth = 160 }, w => TemplateColumnWidth = w);
        RegisterColumn("Actions", new ColumnDef { IsFixed = true, FixedWidth = ActionsWidth(2), MinWidth = ActionsWidth(2) }, w => ActionsColumnWidth = w);

        RecalculateWidths();
    }
}
