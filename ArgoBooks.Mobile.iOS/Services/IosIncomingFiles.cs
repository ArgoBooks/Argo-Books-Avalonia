using ArgoBooks.Mobile.UI.Platform;
using CoreGraphics;
using Foundation;
using UIKit;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>Copies photos and PDFs from other apps and the pickers into app storage, through the same checks as Android.</summary>
public static class IosIncomingFiles
{
    /// <summary>Copies each file in order; files that can't be read, are too big or aren't a photo or PDF are left out.</summary>
    public static List<IncomingFile> CopyAll(IReadOnlyList<(string Path, string? Name)> sources, string folder)
    {
        var files = new List<IncomingFile>();
        foreach (var (path, name) in sources)
        {
            try
            {
                if (Copy(path, name, folder, files.Count + 1) is { } file)
                    files.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"A shared file could not be copied: {ex.Message}");
            }
        }
        if (files.Count == 0)
            TryDeleteFolder(folder);
        return files;
    }

    /// <summary>Saves a picture as an upright JPEG, because some image code ignores the rotation a photo carries.</summary>
    public static bool SaveJpeg(UIImage image, string path, float quality = 0.9f)
    {
        var upright = image.Orientation == UIImageOrientation.Up ? image : Redraw(image);
        try
        {
            using var data = upright.AsJPEG(quality);
            return data is not null && data.Save(path, true, out _);
        }
        finally
        {
            if (!ReferenceEquals(upright, image))
                upright.Dispose();
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"A copied file could not be removed: {ex.Message}");
        }
    }

    private static IncomingFile? Copy(string path, string? name, string folder, int index)
    {
        if (new FileInfo(path).Length > IncomingFileRules.MaxBytes)
            return null;
        var temp = Path.Combine(folder, $".incoming-{index}");
        using (var input = File.OpenRead(path))
        {
            if (!IncomingFileRules.CopyCapped(input, temp))
                return null;
        }
        return IncomingFileRules.Keep(temp, folder, index, name, ConvertHeic);
    }

    // The app's image code can't read HEIC, so the iPhone's own decoder turns it into a JPEG here.
    private static bool ConvertHeic(string source, string target)
    {
        using var image = UIImage.FromFile(source);
        return image is not null && SaveJpeg(image, target);
    }

    private static UIImage Redraw(UIImage image)
    {
        var format = new UIGraphicsImageRendererFormat { Scale = image.CurrentScale, Opaque = true };
        using var renderer = new UIGraphicsImageRenderer(image.Size, format);
        return renderer.CreateImage(_ => image.Draw(new CGRect(CGPoint.Empty, image.Size)));
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
