using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.More;

public partial class AboutPage : DetailPage
{
    public AboutPage() : this(new AboutViewModel())
    {
    }

    public AboutPage(AboutViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }
}
