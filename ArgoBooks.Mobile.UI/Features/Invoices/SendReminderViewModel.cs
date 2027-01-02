using ArgoBooks.Mobile.UI.Shell;
using ArgoBooks.Mobile.UI.ViewModels;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ArgoBooks.Mobile.UI.Localization;

namespace ArgoBooks.Mobile.UI.Features.Invoices;

/// <summary>The Send a reminder sheet: who gets the invoice again; it saves an invoice.remind op for the computer to email.</summary>
public sealed partial class SendReminderViewModel : BooksViewModel, ISheetPage
{
    private readonly IInvoiceUi _ui;
    private SnapInvoice? _invoice;
    private bool _filled;
    private string? _shownTo;

    public SendReminderViewModel(string invoiceId, IBooksHub? hub = null, IInvoiceUi? ui = null) : base(hub)
    {
        InvoiceId = invoiceId;
        _ui = ui ?? AppInvoiceUi.Instance;
        OnBooksChanged();
    }

    public SheetOptions SheetOptions => new() { Title = "Send a reminder".Translate(), IsTask = true };

    public string InvoiceId { get; }

    [ObservableProperty]
    public partial string SendTo { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ContextLine { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial string? BlockedText { get; private set; }

    [ObservableProperty]
    public partial bool CanSave { get; private set; }

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    public string Explanation => "Your computer emails the invoice again, with its link to pay online.".Translate();

    protected override void OnBooksChanged()
    {
        var books = Snapshot;
        _invoice = books?.Lists.Invoices.FirstOrDefault(i => i.Id == InvoiceId);
        if (books is null || _invoice is not { } invoice)
        {
            ContextLine = null;
            CanSave = false;
            BlockedText = books is null ? "Your books are still on their way to this phone.".Translate() : "This invoice isn't on this phone any more.".Translate();
            return;
        }

        var number = string.IsNullOrWhiteSpace(invoice.Number) ? "Invoice".Translate() : invoice.Number;
        ContextLine = $"{number} \u00B7 {invoice.CustomerName} \u00B7 {InvoiceLook.DueText(invoice, Formatting.DateText.Today)}";
        var canSend = books.Capabilities.InvoiceSend && Books?.Supports(PhoneOpKinds.InvoiceRemind) == true;
        CanSave = canSend;
        if (!_filled)
        {
            _filled = true;
            _shownTo = books.Lists.Customers.FirstOrDefault(c => c.Id == invoice.CustomerId)?.Email?.Trim() ?? string.Empty;
            SendTo = _shownTo;
        }
        BlockedText = canSend ? null : "Set up online payments on your computer to send invoices from your phone.".Translate();
    }

    partial void OnSendToChanged(string value) => Message = null;

    /// <summary>The words that keep the reminder from saving, or null when it is ready.</summary>
    public string? Check()
    {
        if (string.IsNullOrWhiteSpace(SendTo))
            return "Add the email address to send it to.".Translate();
        return InvoiceLook.LooksLikeEmail(SendTo) ? null : "Check the email address. It needs an @ and a domain, like name@example.com.".Translate();
    }

    [RelayCommand]
    private async Task SendAsync()
    {
        if (Books is not { } books || _invoice is not { } invoice || IsSaving || !CanSave)
            return;
        Message = Check();
        if (Message is not null)
            return;

        IsSaving = true;
        try
        {
            var data = new InvoiceRemindData { InvoiceId = invoice.Id, SendTo = SendTo.Trim(), ShownTo = _shownTo, Message = null, InvoiceRevision = invoice.Revision };
            var outcome = await SaveOutcome.RunAsync(async () =>
            {
                var op = await Task.Run(() => books.CreateOp(PhoneOpKinds.InvoiceRemind, data));
                return await books.SaveAsync(op, []);
            });
            if (outcome.Saved)
            {
                _ui.CloseSheet(outcome.Item);
                _ui.Toast("Reminder saved. Your computer sends it next.".Translate());
            }
            else
            {
                Message = outcome.Message;
            }
        }
        finally
        {
            IsSaving = false;
        }
    }
}
