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
    public MainApplication(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    public override void OnCreate()
    {
        // The services and the books engine must exist before Avalonia starts the app and asks for its first view.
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

        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();
}
