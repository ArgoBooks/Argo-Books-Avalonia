using System.Text;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>What a save dialog came to: whether the file was written, and what to tell the owner.</summary>
public sealed record IeSavedFile(bool Written, string? Message);

/// <summary>A file chosen to import, with its name and its text.</summary>
public sealed record IeChosenFile(string Name, string Text);

/// <summary>The files chosen to import, or why they couldn't be read.</summary>
public sealed record IeChosenFiles(IReadOnlyList<IeChosenFile> Files, string? Error = null);

/// <summary>The save and open dialogs the Irish filing windows use; tests give their own.</summary>
public interface IIeFileDialogs
{
    /// <summary>Asks where to save a file for ROS or the MyFutureFund portal and writes it.</summary>
    Task<IeSavedFile> SaveJsonAsync(string title, string fileName, byte[] bytes);

    /// <summary>Asks for files to import and reads each one as text; no files when nothing was chosen.</summary>
    Task<IeChosenFiles> OpenAsync(string title, string typeName, IReadOnlyList<string> patterns, bool many);
}

/// <summary>The app's own dialogs for the Irish filing windows.</summary>
public sealed class IePayrollDialogs : IIeFileDialogs
{
    public static IePayrollDialogs Shared { get; } = new();

    public async Task<IeSavedFile> SaveJsonAsync(string title, string fileName, byte[] bytes)
    {
        bool written = false;
        string? message = await IePayrollFiles.SaveAsync(title, fileName, "json", "JSON file".Translate(), () => bytes,
            "Saving an Irish payroll file", saved =>
            {
                written = true;
                return "Saved {0}.".TranslateFormat(saved);
            });
        return new IeSavedFile(written, message);
    }

    public async Task<IeChosenFiles> OpenAsync(string title, string typeName, IReadOnlyList<string> patterns, bool many)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return new IeChosenFiles([]);

        try
        {
            var picked = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = many,
                FileTypeFilter = [new FilePickerFileType(typeName) { Patterns = [.. patterns] }],
            });

            var files = new List<IeChosenFile>();
            foreach (IStorageFile file in picked)
            {
                await using Stream stream = await file.OpenReadAsync();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                files.Add(new IeChosenFile(file.Name, await reader.ReadToEndAsync()));
            }
            return new IeChosenFiles(files);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Import, "Reading an Irish payroll file");
            return new IeChosenFiles([], "Could not read the file: {0}".TranslateFormat(ErrorText.For(ex)));
        }
    }
}
