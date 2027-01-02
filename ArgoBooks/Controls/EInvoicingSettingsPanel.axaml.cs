using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Controls;

/// <summary>The E-invoicing settings tab's page. Its buttons open the file and folder pickers the view model can't.</summary>
public partial class EInvoicingSettingsPanel : UserControl
{
    // A certificate file holds a key and a chain, and none is anywhere near this size.
    private const long MaxCertificateBytes = 1024 * 1024;

    public EInvoicingSettingsPanel()
    {
        InitializeComponent();
    }

    private EInvoicingSettingsViewModel? ViewModel => DataContext as EInvoicingSettingsViewModel;

    private IStorageProvider? Storage => TopLevel.GetTopLevel(this)?.StorageProvider;

    private async void ChooseCertificate_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Control { DataContext: EInvoicingCertificateSlot slot } || Storage is not { } storage)
            return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose a certificate file".Translate(),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("PKCS #12") { Patterns = ["*.p12", "*.pfx"] }]
            });
            if (files.Count == 0)
                return;
            await using var stream = await files[0].OpenReadAsync();
            if (stream.CanSeek && stream.Length > MaxCertificateBytes)
                return;
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory);
            slot.SetFile(memory.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "E-invoicing certificate file");
        }
    }

    private void RemoveCertificate_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: EInvoicingCertificateSlot slot })
            slot.Remove();
    }

    private async void ChooseFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || Storage is not { } storage)
            return;
        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose where to save e-invoices".Translate(),
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            vm.SaveFolder = path;
    }

    private async void SaveAudit_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || Storage is not { } storage || vm.BuildAuditExport() is not { } export)
            return;
        try
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the audit export".Translate(),
                SuggestedFileName = export.FileName,
                DefaultExtension = "zip",
                FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }]
            });
            if (file?.TryGetLocalPath() is not { } path)
                return;
            await using (var stream = FileAccessHelper.Create(path, useAsync: true))
                await stream.WriteAsync(export.Zip);
            vm.AuditMessage = "Saved {0} invoices.".TranslateFormat(export.Count);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "NAV audit export");
            vm.AuditMessage = "Argo Books couldn't save the file there. Choose another folder.".Translate();
        }
    }

    private void StepLink_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: EInvoicingStep { Url: { } url } })
            UrlHelper.SafeOpenUrl(url);
    }
}
