using ArgoBooks.Localization;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Modals;

/// <summary>The supplier e-invoices a company received, with the side panel that turns one into an expense.</summary>
public partial class IncomingEInvoicesModal : UserControl
{
    // E-invoices come as XML or as a PDF with the XML inside; anything bigger than this is not one.
    private const long MaxFileSize = 25 * 1024 * 1024;

    public IncomingEInvoicesModal()
    {
        InitializeComponent();
        Card.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        Card.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        e.DragEffects = files != null && files.Any(f => f.TryGetLocalPath() != null) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is IncomingEInvoicesModalViewModel vm && e.DataTransfer.TryGetFiles() is { } files)
            vm.AddFiles(Read(files.Select(f => f.TryGetLocalPath()).OfType<string>()));
    }

    private async void OnAddFilesClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not IncomingEInvoicesModalViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            return;
        var picked = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add e-invoice files".Translate(),
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("E-invoices (.xml, .pdf)".Translate()) { Patterns = ["*.xml", "*.pdf"] }]
        });
        vm.AddFiles(Read(picked.Select(f => f.TryGetLocalPath()).OfType<string>()));
    }

    private static List<(string FileName, byte[] Content)> Read(IEnumerable<string> paths)
    {
        var files = new List<(string, byte[])>();
        foreach (var path in paths)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length <= MaxFileSize)
                    files.Add((Path.GetFileName(path), File.ReadAllBytes(path)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Reading an incoming e-invoice file");
            }
        }
        return files;
    }
}
