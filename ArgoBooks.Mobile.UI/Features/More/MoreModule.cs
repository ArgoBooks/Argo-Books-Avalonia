using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Navigation;

namespace ArgoBooks.Mobile.UI.Features.More;

internal static class MoreModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.More, _ => new MorePage(), RouteKind.Page, "More");
        Routes.Register(Routes.Settings, _ => new SettingsPage(), RouteKind.Page, "Settings");
        MoreScreens.Register();
    }
}
