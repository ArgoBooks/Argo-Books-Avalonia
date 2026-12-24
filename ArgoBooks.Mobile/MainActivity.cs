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
[MetaData("android.app.shortcuts", Resource = "@xml/shortcuts")]
public class MainActivity : AvaloniaMainActivity
{
    private bool _insetsResent;

    /// <summary>True while the app is on screen, which background sending checks before it tells the engine the app is away.</summary>
    public static bool IsInFront { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        ((MainApplication)Application!).StartAvalonia();
        base.OnCreate(savedInstanceState);

        // Keeps the books out of the recents thumbnail and screenshots; Debug builds allow screenshots for development.
#if !DEBUG
        Window?.SetFlags(WindowManagerFlags.Secure, WindowManagerFlags.Secure);
#endif
        MobileApp.LeaveRequested += OnLeaveRequested;
        if (savedInstanceState is null)
            OpenLink(Intent);
    }

    protected override void OnDestroy()
    {
        MobileApp.LeaveRequested -= OnLeaveRequested;
        base.OnDestroy();
    }

    private void OnLeaveRequested(object? sender, EventArgs e) => MoveTaskToBack(true);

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
        IsInFront = false;
        MobileApp.NotifyBackgrounded();
        MainApplication.Current?.Sending?.OnAppHidden();
    }

    protected override void OnResume()
    {
        base.OnResume();
        IsInFront = true;
        MobileApp.NotifyForegrounded();
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus || _insetsResent)
            return;
        _insetsResent = true;
        // Avalonia first measures the status and gesture bars before it knows the screen density, so they are sent again once the screen is drawn.
        Window?.DecorView.RequestApplyInsets();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (AndroidPlatform.DocumentScanner?.HandleActivityResult(requestCode, resultCode, data) == true)
            return;
        AndroidPlatform.FilePicker?.HandleActivityResult(requestCode, resultCode, data);
    }

    private static void OpenLink(Intent? intent)
    {
        if (intent?.Data?.ToString() is { } link && link.StartsWith("argobooks:", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(link, UriKind.Absolute, out var uri))
            MobileApp.HandleDeepLink(uri);
    }
}
