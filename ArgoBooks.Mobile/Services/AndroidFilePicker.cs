using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS.Ext;
using ArgoBooks.Mobile.UI.Platform;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Android's photo picker for photos and its document picker for PDFs and images; each pick is copied into app storage because the links expire.</summary>
public sealed class AndroidFilePicker(IAppStorage storage, SharedFileInbox inbox) : IFilePicker
{
    public const int PhotosRequestCode = 4211;
    public const int FilesRequestCode = 4212;

    private const string PickImagesAction = "android.provider.action.PICK_IMAGES";
    private const string PickImagesMaxExtra = "android.provider.extra.PICK_IMAGES_MAX";
    private const int MostPhotos = 25;

    private TaskCompletionSource<IReadOnlyList<PickedFile>>? _pending;

    /// <summary>Raised when files picked before Android restarted the app arrive with no screen waiting; they go to the shared-files inbox.</summary>
    public event EventHandler? RecoveredToInbox;

    public async Task<IReadOnlyList<PickedFile>> PickAsync(PickRequest request, CancellationToken ct = default)
    {
        if (MauiPlatform.CurrentActivity is not { } activity)
            return [];
        _pending?.TrySetResult([]);

        Intent intent;
        int requestCode;
        if (request.Kind == PickKind.Photos && PhotoPickerAvailable)
        {
            intent = new Intent(PickImagesAction);
            if (request.AllowMultiple)
                intent.PutExtra(PickImagesMaxExtra, MostPhotos);
            requestCode = PhotosRequestCode;
        }
        else
        {
            string[] types = request.Kind == PickKind.Photos ? ["image/*"] : ["application/pdf", "image/*"];
            intent = new Intent(Intent.ActionOpenDocument)
                .AddCategory(Intent.CategoryOpenable)
                .SetType(types.Length == 1 ? types[0] : "*/*")
                .PutExtra(Intent.ExtraMimeTypes, types)
                .PutExtra(Intent.ExtraAllowMultiple, request.AllowMultiple);
            requestCode = FilesRequestCode;
        }

        var pending = new TaskCompletionSource<IReadOnlyList<PickedFile>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        using var registration = ct.Register(() => pending.TrySetResult([]));
        try
        {
            activity.StartActivityForResult(intent, requestCode);
        }
        catch (ActivityNotFoundException)
        {
            _pending = null;
            return [];
        }
        return await pending.Task;
    }

    /// <summary>Called from MainActivity.OnActivityResult; false for results meant for anything else.</summary>
    public bool HandleActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (PhotosRequestCode or FilesRequestCode))
            return false;
        var pending = _pending;
        _pending = null;
        var uris = resultCode == Result.Ok ? Links(data) : [];
        if (uris.Count == 0)
        {
            pending?.TrySetResult([]);
            return true;
        }

        var resolver = Application.Context.ContentResolver!;
        // Copied off the screen thread while this screen still holds the right to read the links.
        _ = Task.Run(() =>
        {
            var folder = IncomingFiles.NewBatchFolder(storage.DataPath, "picked");
            var files = IncomingFiles.CopyAll(resolver, uris, folder);
            if (pending is not null)
            {
                pending.TrySetResult(files.Select(f => new PickedFile(f.Path, f.FileName, f.MimeType, f.Length)).ToList());
                return;
            }
            if (files.Count == 0)
                return;
            inbox.Add(files.Select(f => new SharedFile(f.Path, f.FileName, f.MimeType, DateTimeOffset.Now)));
            RecoveredToInbox?.Invoke(this, EventArgs.Empty);
        });
        return true;
    }

    // The photo picker is part of Android 13, and reaches Android 11 and 12 through system updates.
    private static bool PhotoPickerAvailable =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
        || (OperatingSystem.IsAndroidVersionAtLeast(30) && SdkExtensions.GetExtensionVersion(30) >= 2);

    private static List<Android.Net.Uri> Links(Intent? data)
    {
        var links = new List<Android.Net.Uri>();
        if (data?.ClipData is { } clip)
        {
            for (var i = 0; i < clip.ItemCount; i++)
            {
                if (clip.GetItemAt(i)?.Uri is { } uri)
                    links.Add(uri);
            }
        }
        if (links.Count == 0 && data?.Data is { } single)
            links.Add(single);
        return links;
    }
}
