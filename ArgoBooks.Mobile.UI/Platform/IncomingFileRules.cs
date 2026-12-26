namespace ArgoBooks.Mobile.UI.Platform;

/// <summary>A photo or PDF from another app, copied into app storage.</summary>
public sealed record IncomingFile(string Path, string FileName, string MimeType, long Length);

/// <summary>The checks every photo or PDF handed over by another app goes through before the app keeps it.</summary>
public static class IncomingFileRules
{
    // The size of Gemini's whole inline request, so anything bigger could never be read anyway.
    public const long MaxBytes = 20L * 1024 * 1024;

    /// <summary>Makes a new folder for one batch under the app's data folder, such as shared/&lt;id&gt;.</summary>
    public static string NewBatchFolder(string dataPath, string area)
    {
        var folder = Path.Combine(dataPath, area, DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Copies a stream into a file, giving up and deleting the file once it passes the size limit.</summary>
    public static bool CopyCapped(Stream input, string target)
    {
        using (var output = File.Create(target))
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
                    File.Delete(target);
                    return false;
                }
                output.Write(buffer, 0, read);
            }
        }
        return true;
    }

    /// <summary>Names and keeps a copied file when it really is a photo or PDF, turning HEIC into JPEG with the phone's own decoder; anything else is deleted.</summary>
    /// <param name="convertHeic">Writes the first path's HEIC photo to the second path as a JPEG, returning false when it can't.</param>
    public static IncomingFile? Keep(string temp, string folder, int index, string? displayName, Func<string, string, bool> convertHeic)
    {
        var kind = Sniff(temp);
        if (kind is null)
        {
            File.Delete(temp);
            return null;
        }

        var baseName = SafeBaseName(displayName, index);
        if (kind == "heic")
        {
            var target = Path.Combine(folder, $"{index}-{baseName}.jpg");
            try
            {
                return convertHeic(temp, target) && File.Exists(target)
                    ? new IncomingFile(target, baseName + ".jpg", "image/jpeg", new FileInfo(target).Length)
                    : null;
            }
            finally
            {
                File.Delete(temp);
            }
        }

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

    /// <summary>A file name without its extension that is safe on every phone, falling back to file-N.</summary>
    public static string SafeBaseName(string? displayName, int index)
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
