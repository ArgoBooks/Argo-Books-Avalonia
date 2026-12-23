using System;
using System.Collections.Generic;
using System.IO;
using Android.Content;
using Android.Graphics;
using Android.Provider;
using Path = System.IO.Path;

namespace ArgoBooks.Mobile.Services;

/// <summary>A photo or PDF from another app, copied into app storage.</summary>
public sealed record IncomingFile(string Path, string FileName, string MimeType, long Length);

/// <summary>Copies photos and PDFs that other apps hand over into app storage, checking what each file really is.</summary>
public static class IncomingFiles
{
    // The size of Gemini's whole inline request, so anything bigger could never be read anyway.
    public const long MaxBytes = 20L * 1024 * 1024;

    /// <summary>Makes a new folder for one batch under the app's data folder, such as files/shared/&lt;id&gt;.</summary>
    public static string NewBatchFolder(string dataPath, string area)
    {
        var folder = Path.Combine(dataPath, area, DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }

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
        if (size > MaxBytes)
            return null;

        var temp = Path.Combine(folder, $".incoming-{index}");
        using (var input = resolver.OpenInputStream(uri) ?? throw new IOException("The file could not be opened."))
        using (var output = File.Create(temp))
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                total += read;
                if (total > MaxBytes)
                {
                    output.Dispose();
                    File.Delete(temp);
                    return null;
                }
                output.Write(buffer, 0, read);
            }
        }

        var kind = Sniff(temp);
        if (kind is null)
        {
            File.Delete(temp);
            return null;
        }

        var baseName = SafeBaseName(displayName, index);
        if (kind == "heic")
            return ConvertHeic(temp, Path.Combine(folder, $"{index}-{baseName}.jpg"), baseName);

        var (extension, mime) = kind switch
        {
            "pdf" => (".pdf", "application/pdf"),
            "png" => (".png", "image/png"),
            "webp" => (".webp", "image/webp"),
            _ => (".jpg", "image/jpeg"),
        };
        var path = Path.Combine(folder, $"{index}-{baseName}{extension}");
        File.Move(temp, path, overwrite: true);
        return new IncomingFile(path, baseName + extension, mime, new FileInfo(path).Length);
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

    /// <summary>Reads the first bytes, because the type another app claims can be wrong.</summary>
    public static string? Sniff(string path)
    {
        var head = new byte[16];
        int count;
        using (var stream = File.OpenRead(path))
            count = stream.Read(head, 0, head.Length);
        if (count >= 4 && head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F')
            return "pdf";
        if (count >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
            return "jpeg";
        if (count >= 4 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47)
            return "png";
        if (count >= 12 && head[0] == 'R' && head[1] == 'I' && head[2] == 'F' && head[3] == 'F'
            && head[8] == 'W' && head[9] == 'E' && head[10] == 'B' && head[11] == 'P')
            return "webp";
        if (count >= 12 && head[4] == 'f' && head[5] == 't' && head[6] == 'y' && head[7] == 'p')
        {
            var brand = System.Text.Encoding.ASCII.GetString(head, 8, 4);
            if (brand is "heic" or "heix" or "hevc" or "hevx" or "mif1" or "msf1")
                return "heic";
        }
        return null;
    }

    // The app's image code can't read HEIC, so Android's own decoder turns it into a JPEG here.
    private static IncomingFile? ConvertHeic(string source, string target, string baseName)
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(28))
                return null;
            using var bitmap = ImageDecoder.DecodeBitmap(ImageDecoder.CreateSource(new Java.IO.File(source)));
            using (var output = File.Create(target))
                bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 90, output);
            return new IncomingFile(target, baseName + ".jpg", "image/jpeg", new FileInfo(target).Length);
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.Exception)
        {
            return null;
        }
        finally
        {
            File.Delete(source);
        }
    }

    private static string SafeBaseName(string? displayName, int index)
    {
        var name = Path.GetFileNameWithoutExtension(displayName ?? string.Empty);
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '-');
        name = name.Trim().Trim('.');
        if (name.Length > 60)
            name = name[..60];
        return name.Length == 0 ? $"file-{index}" : name;
    }
}
