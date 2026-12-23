using System;
using Android.App;
using Android.Runtime;
using ArgoBooks.Mobile.Services;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using Avalonia.Android;

namespace ArgoBooks.Mobile;

[Application]
public class MainApplication : AvaloniaAndroidApplication<MobileApp>
{
    private bool _avaloniaStarted;

    public MainApplication(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    /// <summary>The app as Android sees it; every activity, service and receiver runs in this one process.</summary>
    public static MainApplication? Current { get; private set; }

    public override void OnCreate()
    {
        Current = this;

        // Widgets, background sending and the share screen start the app with no screen, so Avalonia waits for the first one.
        Microsoft.Maui.ApplicationModel.Platform.Init(this);
        var platform = AndroidPlatform.Create(this);
        MobileApp.UsePlatform(platform);

        // One engine per process, because it owns the books' files on this phone.
        var hub = new BooksHub(new PhoneEngineOptions
        {
            DataDirectory = platform.Storage.DataPath,
            SecureStore = platform.SecureStore,
            AppVersion = platform.AppInfo.VersionName,
        });
        MobileApp.Hub = hub;
        platform.Connectivity.Changed += (_, _) => hub.OnConnectivityChanged(platform.Connectivity.IsOnline);
    }

    /// <summary>Starts Avalonia the first time a screen needs it; later calls do nothing.</summary>
    public void StartAvalonia()
    {
        if (_avaloniaStarted)
            return;
        _avaloniaStarted = true;
        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();
}
