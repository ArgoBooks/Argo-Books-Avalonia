using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.More;

public partial class CompaniesPage : DetailPage
{
    public CompaniesPage() : this(new CompaniesViewModel())
    {
    }

    public CompaniesPage(CompaniesViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }
}
