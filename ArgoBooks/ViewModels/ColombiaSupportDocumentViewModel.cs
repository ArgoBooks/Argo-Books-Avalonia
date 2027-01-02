using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Colombian;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Settings;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Colombia;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Core.Services.SalesTax;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>
/// The expense window's card for a Colombian company's purchase from a seller who isn't required to invoice:
/// the documento soporte it sends DIAN through its proveedor tecnológico, and where it stands.
/// </summary>
public partial class ColombiaSupportDocumentViewModel(Func<CompanyData?> data, Func<Expense?> saved, Func<Expense> form, Func<bool> hasUnsavedChanges)
    : ObservableObject
{
    public const string DocumentType = "05";

    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>Keeps the numbered document in the company file at once, since its number is used up.</summary>
    internal Func<Task> Save { get; set; } = SaveCompanyAsync;

    internal Func<string, Task<byte[]?>> PrintPdf { get; set; } = InvoicePdfService.PdfAsync;

    internal Func<string, byte[], Task<bool>> SaveFile { get; set; } = SaveWithPickerAsync;

    internal Func<Task> RunOutbox { get; set; } = () => App.RunEInvoiceOutboxAsync();

    // What stopped the last try before the document had a number, which the card shows until the next try.
    private string? _stopped;

    [ObservableProperty]
    private bool _isShown;

    [ObservableProperty]
    private bool _isNeeded;

    [ObservableProperty]
    private bool _canChoose;

    [ObservableProperty]
    private string _intro = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _isProblem;

    [ObservableProperty]
    private bool _isValidated;

    [ObservableProperty]
    private string? _cuds;

    [ObservableProperty]
    private string? _saveFirst;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(IssueCommand))]
    private bool _canIssue;

    [ObservableProperty]
    private bool _canPrint;

    [ObservableProperty]
    private bool _isIssuing;

    private bool _refreshing;

    partial void OnIsNeededChanged(bool value)
    {
        if (!_refreshing)
            Refresh();
    }

    /// <summary>Works the card out again from the saved expense and the supplier on the form.</summary>
    public void Refresh()
    {
        var company = data();
        var expense = saved();
        var current = form();
        IsShown = company != null && ColombiaInvoiceHtml.IsOn(company) && !string.IsNullOrEmpty(current.SupplierId);
        if (!IsShown || company == null)
            return;

        var self = expense?.SelfInvoice is { DocumentType: DocumentType } issued ? issued : null;
        var again = self?.Record?.Status == EInvoiceStatus.Rejected;
        var record = self?.Record;
        _refreshing = true;
        if (self != null)
            IsNeeded = true;
        _refreshing = false;
        CanChoose = self == null;
        if (self != null)
            _stopped = null;
        Intro = self == null
            ? "Buying from someone who isn't required to invoice? Send DIAN a documento soporte on the day of the purchase, so the cost and its IVA count.".Translate()
            : "This purchase is backed by documento soporte {0}.".TranslateFormat(self.Number);

        var dian = company.Settings.EInvoicing?.Colombia;
        var resolution = EInvoiceIssuer.SupportResolution(company, Now());
        var supplier = company.Suppliers.FirstOrDefault(s => s.Id == current.SupplierId);
        var problem = !IsNeeded || self != null ? null
            : resolution == null ? "Add a DIAN numbering resolution for support documents in Settings first.".Translate()
            : string.IsNullOrWhiteSpace(supplier?.TaxNumber) ? "Add the seller's NIT or cédula to the supplier first.".Translate()
            : _stopped;

        SaveFirst = IsNeeded && self == null && expense == null ? "Save the expense first, then issue its documento soporte.".Translate() : null;
        CanIssue = IsNeeded && (self == null || again) && expense != null && (problem == null || problem == _stopped);
        CanPrint = record != null;
        IsValidated = record?.Status == EInvoiceStatus.Accepted;
        Cuds = record?.Ids.Cufe;
        IsProblem = problem != null || record?.Status == EInvoiceStatus.Rejected;
        var provider = dian?.Provider ?? "Dataico";
        Status = problem ?? record?.Status switch
        {
            null when IsNeeded && resolution != null => "Not issued yet. It takes number {0}{1} of resolution {2}.".TranslateFormat(resolution.Prefix, resolution.Next, resolution.Number),
            null => string.Empty,
            EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending => "Documento soporte {0} is on its way to DIAN through {1}.".TranslateFormat(self!.Number, provider),
            EInvoiceStatus.Accepted => "DIAN validated documento soporte {0} on {1}.".TranslateFormat(self!.Number, DateFormatService.Format(record.DecidedAt ?? self.IssueDate)),
            EInvoiceStatus.Rejected when record.Problems.Count > 0 =>
                "DIAN rejected documento soporte {0}: {1}".TranslateFormat(self!.Number, string.Join(" ", record.Problems.Select(p => p.Meaning.Translate()))),
            EInvoiceStatus.Rejected => "DIAN rejected documento soporte {0}.".TranslateFormat(self!.Number),
            _ => string.Empty
        };
    }

    [RelayCommand(CanExecute = nameof(CanIssue))]
    private async Task Issue()
    {
        if (data() is not { } company || saved() is not { } expense || IsIssuing)
            return;
        if (hasUnsavedChanges())
        {
            SaveFirst = "Save your changes to the expense first, so the documento soporte matches it.".Translate();
            return;
        }
        IsIssuing = true;
        try
        {
            var issue = EInvoiceIssuer.IssueSupportDocument(company, expense, Now());
            if (issue == null)
                return;
            _stopped = issue.Stopped && expense.SelfInvoice == null
                ? string.Join(" ", issue.Problems.Select(p => p.Meaning.Translate()))
                : null;
            await Save();
            if (!issue.Stopped)
                await RunOutbox();
        }
        finally
        {
            IsIssuing = false;
            Refresh();
        }
    }

    [RelayCommand]
    private async Task SavePdf()
    {
        if (data() is not { } company || saved() is not { SelfInvoice: { } self } expense
            || company.Suppliers.FirstOrDefault(s => s.Id == expense.SupplierId) is not { } seller)
            return;
        var template = InvoiceTemplateFactory.DefaultFor(company) ?? InvoiceTemplateFactory.CreateProfessionalTemplate();
        var html = new InvoiceHtmlRenderer(SalesTaxRulesService.Shared).RenderSupportDocument(expense, seller, template, company,
            preparedInLine: !App.HasPremiumFeatures);
        if (await PrintPdf(html) is not { } pdf)
        {
            Status = "This computer can't make a PDF.".Translate();
            return;
        }
        await SaveFile(SafeFileName.Create(self.Number, "Documento soporte") + ".pdf", pdf);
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
            Title = "Save the documento soporte".Translate(),
            SuggestedFileName = name,
            DefaultExtension = "pdf",
            FileTypeChoices = [new FilePickerFileType("PDF") { Patterns = ["*.pdf"] }]
        });
        if (file == null)
            return false;
        await File.WriteAllBytesAsync(file.Path.LocalPath, content);
        return true;
    }
}
