using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Navigation;

namespace ArgoBooks.Mobile.UI.Features.Onboarding;

internal static class OnboardingModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        Routes.Register(Routes.Onboarding, _ => new OnboardingPage(), RouteKind.FullScreen, "Welcome");
        Routes.Register(MoreRoutes.Pair, _ => new PairingPage(), RouteKind.FullScreen, "Pair with your computer");
        Routes.Register(Routes.Lock, _ => new LockPage(), RouteKind.FullScreen, "Locked");
        OnboardingScreens.Register();
    }
}
