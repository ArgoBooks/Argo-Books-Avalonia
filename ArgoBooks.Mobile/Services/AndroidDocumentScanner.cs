using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Gms.Extensions;
using ArgoBooks.Mobile.UI.Platform;
using Net.Google.MLKit.Vision.DocumentScanner;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Google's document scanner (ML Kit): it finds the page edges, crops and straightens each page, and can import from the gallery.</summary>
public sealed class AndroidDocumentScanner(IAppStorage storage) : IDocumentScanner
{
    // ML Kit's scanner only hands out an IntentSender, so its result comes back through MainActivity.OnActivityResult.
    private const int RequestCode = 4210;

    private TaskCompletionSource<ScanResult>? _pending;
    private ScanOptions _options = new();

    public bool IsAvailable => true;

    public async Task<ScanResult> ScanAsync(ScanOptions options, CancellationToken ct = default)
    {
        var activity = MauiPlatform.CurrentActivity;
        if (activity is null)
            return new ScanResult(ScanOutcome.Unavailable, []);
        if (_pending is not null)
            return new ScanResult(ScanOutcome.Failed, [], Message: "The scanner is already open.");

        var builder = new GmsDocumentScannerOptions.Builder()
            .SetGalleryImportAllowed(options.AllowGalleryImport)
            .SetPageLimit(Math.Max(1, options.MaxPages))
            .SetScannerMode(GmsDocumentScannerOptions.ScannerModeFull);
        builder = options.WantPdf
            ? builder.SetResultFormats(GmsDocumentScannerOptions.ResultFormatJpeg, new[] { GmsDocumentScannerOptions.ResultFormatPdf })
            : builder.SetResultFormats(GmsDocumentScannerOptions.ResultFormatJpeg);
        var scanner = GmsDocumentScanning.GetClient(builder.Build());

        IntentSender intentSender;
        try
        {
            intentSender = await scanner.GetStartScanIntent(activity).AsAsync<IntentSender>();
        }
        catch (Java.Lang.Exception)
        {
            return new ScanResult(ScanOutcome.Unavailable, [], Message: "The scanner isn't ready on this phone yet.");
        }

        _options = options;
        _pending = new TaskCompletionSource<ScanResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = ct.Register(() => _pending?.TrySetResult(ScanResult.Cancelled));
        activity.StartIntentSenderForResult(intentSender, RequestCode, null, 0, 0, 0);
        return await _pending.Task;
    }

    public IReadOnlyList<ScanResult> TakeRecoveredScans() => [];

    /// <summary>Called from MainActivity.OnActivityResult; ignores results meant for anything else.</summary>
    public void HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestCode)
            return;
        var pending = _pending;
        _pending = null;
        if (pending is null)
            return;

        if (resultCode != Result.Ok)
        {
            pending.TrySetResult(ScanResult.Cancelled);
            return;
        }

        try
        {
            pending.TrySetResult(SaveResult(GmsDocumentScanningResult.FromActivityResultIntent(data)));
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception or UnauthorizedAccessException)
        {
            pending.TrySetResult(new ScanResult(ScanOutcome.Failed, [], Message: "The scan couldn't be saved on this phone. Check there's free space, then try again."));
        }
    }

    private ScanResult SaveResult(GmsDocumentScanningResult? result)
    {
        var resolver = Android.App.Application.Context.ContentResolver;
        var pages = result?.Pages;
        if (resolver is null || pages is null || pages.Count == 0)
            return ScanResult.Cancelled;

        // The scanner's own files sit in its cache, which Android may clear, so every page is copied into app storage.
        var folder = Path.Combine(storage.DataPath, "scans", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var files = new List<string>();
        foreach (var page in pages)
        {
            if (page?.ImageUri is not { } uri || files.Count >= _options.MaxPages)
                continue;
            var path = Path.Combine(folder, $"page-{files.Count + 1}.jpg");
            Copy(resolver, uri, path);
            files.Add(path);
        }

        string? pdf = null;
        if (_options.WantPdf && result?.GetPdf()?.Uri is { } pdfUri)
        {
            pdf = Path.Combine(folder, "scan.pdf");
            Copy(resolver, pdfUri, pdf);
        }

        return files.Count == 0 ? ScanResult.Cancelled : new ScanResult(ScanOutcome.Scanned, files, pdf);
    }

    private static void Copy(ContentResolver resolver, Android.Net.Uri uri, string path)
    {
        using var input = resolver.OpenInputStream(uri) ?? throw new IOException("The scanned page could not be opened.");
        using var output = File.Create(path);
        input.CopyTo(output);
    }
}
