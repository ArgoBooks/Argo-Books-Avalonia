using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>Saves the .dat files BIR's modules read, under the names BIR gives them, into a folder the owner picks.</summary>
public static class BirDatFiles
{
    /// <summary>Asks for a folder and writes every file into it, replacing any file of the same name.</summary>
    /// <returns>What to tell the owner, or null when nothing was saved.</returns>
    public static async Task<string?> SaveAsync(string title, IReadOnlyList<BirDatFile> files, Func<int, string, string> savedMessage, string errorTag)
    {
        if (files.Count == 0)
            return null;
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return null;
        try
        {
            var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
            if (folders.Count == 0)
                return null;
            string folder = folders[0].Path.LocalPath;
            foreach (BirDatFile file in files)
                await File.WriteAllBytesAsync(Path.Combine(folder, file.Name), file.Bytes);
            return savedMessage(files.Count, folder);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, errorTag);
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }
}
