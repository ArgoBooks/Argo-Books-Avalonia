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
        Routes.Register(MoreRoutes.Activity, _ => new ActivityPage(), RouteKind.Page, "Sync and activity");
        Routes.Register(MoreRoutes.Companies, _ => new CompaniesPage(), RouteKind.Page, "Companies");
        Routes.Register(MoreRoutes.About, _ => new AboutPage(), RouteKind.Page, "About");
        Routes.Register(MoreRoutes.Privacy, _ => new PrivacyPage(), RouteKind.Page, "Privacy");
        MoreScreens.Register();
    }
}
