using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>The sheet that picks Home's period; it closes with the period's key.</summary>
public partial class PeriodSheet : UserControl, ISheetPage
{
    public PeriodSheet() : this(null)
    {
    }

    public PeriodSheet(string? selected)
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = new PeriodSheetViewModel(MobileApp.Books?.Snapshot, selected);
    }

    public SheetOptions SheetOptions { get; } = new() { Title = HomeText.PeriodSheetTitle };
}
