using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Italian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// The expense window's card for an Italian company's purchase from a supplier abroad: the TD17 to TD19 self-invoice it sends SdI,
/// its deadline and where it stands.
/// </summary>
public partial class ItalySelfInvoiceViewModel(Func<CompanyData?> data, Func<Expense?> saved, Func<Expense> form, Func<bool> hasUnsavedChanges)
    : ObservableObject
{
    internal SalesTaxRulesService? Rules { get; set; }

    internal Func<DateTime> Now { get; set; } = () => DateTime.UtcNow;

    /// <summary>Keeps the issued self-invoice in the company file at once, since it is already on its way to SdI.</summary>
    internal Func<Task> Save { get; set; } = SaveCompanyAsync;

    internal Func<Task> RunOutbox { get; set; } = () => App.RunEInvoiceOutboxAsync();

    internal Func<string, byte[], Task<bool>> SaveFile { get; set; } = SaveWithPickerAsync;

    public IReadOnlyList<EInvoicingChoice<string>> Types { get; } =
    [
        new("TD17", "TD17, services from abroad".Translate()),
        new("TD18", "TD18, goods from another EU country".Translate()),
        new("TD19", "TD19, goods already in Italy from a foreign supplier".Translate())
    ];

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private string _intro = string.Empty;

    [ObservableProperty]
    private EInvoicingChoice<string>? _selectedType;

    [ObservableProperty]
    private bool _canChooseType;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _isProblem;

    [ObservableProperty]
    private string? _saveFirst;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(IssueCommand))]
    private bool _canIssue;

    [ObservableProperty]
    private bool _canSaveFile;

    [ObservableProperty]
    private bool _canMarkSent;

    [ObservableProperty]
    private bool _isIssuing;

    /// <summary>Works the card out again from the saved expense and the supplier and date on the form.</summary>
    public void Refresh()
    {
        var company = data();
        var expense = saved();
        var current = form();
        var probe = new Expense { Id = current.Id, SupplierId = current.SupplierId, Date = current.Date, SelfInvoice = expense?.SelfInvoice };
        IsShown = company != null && EInvoiceIssuer.SelfInvoiceShows(company, probe);
        if (!IsShown || company == null)
            return;

        var self = expense?.SelfInvoice;
        var record = self?.Record;
        var deadline = record?.Deadline ?? EInvoiceDeadlines.SelfInvoice(current.Date);
        var by = DateFormatService.Format(deadline);
        Intro = "A purchase from a supplier abroad: send SdI a self-invoice adding the Italian VAT by {0}.".TranslateFormat(by);

        var applies = expense != null && EInvoiceIssuer.SelfInvoiceApplies(company, expense);
        CanChooseType = applies;
        var type = self?.DocumentType ?? (expense != null ? EInvoiceIssuer.SuggestedSelfInvoiceType(company, expense) : "TD17");
        if (!applies || SelectedType == null)
            SelectedType = Types.FirstOrDefault(t => t.Value == type) ?? Types[0];

        SaveFirst = expense == null ? "Save the expense first, then issue its self-invoice.".Translate() : null;
        CanIssue = applies;
        CanSaveFile = record?.File is { Length: > 0 };
        CanMarkSent = record != null && ItalyReceipts.CanMarkSent(record);

        IsProblem = record?.Status == EInvoiceStatus.Rejected;
        Status = record?.Status switch
        {
            null => "Not issued yet.".Translate(),
            EInvoiceStatus.Exported => "Self-invoice {0} is saved as a file. Upload it to SdI by {1}, then mark it sent.".TranslateFormat(self!.Number, by),
            EInvoiceStatus.WaitingToSend => "Self-invoice {0} is waiting to go to SdI.".TranslateFormat(self!.Number),
            EInvoiceStatus.Sending => "Self-invoice {0} went to SdI, waiting for its receipt.".TranslateFormat(self!.Number),
            EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered => "Self-invoice {0} was delivered by SdI.".TranslateFormat(self!.Number),
            EInvoiceStatus.Rejected when record.Problems.Count > 0 =>
                "The self-invoice can't go yet: {0}".TranslateFormat(string.Join(" ", record.Problems.Select(p => p.Meaning.Translate()))),
            EInvoiceStatus.Rejected => "SdI rejected self-invoice {0}. Fix the expense and issue it again by {1}.".TranslateFormat(self!.Number, by),
            _ => string.Empty
        };
    }

    [RelayCommand(CanExecute = nameof(CanIssue))]
    private async Task Issue()
    {
        if (data() is not { } company || saved() is not { } expense || SelectedType is not { } type || IsIssuing)
            return;
        if (hasUnsavedChanges())
        {
            SaveFirst = "Save your changes to the expense first, so the self-invoice matches it.".Translate();
            return;
        }
        IsIssuing = true;
        try
        {
            var issue = EInvoiceIssuer.IssueSelfInvoice(company, expense, type.Value, Rules);
            if (issue == null)
                return;
            await Save();
            if (issue.SelfInvoice.Record?.Status == EInvoiceStatus.WaitingToSend)
                await RunOutbox();
        }
        finally
        {
            IsIssuing = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task SaveTheFile()
    {
        if (saved()?.SelfInvoice?.Record is { File.Length: > 0 } record)
            await SaveFile(record.FileName ?? "self-invoice.xml", record.File);
    }

    [RelayCommand]
    private async Task MarkSent()
    {
        if (data() is not { } company || saved()?.SelfInvoice?.Record is not { } record)
            return;
        if (ItalyReceipts.MarkSent(company, record, Now()))
            await Save();
        Refresh();
    }

    private static async Task SaveCompanyAsync()
    {
        if (App.CompanyManager is not { } manager)
            return;
        manager.MarkChangedWithoutUndo();
        App.SuppressNextSavedFeedback();
        try
        {
            await manager.SaveCompanyAsync();
        }
        catch (Exception ex)
        {
            App.ReportInvoiceSaveFailure(ex);
        }
    }

    private static async Task<bool> SaveWithPickerAsync(string name, byte[] content)
    {
        if (App.DesktopMainWindow?.StorageProvider is not { } storage)
            return false;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the self-invoice file".Translate(),
            SuggestedFileName = name,
            DefaultExtension = "xml",
            FileTypeChoices = [new FilePickerFileType("XML") { Patterns = ["*.xml"] }]
        });
        if (file == null)
            return false;
        await File.WriteAllBytesAsync(file.Path.LocalPath, content);
        return true;
    }
}
