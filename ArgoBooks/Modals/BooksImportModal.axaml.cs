using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Modals;

/// <summary>Modal explaining which files to export from Xero or MYOB AccountRight, and taking them in.</summary>
public partial class BooksImportModal : UserControl
{
    public BooksImportModal()
    {
        InitializeComponent();
        DropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        DropZone.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        e.DragEffects = DataContext is BooksImportModalViewModel vm && files != null
                        && files.Any(f => vm.IsAccepted(f.TryGetLocalPath()) || vm.IsExplained(f.TryGetLocalPath()))
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (DataContext is not BooksImportModalViewModel vm || e.DataTransfer.TryGetFiles() is not { } files)
            return;

        await vm.AddFilesAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }
}
