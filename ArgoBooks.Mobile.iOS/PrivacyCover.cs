using ArgoBooks.Mobile.iOS.Services;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS;

/// <summary>Covers the books with the launch screen while the app is not active, so they don't show in the app switcher.</summary>
internal static class PrivacyCover
{
    private static UIView? _cover;

    public static void Install()
    {
        // Debug builds leave the books visible in the app switcher, so screens can be checked while developing.
#if !DEBUG
        NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.WillResignActiveNotification, _ => Show());
        NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.DidBecomeActiveNotification, _ => Hide());
#endif
    }

    private static void Show()
    {
        if (_cover is not null || Screens.Top()?.View?.Window is not { } window)
            return;
        var cover = new UIView(window.Bounds)
        {
            BackgroundColor = UIColor.FromName("LaunchBackground") ?? UIColor.SystemBackground,
            AutoresizingMask = UIViewAutoresizing.FlexibleDimensions,
        };
        var mark = new UIImageView(UIImage.FromBundle("LaunchMark")) { ContentMode = UIViewContentMode.Center, Frame = cover.Bounds };
        mark.AutoresizingMask = UIViewAutoresizing.FlexibleDimensions;
        cover.AddSubview(mark);
        window.AddSubview(cover);
        _cover = cover;
    }

    private static void Hide()
    {
        _cover?.RemoveFromSuperview();
        _cover = null;
    }
}
