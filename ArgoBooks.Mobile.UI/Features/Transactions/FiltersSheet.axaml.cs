using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Transactions;

/// <summary>Every filter in one full-height sheet with the count of what it would show pinned at the bottom.</summary>
public partial class FiltersSheet : UserControl, ISheetPage
{
    public FiltersSheet()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public FiltersSheet(FiltersSheetModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }

    public SheetOptions SheetOptions { get; } = new() { Title = "Filters".Translate(), FullHeight = true, ScrollContent = false, ShowClose = true };

    private void OnShow(object? sender, RoutedEventArgs e)
    {
        if (DataContext is FiltersSheetModel model)
            MobileApp.Sheets.Close(model.Staged);
    }
}
