using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ArgoBooks.Mobile.UI.Platform;
using DevicePlatform = Microsoft.Maui.Devices.DevicePlatform;
using FilePickerFileType = Microsoft.Maui.Storage.FilePickerFileType;
using FileResult = Microsoft.Maui.Storage.FileResult;
using MauiFilePicker = Microsoft.Maui.Storage.FilePicker;
using PickOptions = Microsoft.Maui.Storage.PickOptions;

namespace ArgoBooks.Mobile.Services;

/// <summary>Android's file chooser for photos and PDFs; each pick is copied into app storage because the links it returns expire.</summary>
public sealed class AndroidFilePicker(IAppStorage storage) : IFilePicker
{
    private static readonly FilePickerFileType Photos = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.Android] = ["image/*"],
    });

    private static readonly FilePickerFileType PhotosOrPdf = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.Android] = ["image/*", "application/pdf"],
    });

    public async Task<IReadOnlyList<PickedFile>> PickAsync(PickRequest request, CancellationToken ct = default)
    {
        var options = new PickOptions { FileTypes = request.Kind == PickKind.Photos ? Photos : PhotosOrPdf };
        var picked = new List<FileResult>();
        try
        {
            if (request.AllowMultiple)
            {
                foreach (var result in await MauiFilePicker.Default.PickMultipleAsync(options) ?? [])
                {
                    if (result is not null)
                        picked.Add(result);
                }
            }
            else if (await MauiFilePicker.Default.PickAsync(options) is { } single)
            {
                picked.Add(single);
            }
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            return [];
        }

        var folder = Path.Combine(storage.DataPath, "picked", Guid.NewGuid().ToString("N"));
        var files = new List<PickedFile>();
        foreach (var result in picked)
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileName(result.FileName);
            var path = Path.Combine(folder, $"{files.Count + 1}-{name}");
            try
            {
                Directory.CreateDirectory(folder);
                await using var input = await result.OpenReadAsync();
                await using var output = File.Create(path);
                await input.CopyToAsync(output, ct);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Java.Lang.Exception)
            {
                // A file that can't be read or stored is left out; the others still arrive.
                continue;
            }

            var mime = string.IsNullOrEmpty(result.ContentType) ? GuessMime(name) : result.ContentType;
            files.Add(new PickedFile(path, name, mime, new FileInfo(path).Length));
        }
        return files;
    }

    private static string GuessMime(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        _ => "image/jpeg",
    };
}
