using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Runtime;
using ArgoBooks.Mobile.Background;
using ArgoBooks.Mobile.Services;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.Widgets;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using Avalonia.Android;

namespace ArgoBooks.Mobile;

#if DEBUG
[Application(NetworkSecurityConfig = "@xml/network_security_config_debug")]
#else
[Application]
#endif
public class MainApplication : AvaloniaAndroidApplication<MobileApp>, AndroidX.Work.Configuration.IProvider
{
    private static readonly TimeSpan KeepCopiedFilesFor = TimeSpan.FromDays(7);

    public MainApplication(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
    }

    /// <summary>The app as Android sees it; every activity, service and receiver runs in this one process.</summary>
    public static MainApplication? Current { get; private set; }

    public bool AvaloniaStarted { get; private set; }

    public string DataPath { get; private set; } = string.Empty;

    public SendScheduler? Sending { get; private set; }

    /// <summary>The engine for paired companies; the sample books never reach it, so background sending and the widget follow it alone.</summary>
    public BooksHub? Engine { get; private set; }

    public AndroidX.Work.Configuration WorkManagerConfiguration => new AndroidX.Work.Configuration.Builder().Build();

    public override void OnCreate()
    {
        Current = this;

        // Widgets, background sending and the share screen start the app with no screen, so Avalonia waits for the first one.
        Microsoft.Maui.ApplicationModel.Platform.Init(this);
        var platform = AndroidPlatform.Create(this);
        MobileApp.UsePlatform(platform);
        DataPath = platform.Storage.DataPath;

        // One engine per process, because it owns the books' files on this phone.
        var engine = new BooksHub(new PhoneEngineOptions
        {
            DataDirectory = DataPath,
            SecureStore = platform.SecureStore,
            AppVersion = platform.AppInfo.VersionName,
#if DEBUG
            ServerBaseUrl = DebugServer.Read() ?? ArgoBooks.Core.Services.ApiConfig.BaseUrl,
#endif
            HoldPhotos = () => platform.Connectivity.IsMetered && !PhoneSettings.PhotosAllowedOnMobileData,
        });
        Engine = engine;
        var hub = SampleBooksActions.ForApp(engine);
        MobileApp.Hub = hub;
        platform.Connectivity.Changed += (_, _) => engine.OnConnectivityChanged(platform.Connectivity.IsOnline);

        new WidgetSummaryWriter(engine, WidgetSummary.FilePath(DataPath), () => GlanceWidget.UpdateAll(this),
            message => Android.Util.Log.Warn("ArgoBooks", message)).Start();
        Sending = new SendScheduler(this, engine);
        Sending.Start();
        hub.Changed += (_, _) =>
        {
            if (hub.Companies.Count > 0)
                AndroidPlatform.DocumentScanner?.PrepareAhead();
        };
        if (AndroidPlatform.FilePicker is { } picker)
            picker.RecoveredToInbox += (_, _) => MobileApp.HandleDeepLink(new Uri(AppLinks.SharedFiles));
        DisplaySettings.Current.Changed += (_, _) => FollowThemeChoice();
        FollowThemeChoice();
        Task.Run(RemoveOldCopies);
    }

    /// <summary>Starts Avalonia the first time a screen needs it; later calls do nothing.</summary>
    public void StartAvalonia()
    {
        if (AvaloniaStarted)
            return;
        AvaloniaStarted = true;
        base.OnCreate();
    }

    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();

    private ThemePreference? _appliedTheme;

    // Android draws the splash screen before the app runs, so it is told the theme chosen in the app to draw the next one to match.
    private void FollowThemeChoice()
    {
        var theme = DisplaySettings.Current.Theme;
        if (theme == _appliedTheme || !OperatingSystem.IsAndroidVersionAtLeast(31))
            return;
        _appliedTheme = theme;
        if (GetSystemService(UiModeService) is UiModeManager manager)
        {
            manager.SetApplicationNightMode(theme switch
            {
                ThemePreference.Light => (int)UiNightMode.No,
                ThemePreference.Dark => (int)UiNightMode.Yes,
                _ => (int)UiNightMode.Auto,
            });
        }
    }

    // Scans, picks and shared files are copied into the books as soon as they are saved, so older copies are only clutter.
    private void RemoveOldCopies()
    {
        var keep = AndroidPlatform.SharedFiles?.PendingPaths().Select(Path.GetDirectoryName).ToHashSet() ?? [];
        foreach (var area in new[] { "scans", "picked", "shared" })
        {
            var root = Path.Combine(DataPath, area);
            if (!Directory.Exists(root))
                continue;
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                try
                {
                    var record = Path.Combine(folder, "scan.json");
                    var waitingScan = File.Exists(record) && File.ReadAllText(record).Contains("\"Taken\":false") && File.ReadAllText(record).Contains("\"Recovered\":true");
                    if (keep.Contains(folder) || waitingScan || DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < KeepCopiedFilesFor)
                        continue;
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Android.Util.Log.Warn("ArgoBooks", $"An old copied file could not be removed: {ex.Message}");
                }
            }
        }
    }
}
