using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>Custom dates: a month grid where the first tap sets the start and the second the end.</summary>
public partial class RangeSheet : UserControl, ISheetPage
{
    public RangeSheet()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public RangeSheet(RangeSheetModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }

    public SheetOptions SheetOptions { get; } = new() { Title = "Custom dates".Translate() };

    private void OnShow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is RangeSheetModel { Range: { } range })
            MobileApp.Sheets.Close(range);
    }
}
