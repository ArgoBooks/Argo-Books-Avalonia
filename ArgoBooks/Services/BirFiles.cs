using System.Text;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>Saves the .csv copies of a Philippine company's books, the Standard Audit File BIR takes through ORUS.</summary>
public static class BirFiles
{
    /// <summary>Asks where to save the first file and writes any others beside it.</summary>
    /// <returns>What to tell the owner, or null when nothing was saved.</returns>
    public static async Task<string?> SaveCsvAsync(IReadOnlyList<(string Name, string Text)> files)
    {
        if (files.Count == 0)
            return null;
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return null;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = files.Count == 1 ? "Save the book".Translate() : "Save the books for ORUS".Translate(),
                SuggestedFileName = files[0].Name,
                DefaultExtension = "csv",
                FileTypeChoices = [new FilePickerFileType("CSV file".Translate()) { Patterns = ["*.csv"] }],
            });
            if (file == null)
                return null;
            string first = file.Path.LocalPath;
            await File.WriteAllTextAsync(first, files[0].Text, Encoding.UTF8);
            string folder = Path.GetDirectoryName(first) ?? string.Empty;
            foreach ((string name, string text) in files.Skip(1))
                await File.WriteAllTextAsync(Path.Combine(folder, name), text, Encoding.UTF8);
            return files.Count == 1
                ? "Saved {0}.".TranslateFormat(file.Name)
                : "Saved {0} files in {1}. Upload each one in ORUS.".TranslateFormat(files.Count, folder);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Bir.Csv");
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }
}
