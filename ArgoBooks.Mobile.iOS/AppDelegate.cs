using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.iOS;
using Avalonia.Platform.Storage;
using ArgoBooks.Mobile.UI;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : AvaloniaAppDelegate<MobileApp>
{
    public AppDelegate()
    {
        ((IAvaloniaAppDelegate)this).Activated += OnActivated;
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();

    // Runs before Avalonia starts, because background tasks must be registered before the app finishes launching.
    [Export("application:willFinishLaunchingWithOptions:")]
    public bool WillFinishLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        IosApp.Start();
        SceneHooks.Install();
        PrivacyCover.Install();
        return true;
    }

    private static void OnActivated(object? sender, ActivatedEventArgs e)
    {
        switch (e)
        {
            case ProtocolActivatedEventArgs link:
                IosApp.OpenLink(link.Uri);
                break;
            case FileActivatedEventArgs opened:
                IosApp.ReceiveOpenedFiles(opened.Files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList());
                break;
        }
    }
}
