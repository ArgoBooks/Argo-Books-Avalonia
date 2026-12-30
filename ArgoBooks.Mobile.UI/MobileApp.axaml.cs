using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Localization;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Shared.Localization;
using ArgoBooks.Shared.Mobile;
using ArgoBooks.Shared.Mobile.V2;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace ArgoBooks.Mobile.UI;

/// <summary>The phone app, and the one place its shared services live (set once at start, read anywhere).</summary>
public partial class MobileApp : Application
{
    private static PlatformServices? _platform;
    private static AppRoot? _root;
    private static IBooksHub? _hub;
    private static readonly List<Uri> PendingLinks = [];

    public static PlatformServices Platform =>
        _platform ?? throw new InvalidOperationException("MobileApp.UsePlatform must be called before the app starts.");

    public static bool HasPlatform => _platform is not null;

    public static IDocumentScanner DocumentScanner => Platform.DocumentScanner;
    public static IQrScanner QrScanner => Platform.QrScanner;
    public static IBiometricUnlock Biometrics => Platform.Biometrics;
    public static ISecureStore SecureStore => Platform.SecureStore;
    public static IPreferences Preferences => Platform.Preferences;
    public static IConnectivity Connectivity => Platform.Connectivity;
    public static IHaptics Haptics => Platform.Haptics;
    public static IExternalLauncher Launcher => Platform.Launcher;
    public static IFilePicker FilePicker => Platform.FilePicker;
    public static ISharedFileInbox SharedFiles => Platform.SharedFiles;
    public static IAppInfo AppInfo => Platform.AppInfo;
    public static IAppStorage Storage => Platform.Storage;

    /// <summary>"Now" for every date the screens show; the screenshot tool stops it at 9:41 on the sample books' today.</summary>
    public static IClock Clock { get; set; } = SystemClock.Instance;

    /// <summary>The paired companies and their books; the head sets the real engine and the screenshot tool a FakeBooksHub.</summary>
    public static IBooksHub? Hub
    {
        get => _hub;
        set
        {
            _hub = value;
            _root?.WatchBooks();
        }
    }

    /// <summary>The company shown, or null before pairing.</summary>
    public static IBooks? Books => Hub?.Current;

    public static bool AnimationsEnabled => _platform?.AnimationsEnabled ?? true;

    public static AppRoot Root =>
        _root ?? throw new InvalidOperationException("The app's root view has not been created yet.");

    /// <summary>False in unit tests and before start-up, where Navigator, Sheets and Snackbars don't exist.</summary>
    public static bool HasRoot => _root is not null;

    public static Navigator Navigator => Root.Navigator;

    public static SheetHost Sheets => Root.Sheets;

    public static SnackbarHost Snackbars => Root.Snackbars;

    /// <summary>Raised when the app comes to the front or goes to the back.</summary>
    public static event EventHandler? Foregrounded;

    public static event EventHandler? Backgrounded;

    public static bool IsInForeground { get; private set; } = true;

    /// <summary>Raised when back has nothing left to close, so the platform sends the app away.</summary>
    public static event EventHandler? LeaveRequested;

    internal static bool RequestLeave()
    {
        if (LeaveRequested is not { } leave)
            return false;
        leave(null, EventArgs.Empty);
        return true;
    }

    public static void UsePlatform(PlatformServices services)
    {
        _platform = services;
        DisplaySettings.Current.Load(services.Preferences);
        SharedText.Translator = PhoneLanguage.Translate;
        PhoneLanguage.Load(services.Preferences);
    }

    public static void Haptic(HapticKind kind) => _platform?.Haptics.Perform(kind);

    public static void NotifyForegrounded()
    {
        IsInForeground = true;
        Hub?.OnForegrounded();
        Foregrounded?.Invoke(null, EventArgs.Empty);
    }

    public static void NotifyBackgrounded()
    {
        IsInForeground = false;
        Hub?.OnBackgrounded();
        Backgrounded?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Opens an argobooks:// link, or keeps it until the root view exists.</summary>
    public static void HandleDeepLink(Uri uri)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_root is { } root)
                root.Navigator.Open(uri);
            else
                PendingLinks.Add(uri);
        });
    }

    // Tests that build the whole app let go of it afterwards, so later tests see no root.
    internal static void Detach() => _root = null;

    internal static void Attach(AppRoot root)
    {
        _root = root;
        foreach (var link in PendingLinks)
            root.Navigator.Open(link);
        PendingLinks.Clear();
    }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Android may create the activity again (rotation, theme change), so the same root view is handed back each time.
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
            activity.MainViewFactory = GetOrCreateRoot;
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
            single.MainView = GetOrCreateRoot();

        DisplaySettings.Current.ApplyTheme();
        base.OnFrameworkInitializationCompleted();
    }

    private static AppRoot GetOrCreateRoot()
    {
        if (_root is { } existing)
            return existing;
        var root = new AppRoot();
        Attach(root);
        _ = StartAsync(root);
        return root;
    }

    private static async Task StartAsync(AppRoot root)
    {
        if (Hub is not { } hub)
            return;
        if (!await OpenBooksAsync(hub))
        {
            root.Navigator.ShowRoot(Routes.Onboarding);
            return;
        }
        if (HasPlatform && DocumentScanner.TakeRecoveredScans() is { Count: > 0 } recovered)
            root.Navigator.Open(Routes.Scan, recovered);
    }

    /// <summary>Opens the books and starts the lock, before any pairing so a phone paired in this session is locked too; false while no company is paired.</summary>
    internal static async Task<bool> OpenBooksAsync(IBooksHub hub)
    {
        try
        {
            await hub.InitializeAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Starting the books failed: {ex}");
        }

        AppLock.Start();
        return hub.Companies.Count > 0;
    }
}
