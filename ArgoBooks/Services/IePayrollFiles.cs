using System.Text;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>Saves Ireland's payroll files: the RPN requests, the payroll submissions and corrections for ROS, Enhanced Reporting, and the MyFutureFund contribution file.</summary>
public static class IePayrollFiles
{
    /// <summary>Asks where to save a JSON file for ROS or the MyFutureFund portal and writes it as UTF-8.</summary>
    /// <returns>What to tell the owner: where the file went, or null when nothing happened.</returns>
    public static Task<string?> SaveJsonAsync(string title, string fileName, Func<string> json, string errorContext, Func<string, string> saved) =>
        SaveAsync(title, fileName, "json", "JSON file".Translate(), () => new UTF8Encoding(false).GetBytes(json()), errorContext, saved);

    /// <summary>Asks where to save a PDF and writes it.</summary>
    public static Task<string?> SavePdfAsync(string title, string fileName, Func<byte[]> bytes, string errorContext) =>
        SaveAsync(title, fileName, "pdf", "PDF file".Translate(), bytes, errorContext, saved => "Saved {0}.".TranslateFormat(saved));

    /// <summary>Asks where to save a file and writes it; without the payroll plan it opens the upgrade window instead.</summary>
    /// <param name="saved">The message for the file's name once it is written.</param>
    /// <returns>What to tell the owner: where the file went, or null when nothing happened.</returns>
    public static async Task<string?> SaveAsync(string title, string fileName, string extension, string typeName, Func<byte[]> bytes,
        string errorContext, Func<string, string> saved)
    {
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return null;
        }

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return null;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = fileName,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] }],
            });
            if (file == null)
                return null;
            byte[] content = await Task.Run(bytes);
            await File.WriteAllBytesAsync(file.Path.LocalPath, content);
            return saved(file.Name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, errorContext);
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }
}
