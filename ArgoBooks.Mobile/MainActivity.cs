using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using ArgoBooks.Mobile.Services;
using ArgoBooks.Mobile.UI;
using Avalonia.Android;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile;

[Activity(
    Name = "com.argorobots.argobooks.MainActivity",
    Label = "Argo Books",
    Theme = "@style/MyTheme.NoActionBar",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher_round",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        ((MainApplication)Application!).StartAvalonia();
        base.OnCreate(savedInstanceState);

        // Keeps the books out of the recents thumbnail and screenshots; Debug builds allow screenshots for development.
#if !DEBUG
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
#endif
        if (savedInstanceState is null)
            OpenLink(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        OpenLink(intent);
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] grantResults)
    {
        MauiPlatform.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
    }

    // OnPause also fires for screen-off and app switching, which is exactly when the app counts as in the background.
    protected override void OnPause()
    {
        base.OnPause();
        MobileApp.NotifyBackgrounded();
    }

    protected override void OnResume()
    {
        base.OnResume();
        MobileApp.NotifyForegrounded();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        AndroidPlatform.DocumentScanner?.HandleActivityResult(requestCode, resultCode, data);
    }

    private static void OpenLink(Intent? intent)
    {
        if (intent?.Data?.ToString() is { } link && link.StartsWith("argobooks:", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(link, UriKind.Absolute, out var uri))
            MobileApp.HandleDeepLink(uri);
    }
}
