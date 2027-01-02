using ArgoBooks.Mobile.iOS.Background;
using ArgoBooks.Mobile.iOS.Services;
using ArgoBooks.Mobile.iOS.Widgets;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.SampleBooks;
using ArgoBooks.Mobile.UI.Platform;
using ArgoBooks.Shared.Mobile.V2;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS;

/// <summary>Everything the iPhone app sets up once per launch, before and around Avalonia.</summary>
public static class IosApp
{
    private static readonly TimeSpan KeepCopiedFilesFor = TimeSpan.FromDays(7);
    private static readonly List<NSObject> Observers = [];
    private static bool _started;
    private static bool _becameActive;

    public static string DataPath { get; private set; } = string.Empty;

    /// <summary>The engine for paired companies; the sample books never reach it, so background sending and the widgets follow it alone.</summary>
    public static BooksHub? Engine { get; private set; }

    public static SendScheduler? Sending { get; private set; }

    public static WidgetSummaryWriter? Widgets { get; private set; }

    /// <summary>True while the app is on screen, which background sending checks before it tells the engine the app is away.</summary>
    public static bool IsInFront { get; private set; }

    public static void Start()
    {
        if (_started)
            return;
        _started = true;

        var platform = IosPlatform.Create();
        MobileApp.UsePlatform(platform);
        DataPath = platform.Storage.DataPath;

        // One engine per process, because it owns the books' files on this phone.
        var engine = new BooksHub(new PhoneEngineOptions
        {
            DataDirectory = DataPath,
            SecureStore = platform.SecureStore,
            AppVersion = platform.AppInfo.VersionName,
            HoldPhotos = () => platform.Connectivity.IsMetered && !PhoneSettings.PhotosAllowedOnMobileData,
        });
        Engine = engine;
        MobileApp.Hub = SampleBooksActions.ForApp(engine);
        platform.Connectivity.Changed += (_, _) => engine.OnConnectivityChanged(platform.Connectivity.IsOnline);

        if (AppGroup.Folder is { } shared)
        {
            Widgets = new WidgetSummaryWriter(engine, WidgetSummary.FilePath(shared), WidgetBridge.ReloadAll, Log.Warn);
            Widgets.Start();
        }
        Sending = new SendScheduler(engine);
        Sending.Register();
        Sending.Start();

        var center = NSNotificationCenter.DefaultCenter;
        Observers.Add(center.AddObserver(UIApplication.DidBecomeActiveNotification, _ => OnBecameActive()));
        Observers.Add(center.AddObserver(UIApplication.WillEnterForegroundNotification, _ => OnEnteringForeground()));
        Observers.Add(center.AddObserver(UIApplication.DidEnterBackgroundNotification, _ => OnEnteredBackground()));
        Task.Run(RemoveOldCopies);
    }

    /// <summary>Opens a link from a widget, a quick action, the share screen or the web, when it is one other apps may open.</summary>
    public static void OpenLink(Uri uri)
    {
        if (ExternalLinks.ToAppLink(uri) is not { } link)
        {
            Log.Warn($"A link the app doesn't open was ignored: {uri.Scheme}://{uri.Host}");
            return;
        }
        if (link.OriginalString == ExternalLinks.SharedFiles)
        {
            Task.Run(() => CollectShared(openScreen: true));
            return;
        }
        MobileApp.HandleDeepLink(link);
    }

    /// <summary>Takes photos and PDFs opened in the app from Files, Mail or another app's "Open in".</summary>
    public static void ReceiveOpenedFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;
        Task.Run(() =>
        {
            var folder = IncomingFileRules.NewBatchFolder(DataPath, "shared");
            var files = IosIncomingFiles.CopyAll(paths.Select(p => (p, (string?)Path.GetFileName(p))).ToList(), folder);
            foreach (var path in paths)
                IosIncomingFiles.TryDelete(path);
            Hand(files);
        });
    }

    private static void OnBecameActive()
    {
        IsInFront = true;
        if (_becameActive)
            return;
        // The first time the app is on screen counts as coming to the front; later returns arrive through the foreground notice.
        _becameActive = true;
        MobileApp.NotifyForegrounded();
        Task.Run(() => CollectShared(openScreen: false));
    }

    private static void OnEnteringForeground()
    {
        IsInFront = true;
        MobileApp.NotifyForegrounded();
        Task.Run(() => CollectShared(openScreen: false));
    }

    private static void OnEnteredBackground()
    {
        IsInFront = false;
        MobileApp.NotifyBackgrounded();
        Widgets?.WriteNow();
        Sending?.OnAppHidden();
    }

    // The share screen leaves files in the shared folder; they move into the app and the import screen opens for them.
    private static void CollectShared(bool openScreen)
    {
        var files = AppGroup.TakeSharedFiles(DataPath);
        if (files.Count > 0)
            Hand(files);
        else if (openScreen && IosPlatform.SharedFiles?.Pending.Count > 0)
            MobileApp.HandleDeepLink(new Uri(ExternalLinks.SharedFiles));
    }

    private static void Hand(IReadOnlyList<IncomingFile> files)
    {
        if (files.Count == 0 || IosPlatform.SharedFiles is not { } inbox)
            return;
        inbox.Add(files.Select(f => new SharedFile(f.Path, f.FileName, f.MimeType, DateTimeOffset.Now)));
        MobileApp.HandleDeepLink(new Uri(ExternalLinks.SharedFiles));
    }

    // Scans, picks and shared files are copied into the books as soon as they are saved, so older copies are only clutter.
    private static void RemoveOldCopies()
    {
        var keep = IosPlatform.SharedFiles?.PendingPaths().Select(Path.GetDirectoryName).ToHashSet() ?? [];
        foreach (var area in new[] { "scans", "picked", "shared" })
        {
            var root = Path.Combine(DataPath, area);
            if (!Directory.Exists(root))
                continue;
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if (keep.Contains(folder) || DateTime.UtcNow - Directory.GetLastWriteTimeUtc(folder) < KeepCopiedFilesFor)
                        continue;
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"An old copied file could not be removed: {ex.Message}");
                }
            }
        }
    }
}
