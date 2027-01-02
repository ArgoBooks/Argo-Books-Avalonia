using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.More;

public partial class MorePage : TabPage
{
    public MorePage() : this(new MoreViewModel())
    {
    }

    public MorePage(MoreViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }
}
