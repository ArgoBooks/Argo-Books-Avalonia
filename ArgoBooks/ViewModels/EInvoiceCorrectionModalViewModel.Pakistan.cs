using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Corrections;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The correction window's part for an invoice posted to FBR: the debit note's reason, the invoice it cites and the days left to post it.</summary>
public partial class EInvoiceCorrectionModalViewModel
{
    public bool IsPakistan => _invoice?.EInvoice?.Country == EInvoiceCountry.Pakistan;

    /// <summary>Every kind but charging more goes to FBR as a debit note, which takes a reason from FBR's list.</summary>
    public bool ShowsFbrNote => IsPakistan && Kind != CorrectionKind.ChargeMore;

    public IReadOnlyList<string> FbrReasons { get; } = FbrDigitalInvoicing.NoteReasons;

    [ObservableProperty]
    private string? _fbrReason;

    public string FbrReferenceText => _invoice?.EInvoice?.Ids.FbrInvoiceNumber ?? string.Empty;

    public string FbrNoteDeadlineText => _invoice == null
        ? string.Empty
        : "FBR takes a debit note against this invoice until {0}, 180 days after it was issued.".TranslateFormat(
            DateFormatService.Format(FbrDigitalInvoicing.NoteBy(_invoice)));

    public string? FbrIrisText => _invoice?.EInvoice is { } record && FbrDigitalInvoicing.CancelBy(record) is { } by && by > _today()
        ? "Still within 72 hours of posting: to undo the whole invoice instead, cancel it in IRIS before {0}.".TranslateFormat(EInvoiceTexts.Stamp(by))
        : null;

    public bool HasFbrIrisText => FbrIrisText != null;

    partial void OnFbrReasonChanged(string? value)
    {
        if (_note != null && IsPakistan)
            _note.FbrReason = value;
    }

    private void FollowPakistanKind()
    {
        if (!IsPakistan)
            return;
        OnPropertyChanged(nameof(ShowsFbrNote));
        FbrReason = _note?.FbrReason ?? (Kind == CorrectionKind.CreditPart ? FbrReasons[0] : FbrReasons[^1]);
        IssueButtonText = Kind == CorrectionKind.ChargeMore ? "Post the new invoice to FBR".Translate() : "Post the debit note to FBR".Translate();
    }

    /// <summary>The window's top lines for an invoice FBR has under its own number.</summary>
    private void ShowPakistan(Customer? customer)
    {
        OnPropertyChanged(nameof(IsPakistan));
        OnPropertyChanged(nameof(ShowsFbrNote));
        OnPropertyChanged(nameof(ReasonLabel));
        if (!IsPakistan)
            return;
        var record = _invoice!.EInvoice!;
        if (record.DecidedAt is { } posted)
            Subtitle = "{0} · posted to FBR on {1}".TranslateFormat(customer?.Name ?? string.Empty, DateFormatService.Format(posted));
        LockInfo = "FBR has this invoice under number {0}, so it stays as it is. Value comes off with a debit note that quotes that number; more value goes on a new invoice.".TranslateFormat(FbrReferenceText);
        DeliveryText = "Posted to FBR, then printed or emailed".Translate();
        OnPropertyChanged(nameof(FbrReferenceText));
        OnPropertyChanged(nameof(FbrNoteDeadlineText));
        OnPropertyChanged(nameof(FbrIrisText));
        OnPropertyChanged(nameof(HasFbrIrisText));
        FollowPakistanKind();
    }

    private string PakistanInfo(CorrectionDocument document, string number, decimal difference, string currency)
    {
        var invoice = _invoice!.InvoiceNumber;
        var amount = CurrencyInfo.FormatAmount(Math.Abs(difference), currency);
        var month = _note!.Date.ToString("MMMM yyyy", System.Globalization.CultureInfo.CurrentCulture);
        if (Kind == CorrectionKind.ChargeMore)
            return "Argo posts {0} to FBR as a new sales tax invoice for the extra {1}.".TranslateFormat(number, amount);
        var first = "Argo posts {0} to FBR as a debit note against {1}.".TranslateFormat(number, invoice);
        var then = document.FollowedByNewInvoice
            ? "It takes {0} off in full, and Argo drafts a new invoice with the right details for you to check and post.".TranslateFormat(invoice)
            : "Once FBR takes it, the customer owes {0} less, and the sales tax comes off your return for {1}.".TranslateFormat(amount, month);
        return first + " " + then;
    }
}
