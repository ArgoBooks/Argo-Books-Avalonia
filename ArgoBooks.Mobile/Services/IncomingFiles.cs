using System;
using System.Collections.Generic;
using System.IO;
using Android.Content;
using Android.Graphics;
using Android.Provider;
using ArgoBooks.Mobile.UI.Platform;
using Path = System.IO.Path;

namespace ArgoBooks.Mobile.Services;

/// <summary>Copies photos and PDFs that other apps hand over into app storage, checking what each file really is.</summary>
public static class IncomingFiles
{
    /// <summary>Makes a new folder for one batch under the app's data folder, such as files/shared/&lt;id&gt;.</summary>
    public static string NewBatchFolder(string dataPath, string area) => IncomingFileRules.NewBatchFolder(dataPath, area);

    /// <summary>Copies each link in order; files that can't be read, are too big or aren't a photo or PDF are left out.</summary>
    public static List<IncomingFile> CopyAll(ContentResolver resolver, IReadOnlyList<Android.Net.Uri> uris, string folder)
    {
        var files = new List<IncomingFile>();
        foreach (var uri in uris)
        {
            try
            {
                if (Copy(resolver, uri, folder, files.Count + 1) is { } file)
                    files.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Java.Lang.Exception)
            {
                Android.Util.Log.Warn("ArgoBooks", $"A shared file could not be copied: {ex.Message}");
            }
        }
        if (files.Count == 0)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }
        return files;
    }

    private static IncomingFile? Copy(ContentResolver resolver, Android.Net.Uri uri, string folder, int index)
    {
        var (displayName, size) = Describe(resolver, uri);
        if (size > IncomingFileRules.MaxBytes)
            return null;

        var temp = Path.Combine(folder, $".incoming-{index}");
        using (var input = resolver.OpenInputStream(uri) ?? throw new IOException("The file could not be opened."))
        {
            if (!IncomingFileRules.CopyCapped(input, temp))
                return null;
        }
        return IncomingFileRules.Keep(temp, folder, index, displayName, ConvertHeic);
    }

    private static (string? Name, long Size) Describe(ContentResolver resolver, Android.Net.Uri uri)
    {
        if (uri.Scheme == "file")
            return (uri.LastPathSegment, -1);
        try
        {
            using var cursor = resolver.Query(uri, [IOpenableColumns.DisplayName, IOpenableColumns.Size], null, null, null);
            if (cursor is null || !cursor.MoveToFirst())
                return (null, -1);
            var nameIndex = cursor.GetColumnIndex(IOpenableColumns.DisplayName);
            var sizeIndex = cursor.GetColumnIndex(IOpenableColumns.Size);
            var name = nameIndex >= 0 && !cursor.IsNull(nameIndex) ? cursor.GetString(nameIndex) : null;
            var size = sizeIndex >= 0 && !cursor.IsNull(sizeIndex) ? cursor.GetLong(sizeIndex) : -1;
            return (name, size);
        }
        catch (Java.Lang.Exception)
        {
            return (null, -1);
        }
    }

    // The app's image code can't read HEIC, so Android's own decoder turns it into a JPEG here.
    private static bool ConvertHeic(string source, string target)
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(28))
                return false;
            using var bitmap = ImageDecoder.DecodeBitmap(ImageDecoder.CreateSource(new Java.IO.File(source)));
            using (var output = File.Create(target))
                bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 90, output);
            return true;
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception)
        {
            return false;
        }
    }
}
