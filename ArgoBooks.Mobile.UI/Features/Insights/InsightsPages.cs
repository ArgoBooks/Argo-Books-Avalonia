using ArgoBooks.Mobile.UI.Controls;
using ArgoBooks.Mobile.UI.Navigation;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Insights;

public partial class ReportsPage : DetailPage
{
    public ReportsPage() => AvaloniaXamlLoader.Load(this);
}

public partial class ReportTablePage : DetailPage
{
    public ReportTablePage() => AvaloniaXamlLoader.Load(this);
}

public partial class CashFlowPage : DetailPage
{
    public CashFlowPage() => AvaloniaXamlLoader.Load(this);
}

public partial class BreakdownPage : DetailPage
{
    public BreakdownPage() => AvaloniaXamlLoader.Load(this);
}

public partial class ReceivablesPage : DetailPage
{
    public ReceivablesPage() => AvaloniaXamlLoader.Load(this);
}

public partial class SalesTaxPage : DetailPage
{
    public SalesTaxPage() => AvaloniaXamlLoader.Load(this);
}

public partial class SalesTaxDetailPage : DetailPage
{
    public SalesTaxDetailPage() => AvaloniaXamlLoader.Load(this);
}

public partial class SalesTaxPeriodView : UserControl
{
    public SalesTaxPeriodView() => AvaloniaXamlLoader.Load(this);
}

public partial class MileagePage : DetailPage
{
    private double _lastOffset;

    public MileagePage()
    {
        AvaloniaXamlLoader.Load(this);
        if (this.FindControl<ItemsControl>("TripList") is { } list)
            list.TemplateApplied += (_, e) =>
            {
                if (e.NameScope.Find<ScrollViewer>("PART_Scroll") is { } scroll)
                    scroll.ScrollChanged += (_, _) => FoldFab(scroll.Offset.Y);
            };
    }

    // The button folds to its icon while the list scrolls down and opens again on the way up, as on the tab pages.
    private void FoldFab(double offset)
    {
        if (Math.Abs(offset - _lastOffset) <= 4)
            return;
        if (this.FindControl<ExtendedFab>("Fab") is { } fab)
            fab.IsExtended = offset < _lastOffset || offset <= 0;
        _lastOffset = offset;
    }
}

public partial class TripDetailPage : DetailPage
{
    public TripDetailPage() => AvaloniaXamlLoader.Load(this);
}

public partial class NewTripPage : DetailPage, IBackAware
{
    public NewTripPage() => AvaloniaXamlLoader.Load(this);

    public bool OnBackRequested()
    {
        if (DataContext is not NewTripViewModel { IsDirty: true } vm)
            return false;
        vm.CloseCommand.Execute(null);
        return true;
    }
}

public partial class PayrollPage : DetailPage
{
    public PayrollPage() => AvaloniaXamlLoader.Load(this);
}

public partial class PayRunDetailPage : DetailPage
{
    public PayRunDetailPage() => AvaloniaXamlLoader.Load(this);
}

public partial class EmployeesPage : DetailPage
{
    public EmployeesPage() => AvaloniaXamlLoader.Load(this);
}
