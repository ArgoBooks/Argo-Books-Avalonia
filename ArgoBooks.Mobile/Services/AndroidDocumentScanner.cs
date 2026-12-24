using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Gms.Common;
using Android.Gms.Common.ModuleInstall;
using Android.Gms.Extensions;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Platform;
using Avalonia.Threading;
using Google.MLKit.Vision.Documentscanner;
using MauiMediaPicker = Microsoft.Maui.Media.MediaPicker;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Google's document scanner (ML Kit, full mode): it finds the page edges, crops, straightens and cleans each page, and can import from the gallery.</summary>
public sealed class AndroidDocumentScanner(IAppStorage storage, IPreferences preferences) : IDocumentScanner
{
    // ML Kit's scanner only hands out an IntentSender, so its result comes back through MainActivity.OnActivityResult.
    public const int RequestCode = 4210;

    private const string LaunchKey = "scanner.launch";
    private const string RecordName = "scan.json";
    private const long MinimumMemory = 1_700_000_000;
    private const string CannotRunMessage = "This phone can't run Google's scanner. You can still take a photo or import one.";
    private const string NotReadyMessage = "The scanner isn't ready on this phone yet. Check your connection, or import a photo for now.";

    private TaskCompletionSource<ScanResult>? _pending;
    private bool? _canRun;
    private bool _preparedAhead;

    /// <summary>False on phones without Google Play services or with too little memory for the scanner.</summary>
    public bool IsAvailable => _canRun ??= CanRun();

    public async Task<ScanResult> ScanAsync(ScanOptions options, CancellationToken ct = default)
    {
        if (MauiPlatform.CurrentActivity is not { } activity)
            return new ScanResult(ScanOutcome.Unavailable, []);
        if (_pending is not null)
            return new ScanResult(ScanOutcome.Failed, [], Message: "The scanner is already open.");
        if (!IsAvailable)
            return await TakePhotoAsync(ct);

        var scanner = CreateScanner(options);
        if (!await EnsureInstalledAsync(scanner, ct))
            return new ScanResult(ScanOutcome.Unavailable, [], Message: NotReadyMessage);

        IntentSender intentSender;
        try
        {
            intentSender = await scanner.GetStartScanIntent(activity).AsAsync<IntentSender>();
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException)
        {
            Android.Util.Log.Warn("ArgoBooks", $"The scanner could not start: {ex.Message}");
            return new ScanResult(ScanOutcome.Unavailable, [], Message: NotReadyMessage);
        }

        // Kept on disk so the page limit and PDF choice are known even if Android restarts the app while the scanner is open.
        preferences.SetString(LaunchKey, $"{Math.Max(1, options.MaxPages)}|{options.WantPdf}");
        var pending = new TaskCompletionSource<ScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        using var registration = ct.Register(() => pending.TrySetResult(ScanResult.Cancelled));
        activity.StartIntentSenderForResult(intentSender, RequestCode, null, 0, 0, 0);
        return await pending.Task;
    }

    /// <summary>Scans that finished while Android had restarted the app, each handed over once.</summary>
    public IReadOnlyList<ScanResult> TakeRecoveredScans()
    {
        var results = new List<(DateTime At, ScanResult Result)>();
        var root = Path.Combine(storage.DataPath, "scans");
        if (!Directory.Exists(root))
            return [];
        foreach (var recordPath in Directory.EnumerateFiles(root, RecordName, SearchOption.AllDirectories))
        {
            try
            {
                var record = JsonSerializer.Deserialize<ScanRecord>(File.ReadAllText(recordPath));
                if (record is not { Recovered: true, Taken: false })
                    continue;
                var pages = record.Pages.Where(File.Exists).ToList();
                if (pages.Count > 0)
                    results.Add((record.SavedAt, new ScanResult(ScanOutcome.Scanned, pages, record.Pdf is { } pdf && File.Exists(pdf) ? pdf : null)));
                WriteRecord(recordPath, record with { Taken = true });
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                Android.Util.Log.Warn("ArgoBooks", $"A saved scan could not be read: {ex.Message}");
            }
        }
        return results.OrderBy(r => r.At).Select(r => r.Result).ToList();
    }

    /// <summary>Asks Play services to fetch the scanner in the background, so it is ready by the first scan; runs once per app start.</summary>
    public void PrepareAhead()
    {
        if (_preparedAhead || !IsAvailable)
            return;
        _preparedAhead = true;
        try
        {
            ModuleInstall.GetClient(Application.Context).DeferredInstall(CreateScanner(new ScanOptions()));
        }
        catch (Java.Lang.Exception ex)
        {
            Android.Util.Log.Warn("ArgoBooks", $"The scanner could not be fetched ahead: {ex.Message}");
        }
    }

    /// <summary>Called from MainActivity.OnActivityResult; false for results meant for anything else.</summary>
    public bool HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode)
            return false;
        var pending = _pending;
        _pending = null;
        var (maxPages, wantPdf) = ReadLaunch();
        preferences.Remove(LaunchKey);

        if (resultCode != Result.Ok)
        {
            pending?.TrySetResult(ScanResult.Cancelled);
            return true;
        }

        ScanResult result;
        try
        {
            // Saved before anything else, and marked as recovered when no screen is waiting because Android restarted the app.
            result = Save(GmsDocumentScanningResult.FromActivityResultIntent(data), maxPages, wantPdf, recovered: pending is null);
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception or UnauthorizedAccessException)
        {
            Android.Util.Log.Warn("ArgoBooks", $"A scan could not be saved: {ex.Message}");
            result = new ScanResult(ScanOutcome.Failed, [], Message: "The scan couldn't be saved on this phone. Check there's free space, then try again.");
        }
        pending?.TrySetResult(result);
        return true;
    }

    private static IGmsDocumentScanner CreateScanner(ScanOptions options)
    {
        var builder = new GmsDocumentScannerOptions.Builder()
            .SetGalleryImportAllowed(options.AllowGalleryImport)
            .SetPageLimit(Math.Max(1, options.MaxPages))
            .SetScannerMode(GmsDocumentScannerOptions.ScannerModeFull);
        builder = options.WantPdf
            ? builder.SetResultFormats(GmsDocumentScannerOptions.ResultFormatJpeg, GmsDocumentScannerOptions.ResultFormatPdf)
            : builder.SetResultFormats(GmsDocumentScannerOptions.ResultFormatJpeg);
        return GmsDocumentScanning.GetClient(builder.Build());
    }

    private static bool CanRun()
    {
        var context = Application.Context;
        try
        {
            if (GoogleApiAvailability.Instance.IsGooglePlayServicesAvailable(context) != ConnectionResult.Success)
                return false;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }

        if (context.GetSystemService(Context.ActivityService) is ActivityManager manager)
        {
            var memory = new ActivityManager.MemoryInfo();
            manager.GetMemoryInfo(memory);
            return memory.TotalMem >= MinimumMemory;
        }
        return true;
    }

    // Play services downloads the scanner the first time it is needed; this waits for it and shows how far along it is.
    private static async Task<bool> EnsureInstalledAsync(IGmsDocumentScanner scanner, CancellationToken ct)
    {
        var client = ModuleInstall.GetClient(Application.Context);
        try
        {
            var availability = await client.AreModulesAvailable(scanner).AsAsync<ModuleAvailabilityResponse>();
            if (availability.AreModulesAvailable())
                return true;
        }
        catch (Java.Lang.Exception ex)
        {
            Android.Util.Log.Warn("ArgoBooks", $"Scanner availability unknown: {ex.Message}");
            return true;
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listener = new InstallListener(done);
        ShowProgress(null);
        try
        {
            var request = ModuleInstallRequest.NewBuilder().AddApi(scanner).SetListener(listener).Build();
            var response = await client.InstallModules(request).AsAsync<ModuleInstallResponse>();
            if (response.AreModulesAlreadyInstalled())
                return true;
            var finished = await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromMinutes(3), ct));
            if (finished != done.Task)
                return false;
            if (done.Task.Result)
                return true;

            // The download started ahead after pairing may still be running, and Play services cancels this request in its favour, so the scanner is asked for again while that one finishes.
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(45);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
                var again = await client.AreModulesAvailable(scanner).AsAsync<ModuleAvailabilityResponse>();
                if (again.AreModulesAvailable())
                    return true;
            }
            return false;
        }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("ArgoBooks", $"The scanner could not be installed: {ex.Message}");
            return false;
        }
        finally
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (MobileApp.HasRoot)
                    MobileApp.Snackbars.DismissCurrent();
            });
        }
    }

    private static int _shownStep = -1;

    private static void ShowProgress(int? percent)
    {
        // A new snackbar every fifth of the way keeps the count moving without flicker.
        var step = percent is { } p ? p / 20 : 0;
        if (percent is not null && step == _shownStep)
            return;
        _shownStep = step;
        var text = percent is { } value and > 0 ? $"Getting the scanner ready… {value}%" : "Getting the scanner ready…";
        Dispatcher.UIThread.Post(() =>
        {
            if (!MobileApp.HasRoot)
                return;
            MobileApp.Snackbars.DismissCurrent();
            MobileApp.Snackbars.ShowAndKeep(text);
        });
    }

    private sealed class InstallListener(TaskCompletionSource<bool> done) : Java.Lang.Object, IInstallStatusListener
    {
        public void OnInstallStatusUpdated(ModuleInstallStatusUpdate update)
        {
            switch (update.InstallStateCode())
            {
                case ModuleInstallStatusUpdate.InstallState.StateCompleted:
                    done.TrySetResult(true);
                    break;
                case ModuleInstallStatusUpdate.InstallState.StateCanceled:
                case ModuleInstallStatusUpdate.InstallState.StateFailed:
                    Android.Util.Log.Warn("ArgoBooks", $"The scanner download stopped: state {update.InstallStateCode()}, error {update.ErrorCode}");
                    done.TrySetResult(false);
                    break;
                default:
                    if (update.GetProgressInfo() is { TotalBytesToDownload: > 0 } progress)
                        ShowProgress((int)(100 * progress.BytesDownloaded / progress.TotalBytesToDownload));
                    break;
            }
        }
    }

    // Without Google's scanner the camera still takes a plain photo, which the AI reads just the same.
    private async Task<ScanResult> TakePhotoAsync(CancellationToken ct)
    {
        try
        {
            if (!MauiMediaPicker.Default.IsCaptureSupported)
                return new ScanResult(ScanOutcome.Unavailable, [], Message: CannotRunMessage);
            var photo = await MauiMediaPicker.Default.CapturePhotoAsync();
            if (photo is null)
                return ScanResult.Cancelled;
            var folder = IncomingFiles.NewBatchFolder(storage.DataPath, "scans");
            var path = Path.Combine(folder, "page-1.jpg");
            await using (var input = await photo.OpenReadAsync())
            await using (var output = File.Create(path))
                await input.CopyToAsync(output, ct);
            return new ScanResult(ScanOutcome.Scanned, [path]);
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException or NotSupportedException
                                       or UnauthorizedAccessException or IOException or Microsoft.Maui.ApplicationModel.PermissionException)
        {
            Android.Util.Log.Warn("ArgoBooks", $"The camera could not take a photo: {ex.Message}");
            return new ScanResult(ScanOutcome.Unavailable, [], Message: CannotRunMessage);
        }
    }

    private (int MaxPages, bool WantPdf) ReadLaunch()
    {
        var parts = (preferences.GetString(LaunchKey) ?? string.Empty).Split('|');
        var maxPages = parts.Length > 0 && int.TryParse(parts[0], out var pages) ? pages : 25;
        var wantPdf = parts.Length > 1 && bool.TryParse(parts[1], out var pdf) && pdf;
        return (maxPages, wantPdf);
    }

    private ScanResult Save(GmsDocumentScanningResult? result, int maxPages, bool wantPdf, bool recovered)
    {
        var pages = result?.Pages;
        if (pages is null || pages.Count == 0)
            return ScanResult.Cancelled;

        var folder = IncomingFiles.NewBatchFolder(storage.DataPath, "scans");
        var files = new List<string>();
        // Some phones ignore the page limit, so every page the person scanned is kept rather than cut off.
        foreach (var page in pages)
        {
            if (page?.ImageUri is not { } uri)
                continue;
            var path = Path.Combine(folder, $"page-{files.Count + 1}.jpg");
            MoveIn(uri, path);
            files.Add(path);
        }
        if (files.Count > maxPages)
            Android.Util.Log.Info("ArgoBooks", $"The scanner returned {files.Count} pages for a limit of {maxPages}.");

        string? pdf = null;
        if (wantPdf && result?.GetPdf()?.Uri is { } pdfUri)
        {
            pdf = Path.Combine(folder, "scan.pdf");
            MoveIn(pdfUri, pdf);
        }

        if (files.Count == 0)
            return ScanResult.Cancelled;
        WriteRecord(Path.Combine(folder, RecordName), new ScanRecord(DateTime.UtcNow, files, pdf, recovered, Taken: false));
        return new ScanResult(ScanOutcome.Scanned, files, pdf);
    }

    // The scanner leaves its files in this app's cache, which Android may clear, so they move into app storage at once.
    private static void MoveIn(Android.Net.Uri uri, string target)
    {
        var temp = target + ".tmp";
        if (uri.Scheme == "file" && uri.Path is { } source && File.Exists(source))
        {
            try
            {
                File.Move(source, temp, overwrite: true);
            }
            catch (IOException)
            {
                File.Copy(source, temp, overwrite: true);
                File.Delete(source);
            }
        }
        else
        {
            var resolver = Application.Context.ContentResolver ?? throw new IOException("The scanned page could not be opened.");
            using var input = resolver.OpenInputStream(uri) ?? throw new IOException("The scanned page could not be opened.");
            using var output = File.Create(temp);
            input.CopyTo(output);
        }
        File.Move(temp, target, overwrite: true);
    }

    private static void WriteRecord(string path, ScanRecord record)
    {
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(record));
        File.Move(temp, path, overwrite: true);
    }

    private sealed record ScanRecord(DateTime SavedAt, List<string> Pages, string? Pdf, bool Recovered, bool Taken);
}
