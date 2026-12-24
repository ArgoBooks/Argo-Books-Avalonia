using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace ArgoBooks.Mobile.UI.Themes;

/// <summary>The phone's whole look: Fluent underneath, then the Argo tokens, typography and control themes.</summary>
public class ArgoMobileTheme : Styles
{
    public ArgoMobileTheme(IServiceProvider? serviceProvider = null)
    {
        AvaloniaXamlLoader.Load(serviceProvider, this);
    }
}
