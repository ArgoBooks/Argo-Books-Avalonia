using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ArgoBooks.Controls;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Services;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;

namespace ArgoBooks.Modals;

/// <summary>The credit and debit note editor, and the view of a note already issued.</summary>
public partial class GstNoteModal : UserControl
{
    private GstNoteModalViewModel? _watched;

    public GstNoteModal()
    {
        InitializeComponent();

        var paper = this.FindControl<InvoicePreviewControl>("NotePaper")!;
        PaperEditorWiring.Attach(this, paper);
        var sidebar = this.FindControl<IndiaNoteSidebar>("NoteSidebar")!;
        sidebar.SaveAsDraftClicked += async (_, _) => await Run(vm => vm.SaveAsDraftCommand);
        sidebar.CreateAndSendClicked += async (_, _) => await Run(vm => vm.CreateAndSendCommand);
        sidebar.DownloadPdfClicked += async (_, _) => await DownloadAsync();
        DataContextChanged += (_, _) => Watch();
    }

    // What is still being typed on the paper goes into the note before it is saved.
    private async Task Run(Func<GstNoteModalViewModel, CommunityToolkit.Mvvm.Input.IAsyncRelayCommand> command)
    {
        if (DataContext is not GstNoteModalViewModel vm) return;
        await this.FindControl<InvoicePreviewControl>("NotePaper")!.CommitPendingEditsAsync();
        await command(vm).ExecuteAsync(null);
    }

    private void Watch()
    {
        if (_watched != null) _watched.PropertyChanged -= OnViewModelChanged;
        _watched = DataContext as GstNoteModalViewModel;
        if (_watched != null) _watched.PropertyChanged += OnViewModelChanged;
    }

    // The tab's Download shows the note and saves its PDF once the paper has drawn it.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GstNoteModalViewModel.PreviewHtml) || _watched is not { DownloadWhenShown: true } vm || vm.PreviewHtml.Length == 0)
            return;
        vm.DownloadWhenShown = false;
        DispatcherTimer.RunOnce(() => _ = DownloadAsync(), TimeSpan.FromMilliseconds(900));
    }

    private async Task DownloadAsync()
    {
        if (DataContext is not GstNoteModalViewModel vm) return;
        var paper = this.FindControl<InvoicePreviewControl>("NotePaper");
        if (paper == null) return;

        try
        {
            if (vm.IsEditing)
                await paper.CommitPendingEditsAsync();

            await using var pdf = await paper.RenderPdfAsync(freePlanLine: MadeWithArgoBooks.Prints(!App.HasPremiumFeatures));
            if (pdf == null)
            {
                App.AddNotification(
                    "Download unavailable".Translate(),
                    "Open the invoice in your browser and print it to PDF from there.".Translate(),
                    NotificationType.Warning);
                return;
            }

            var window = Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop ? desktop.MainWindow : null;
            if (window?.StorageProvider == null) return;

            var saved = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save note PDF".Translate(),
                SuggestedFileName = vm.PdfFileName,
                DefaultExtension = "pdf",
                FileTypeChoices = [Utilities.FilePickerTypes.PdfFileType]
            });
            if (saved == null) return;

            await using var file = FileAccessHelper.Create(saved.Path.LocalPath, useAsync: true);
            await pdf.CopyToAsync(file);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "CorrectionNote.DownloadPdf");
            App.AddNotification("Could not save the PDF".Translate(), ErrorText.For(ex), NotificationType.Warning);
        }
    }
}
