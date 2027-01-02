using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.More;

public partial class PrivacyPage : DetailPage
{
    public PrivacyPage() : this(new AboutViewModel())
    {
    }

    public PrivacyPage(AboutViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }
}
