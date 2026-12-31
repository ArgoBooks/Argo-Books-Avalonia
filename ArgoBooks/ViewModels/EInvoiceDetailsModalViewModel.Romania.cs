using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Romanian;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Romania's file route in the details window: noting the upload index from SPV, adding ANAF's answer and saving its signed copy.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string AddUploadIndex = "AddUploadIndex";
    public const string AddAnafAnswer = "AddAnafAnswer";
    public const string DownloadSigned = "DownloadSigned";

    /// <summary>Asks the owner for the ZIP they downloaded from SPV; null when they cancel.</summary>
    internal Func<Task<(string Name, byte[] Content)?>> PickAnafAnswer { get; set; } = PickAnafAnswerWithPickerAsync;

    [ObservableProperty]
    private bool _isUploadIndexPanelOpen;

    [ObservableProperty]
    private string _uploadIndex = string.Empty;

    private void AddRomaniaActions(EInvoiceRecord record, Action<string, string, bool> add)
    {
        if (record.Country != EInvoiceCountry.Romania)
            return;
        switch (record.Status)
        {
            case EInvoiceStatus.Exported:
                add(AddAnafAnswer, "Add ANAF's answer".Translate(), false);
                add(AddUploadIndex, "Add the upload index".Translate(), true);
                break;
            case EInvoiceStatus.Sending when RomaniaUploads.CanAddAnswer(record):
                add(AddAnafAnswer, "Add ANAF's answer".Translate(), true);
                break;
            case EInvoiceStatus.Accepted when SignedCopy(record) != null:
                add(DownloadSigned, "Download ANAF's signed copy".Translate(), false);
                break;
        }
    }

    private static EInvoiceReceipt? SignedCopy(EInvoiceRecord record) =>
        record.Status == EInvoiceStatus.Accepted ? record.Receipts.LastOrDefault(r => r.Kind == "ZIP" && r.Content.Length > 0) : null;

    private async Task RunRomaniaAction(string key, EInvoiceRecord record)
    {
        switch (key)
        {
            case AddUploadIndex:
                UploadIndex = string.Empty;
                IsUploadIndexPanelOpen = true;
                break;
            case AddAnafAnswer:
                await AddAnafAnswerAsync(record);
                break;
            case DownloadSigned when SignedCopy(record) is { } signed:
                await SaveFile(signed.FileName, signed.Content);
                break;
        }
    }

    [RelayCommand]
    private void SaveUploadIndex()
    {
        if (Record is not { } record)
            return;
        if (!RomaniaUploads.RecordUploadIndex(record, UploadIndex, _now()))
        {
            Message = "Type the upload index SPV showed, which is a number.".Translate();
            return;
        }
        IsUploadIndexPanelOpen = false;
        Changed("Upload index saved. Add ANAF's answer from SPV when it is ready.".Translate());
    }

    private async Task AddAnafAnswerAsync(EInvoiceRecord record)
    {
        if (await PickAnafAnswer() is not { } file)
            return;
        var issuedOn = _note?.Date ?? _invoice?.IssueDate ?? _now();
        var added = RomaniaUploads.AddAnswer(record, file.Content, file.Name, _now(), issuedOn);
        switch (added)
        {
            case AnafAnswerAdded.Accepted:
                IsUploadIndexPanelOpen = false;
                Changed("ANAF's answer was added. ANAF accepted the invoice.".Translate());
                break;
            case AnafAnswerAdded.Rejected:
                IsUploadIndexPanelOpen = false;
                Changed("ANAF's answer was added. ANAF rejected the invoice, so see what to fix below.".Translate());
                break;
            case AnafAnswerAdded.OtherUpload:
                Message = "That answer is for a different upload.".Translate();
                break;
            case AnafAnswerAdded.NotAnAnswer:
                Message = "That file isn't one of ANAF's answers. Choose the ZIP you downloaded from SPV.".Translate();
                break;
            default:
                Message = "This invoice isn't waiting for ANAF's answer.".Translate();
                break;
        }
    }

    private static async Task<(string Name, byte[] Content)?> PickAnafAnswerWithPickerAsync()
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return null;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose ANAF's answer from SPV".Translate(),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("ANAF's answer (.zip)".Translate()) { Patterns = ["*.zip"] }]
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { Length: > 0 } path)
            return null;
        return (Path.GetFileName(path), await File.ReadAllBytesAsync(path));
    }
}
