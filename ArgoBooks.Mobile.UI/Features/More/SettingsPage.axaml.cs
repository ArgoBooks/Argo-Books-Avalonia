using ArgoBooks.Mobile.UI.Controls;
using Avalonia.Markup.Xaml;

namespace ArgoBooks.Mobile.UI.Features.More;

public partial class SettingsPage : DetailPage
{
    public SettingsPage() : this(new SettingsViewModel())
    {
    }

    public SettingsPage(SettingsViewModel model)
    {
        DataContext = model;
        AvaloniaXamlLoader.Load(this);
    }
}
