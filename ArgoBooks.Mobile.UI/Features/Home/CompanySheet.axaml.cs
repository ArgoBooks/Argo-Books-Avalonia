using ArgoBooks.Mobile.UI.Shell;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.Home;

/// <summary>The company switcher that opens from Home's title.</summary>
public partial class CompanySheet : UserControl, ISheetPage
{
    public CompanySheet()
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = new CompanySheetViewModel();
    }

    public SheetOptions SheetOptions { get; } = new() { Title = HomeText.CompaniesSheetTitle };
}
