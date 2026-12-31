using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.German;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.InvoiceTemplates;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One format in the "Save as e-invoice" window's list.</summary>
public partial class GermanFormatOption(GermanEInvoiceFormat format, string name, string description, bool isDefault) : ObservableObject
{
    public GermanEInvoiceFormat Format { get; } = format;
    public string Name { get; } = name;
    public string Description { get; } = description;
    public bool IsDefault { get; } = isDefault;
    public bool IsNotEInvoice => Format == GermanEInvoiceFormat.PdfOnly;

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>The "Save as e-invoice" window for a German invoice: its format, the saved file, the checks it passed, and emailing it.</summary>
public partial class GermanEInvoiceModalViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<Task> _save;
    private Invoice? _invoice;

    public GermanEInvoiceModalViewModel() : this(() => App.CompanyManager?.CompanyData, SaveCompanyAsync)
    {
    }

    public GermanEInvoiceModalViewModel(Func<CompanyData?> data, Func<Task> save)
    {
        _data = data;
        _save = save;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    public ObservableCollection<GermanFormatOption> Formats { get; } = [];

    [ObservableProperty]
    private bool _canChangeFormat;

    [ObservableProperty]
    private string _formatNote = string.Empty;

    [ObservableProperty]
    private string _problemsText = string.Empty;

    [ObservableProperty]
    private bool _isSaved;

    [ObservableProperty]
    private string _savedTitle = string.Empty;

    [ObservableProperty]
    private string _savedFile = string.Empty;

    [ObservableProperty]
    private string _profileText = string.Empty;

    [ObservableProperty]
    private string _dataLabel = string.Empty;

    [ObservableProperty]
    private string _dataText = string.Empty;

    [ObservableProperty]
    private string _sizeText = string.Empty;

    public ObservableCollection<string> Checks { get; } = [];

    [ObservableProperty]
    private string _infoText = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EmailCommand))]
    private bool _isEmailing;

    /// <summary>Opens the window for a German invoice that went through e-invoicing.</summary>
    public void Open(Invoice invoice)
    {
        if (_data() is not { } data || invoice.EInvoice is not { Country: EInvoiceCountry.Germany })
            return;

        _invoice = invoice;
        var customer = data.GetCustomer(invoice.CustomerId);
        Subtitle = "Invoice {0} · {1} · {2}".TranslateFormat(invoice.InvoiceNumber, customer?.Name ?? string.Empty,
            CurrencyInfo.FormatAmount(invoice.Total, string.IsNullOrWhiteSpace(invoice.OriginalCurrency) ? "EUR" : invoice.OriginalCurrency));
        ProblemsText = string.Empty;
        Refresh(data, invoice);
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private async Task ChooseAsync(GermanFormatOption? option)
    {
        if (option == null || option.IsSelected || _invoice is not { } invoice || _data() is not { } data)
            return;

        var change = GermanEInvoices.ChangeFormat(data, invoice, option.Format);
        if (!change.Done)
        {
            ProblemsText = change.Refused != null
                ? change.Refused.Translate()
                : "{0} can't be made yet:".TranslateFormat(option.Name) + "\n" + string.Join("\n", change.Problems.Select(p =>
                    "\u2022 " + p.Meaning.Translate() + (p.WhatToDo.Count > 0 ? " " + p.WhatToDo[0].Translate() : string.Empty)));
            Refresh(data, invoice);
            return;
        }

        ProblemsText = string.Empty;
        Refresh(data, invoice);
        await _save();
    }

    [RelayCommand]
    private async Task ShowInFolderAsync()
    {
        if (_invoice?.EInvoice is not { } record || _data() is not { } data || GermanFiles.PathOf(data, record) is not { } path)
            return;
        if (!File.Exists(path) && !GermanFiles.Save(data, record))
        {
            await App.ShowErrorDialogAsync("File not saved".Translate(),
                "The e-invoice couldn't be saved to {0}. Check that the folder exists and isn't read-only, or choose another folder in e-invoicing settings.".TranslateFormat(GermanFiles.FolderFor(data)));
            return;
        }

        try
        {
            FileManager.ShowFile(path);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "GermanEInvoice.ShowInFolder");
            UrlHelper.SafeOpenUrl(new Uri(Path.GetDirectoryName(path)!).AbsoluteUri);
        }
    }

    [RelayCommand]
    private async Task OpenPdfAsync()
    {
        if (_invoice is not { EInvoice: { } record } invoice || _data() is not { } data)
            return;

        try
        {
            string path;
            if (record.Format == EInvoiceFormat.Zugferd && GermanFiles.PathOf(data, record) is { } saved
                && (File.Exists(saved) || GermanFiles.Save(data, record)))
            {
                path = saved;
            }
            else
            {
                var name = Path.ChangeExtension(record.FileName ?? GermanFiles.FileName(GermanEInvoices.Document(data, invoice), ".pdf"), ".pdf");
                var folder = Path.Combine(AppPaths.Temp, "E-Rechnungen");
                Directory.CreateDirectory(folder);
                path = Path.Combine(folder, name);
                await File.WriteAllBytesAsync(path, GermanEInvoices.ReadablePdf(data, invoice));
            }

            if (!UrlHelper.SafeOpenUrl(new Uri(path).AbsoluteUri))
                FileManager.ShowFile(path);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "GermanEInvoice.OpenPdf");
            await App.ShowErrorDialogAsync("PDF not opened".Translate(), "The PDF couldn't be made or opened. Try again, or use Show in folder.".Translate());
        }
    }

    private bool CanEmail() => !IsEmailing;

    [RelayCommand(CanExecute = nameof(CanEmail))]
    private async Task EmailAsync()
    {
        if (_invoice is not { } invoice || _data() is not { } data || GermanEInvoices.EmailFiles(data, invoice) is not { } files)
            return;

        var customer = data.GetCustomer(invoice.CustomerId);
        if (string.IsNullOrWhiteSpace(customer?.Email))
        {
            await App.ShowErrorDialogAsync("No email address".Translate(),
                "This invoice's customer has no email address, so there is nowhere to send it.".Translate());
            return;
        }

        if (!await App.ConfirmDialogAsync("Email the e-invoice".Translate(),
                "Send the e-invoice for invoice {0} to {1}?".TranslateFormat(invoice.InvoiceNumber, customer.Email),
                "Send".Translate(), "Cancel".Translate()))
            return;

        IsEmailing = true;
        string? failure = null;
        try
        {
            using var service = new InvoiceEmailService();
            var response = await service.SendInvoiceAsync(invoice, InvoiceTemplateFactory.TemplateOf(invoice, data), data,
                data.Settings.InvoiceEmail, CurrencyInfo.GetSymbol(invoice.OriginalCurrency), files: files);
            if (!response.Success)
                failure = response.Message;
        }
        catch (Exception ex)
        {
            failure = ErrorText.For(ex);
        }
        finally
        {
            IsEmailing = false;
        }

        if (failure != null)
        {
            await App.ShowErrorDialogAsync("E-invoice not sent".Translate(), failure.Translate());
            return;
        }

        GermanEInvoices.MarkEmailed(data, invoice);
        Refresh(data, invoice);
        await _save();
        App.AddNotification("E-invoice emailed".Translate(),
            "Invoice {0} went to {1}.".TranslateFormat(invoice.InvoiceNumber, customer.Email), NotificationType.Success);
    }

    private void Refresh(CompanyData data, Invoice invoice)
    {
        if (invoice.EInvoice is not { } record)
            return;

        var current = GermanFormats.FromRecord(record.Format) ?? GermanEInvoiceFormat.PdfOnly;
        var defaultFormat = GermanFormats.DefaultFor(data, invoice);
        var customer = data.GetCustomer(invoice.CustomerId);
        var rule = GermanDuty.PdfOnly(data, customer, invoice.IssueDate, invoice.Total, invoice.OriginalCurrency);
        var (pdfOnlyText, pdfOnlyDate) = GermanDuty.PdfOnlyLine(data, rule);

        Formats.Clear();
        foreach (var format in (GermanEInvoiceFormat[])[GermanEInvoiceFormat.Zugferd, GermanEInvoiceFormat.XRechnungUbl, GermanEInvoiceFormat.XRechnungCii, GermanEInvoiceFormat.PdfOnly])
        {
            var description = format switch
            {
                GermanEInvoiceFormat.Zugferd => "A normal PDF with the invoice data inside (PDF/A-3, profile EN 16931). Your customer can open it, or read it into their software.".Translate(),
                GermanEInvoiceFormat.XRechnungUbl => "The invoice data alone, as XML. Public buyers ask for this, with their Leitweg-ID.".Translate(),
                GermanEInvoiceFormat.XRechnungCii => "The same data in the CII syntax, for customers who ask for it.".Translate(),
                _ => pdfOnlyDate is { } date ? pdfOnlyText.TranslateFormat(date.ToString(DateFormats.Short)) : pdfOnlyText.Translate()
            };
            var name = format == GermanEInvoiceFormat.PdfOnly ? GermanFormats.PdfOnlyName.Translate() : GermanFormats.Name(format);
            Formats.Add(new GermanFormatOption(format, name, description, format == defaultFormat) { IsSelected = format == current });
        }

        CanChangeFormat = record.SentAt == null;
        FormatNote = CanChangeFormat ? string.Empty : GermanEInvoices.AlreadyEmailedText.Translate();

        IsSaved = GermanFormats.IsEInvoice(current) && record.File != null;
        var folder = FolderText(GermanFiles.FolderFor(data));
        SavedTitle = "Saved as {0}".TranslateFormat(current == GermanEInvoiceFormat.Zugferd ? "ZUGFeRD" : GermanFormats.Name(current));
        SavedFile = "{0}, in {1}".TranslateFormat(record.FileName ?? string.Empty, folder);
        ProfileText = GermanFormats.IsXRechnung(current) ? "XRechnung 3.0" : ZugferdPdf.ConformanceLevel;
        DataLabel = current == GermanEInvoiceFormat.Zugferd ? "Data inside".Translate() : "Syntax".Translate();
        DataText = current switch
        {
            GermanEInvoiceFormat.Zugferd => GermanFiles.FacturXName,
            GermanEInvoiceFormat.XRechnungUbl => "UBL 2.1",
            _ => "UN/CEFACT CII"
        };
        SizeText = GermanEInvoices.Size(record.File?.LongLength ?? 0);

        Checks.Clear();
        if (IsSaved)
        {
            foreach (var line in GermanEInvoices.CheckLines(GermanEInvoices.Document(data, invoice), current))
                Checks.Add(line.Text.TranslateFormat(line.Values));
        }

        InfoText = current switch
        {
            GermanEInvoiceFormat.Zugferd => "In a ZUGFeRD file the XML is the invoice and the PDF is a copy for people. The invoice is now locked: a change is made with a corrected invoice or a credit note, which is an e-invoice too.".Translate(),
            GermanEInvoiceFormat.XRechnungUbl or GermanEInvoiceFormat.XRechnungCii => "In an XRechnung the XML file is the invoice. A readable PDF goes with it when you email it, as a copy for people. The invoice is now locked: a change is made with a corrected invoice or a credit note, which is an e-invoice too.".Translate(),
            _ => "PDF only isn't an e-invoice, so no file is saved to the e-invoice folder. Choose ZUGFeRD or XRechnung above if this customer needs an e-invoice.".Translate()
        };
        EmailCommand.NotifyCanExecuteChanged();
    }

    // The folder reads as "Documents\Argo Books\E-Rechnungen" when it is under the owner's Documents folder.
    private static string FolderText(string folder)
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (documents.Length == 0 || !folder.StartsWith(documents, StringComparison.OrdinalIgnoreCase))
            return folder;
        var rest = folder[documents.Length..].TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return rest.Length == 0 ? "Documents".Translate() : Path.Combine("Documents".Translate(), rest);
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
}
