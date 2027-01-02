using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Share on WhatsApp window: saves the invoice's PDF, then opens WhatsApp with the message for the owner to send.</summary>
public partial class ShareOnWhatsAppViewModel : ViewModelBase
{
    private readonly Func<CompanyData?> _data;
    private readonly Func<Invoice, CompanyData, Task<string?>> _savePdf;
    private readonly Func<string, bool> _openLink;
    private string? _invoiceId;

    public ShareOnWhatsAppViewModel() : this(() => App.CompanyManager?.CompanyData, InvoicePdfService.SaveToDownloadsAsync, UrlHelper.SafeOpenUrl)
    {
    }

    public ShareOnWhatsAppViewModel(Func<CompanyData?> data, Func<Invoice, CompanyData, Task<string?>> savePdf, Func<string, bool> openLink)
    {
        _data = data;
        _savePdf = savePdf;
        _openLink = openLink;
    }

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _number = string.Empty;

    [ObservableProperty]
    private string _message = string.Empty;

    [ObservableProperty]
    private string _numberError = string.Empty;

    partial void OnNumberChanged(string value) => NumberError = string.Empty;

    /// <summary>Opens the window for an invoice, with its customer's number and the company's message filled in.</summary>
    public void Open(string? invoiceId)
    {
        var data = _data();
        if (data?.GetInvoice(invoiceId ?? string.Empty) is not { } invoice)
            return;

        _invoiceId = invoice.Id;
        Number = WhatsAppShare.DisplayNumber(data.GetCustomer(invoice.CustomerId)?.Phone, data.Settings.Company.Country);
        Message = WhatsAppShare.Message(data, invoice);
        NumberError = string.Empty;
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private async Task ShareAsync()
    {
        var data = _data();
        if (data?.GetInvoice(_invoiceId ?? string.Empty) is not { } invoice)
            return;

        string? chatNumber = null;
        if (!string.IsNullOrWhiteSpace(Number))
        {
            chatNumber = WhatsAppShare.ChatNumber(Number, data.Settings.Company.Country);
            if (chatNumber == null)
            {
                NumberError = IndiaCompany.Is(data)
                    ? "Enter the customer's mobile number, with the country code for a number outside India.".Translate()
                    : "Enter the customer's mobile number, with the country code for a number from another country.".Translate();
                return;
            }
        }

        var pdf = await _savePdf(invoice, data);
        KeepNumber(data, invoice);
        var opened = _openLink(WhatsAppShare.ChatLink(chatNumber, Message));
        IsOpen = false;

        if (pdf == null)
            App.AddNotification("PDF not saved".Translate(),
                "Open the invoice and use Download PDF, then drag the file into the chat.".Translate(), NotificationType.Warning);
        else
            App.AddNotification("PDF saved to Downloads".Translate(),
                "Drag {0} into the WhatsApp chat.".TranslateFormat(Path.GetFileName(pdf)), NotificationType.Info,
                () => ShowPdf(pdf));

        if (!opened)
            App.AddNotification("WhatsApp did not open".Translate(),
                "Open WhatsApp on this computer or at web.whatsapp.com and send the PDF from there.".Translate(), NotificationType.Warning);
    }

    // The file is shown selected so the one dragged into the chat is the one just saved.
    private static void ShowPdf(string pdf)
    {
        try
        {
            FileManager.ShowFile(pdf);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Invoice.SharePdfShow");
            UrlHelper.SafeOpenUrl(new Uri(Path.GetDirectoryName(pdf)!).AbsoluteUri);
        }
    }

    // The number typed for a customer with none is the one they are reached on, so it is kept for the next share.
    private void KeepNumber(CompanyData data, Invoice invoice)
    {
        if (string.IsNullOrWhiteSpace(Number) || data.GetCustomer(invoice.CustomerId) is not { } customer
            || !string.IsNullOrWhiteSpace(customer.Phone))
            return;

        var before = customer.Phone;
        var after = WhatsAppShare.DisplayNumber(Number, data.Settings.Company.Country);
        customer.Phone = after;
        HistoryFields.Note(HistoryFields.ForEach([(customer.Name, HistoryFields.OneChange("Phone", before, after))]));
        App.UndoRedoManager.RecordAction(new DelegateAction("Save customer's mobile number".Translate(),
            () => { customer.Phone = before; App.CompanyManager?.MarkAsChanged(); },
            () => { customer.Phone = after; App.CompanyManager?.MarkAsChanged(); }));
        App.CompanyManager?.MarkAsChanged();
    }
}
