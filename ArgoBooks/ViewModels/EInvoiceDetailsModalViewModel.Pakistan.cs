using System.Globalization;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Pakistani;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Pakistan;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Pakistan;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The details window for an invoice or debit note posted to FBR: the buyer's registration, the 72 hours IRIS allows to cancel, and the further tax.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string CancelledInIris = "CancelledInIris";
    public const string PostAgain = "PostAgain";
    public const string EnterFbrNumber = "EnterFbrNumber";

    [ObservableProperty]
    private bool _isFbrNumberPanelOpen;

    [ObservableProperty]
    private string _fbrNumber = string.Empty;

    private FbrBuyerType PakistanBuyer(Invoice invoice) => FbrDigitalInvoicing.BuyerTypeOf(invoice, _customer);

    private string PakistanTaxIdLabel(Invoice invoice) => PakistanBuyer(invoice) == FbrBuyerType.Registered ? "NTN" : "CNIC";

    private void FillPakistanSummary(EInvoiceRecord record, Invoice invoice, Action<string, string?> add)
    {
        var seller = invoice.Pakistan?.SellerProvince ?? FbrDigitalInvoicing.SettingsOf(_data!)?.Province;
        var buyer = invoice.Pakistan?.BuyerProvince ?? _customer?.Pakistan?.Province ?? seller;
        add("Buyer".Translate(), PakistanBuyer(invoice) == FbrBuyerType.Registered ? "Registered for sales tax".Translate() : "Not registered, further tax charged".Translate());
        add("Supply".Translate(), "{0} to {1}".TranslateFormat(FbrDigitalInvoicing.ProvinceName(seller), FbrDigitalInvoicing.ProvinceName(buyer)));
        add("Sale type".Translate(), invoice.Pakistan?.SaleType ?? FbrDigitalInvoicing.StandardSaleType);
        if (record.Status != EInvoiceStatus.Accepted || record.Ids.FbrCancelledInIrisAt != null)
            return;
        if (FbrDigitalInvoicing.CancelBy(record) is { } by && by > _now())
            add("Can be cancelled in IRIS until".Translate(), EInvoiceTexts.Stamp(by));
        add("Debit notes until".Translate(), DateFormatService.Format(FbrDigitalInvoicing.NoteBy(invoice)));
    }

    private void FillPakistanNoteSummary(Action<string, string?> add)
    {
        add("Against FBR invoice".Translate(), _note!.OriginalSystemId);
        add("Reason".Translate(), _note.FbrReason?.Translate());
        add("Remarks".Translate(), _note.ReasonText);
    }

    /// <summary>Words the sentence and the lock line for a debit note, which the invoice's own wording doesn't fit.</summary>
    private void FillPakistanNoteTexts(EInvoiceRecord record)
    {
        if (record.Status != EInvoiceStatus.Accepted || (record.DecidedAt ?? record.SentAt) is not { } decided)
            return;
        var at = decided.Kind == DateTimeKind.Utc ? decided.ToLocalTime() : decided;
        Sentence = "FBR took the debit note through PRAL on {0} at {1} and gave it the number below, which prints with its QR code. It takes the value off the invoice it cites in your return for {2}.".TranslateFormat(
            DateFormatService.Format(at), at.ToString("HH:mm", CultureInfo.InvariantCulture), at.ToString("MMMM yyyy", CultureInfo.CurrentCulture));
        LockLine = "Locked because FBR has it. If more comes off the invoice, post another debit note.".Translate();
    }

    private void FillPakistanTotals(Invoice invoice, string currency)
    {
        var (netWord, vatWord, totalWord) = EInvoiceTexts.TotalWords(Core.EInvoicing.EInvoiceCountry.Pakistan);
        var lines = FbrDigitalInvoicing.Lines(invoice, PakistanBuyer(invoice));
        string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.CurrentCulture);
        Totals.Add(new EInvoiceField(netWord, CurrencyInfo.FormatAmount(lines.Sum(l => l.Value), currency)));
        Totals.Add(new EInvoiceField($"{vatWord} {lines.FirstOrDefault()?.RateText ?? Rate(FbrDigitalInvoicing.StandardRate) + "%"}", CurrencyInfo.FormatAmount(lines.Sum(l => l.SalesTax), currency)));
        if (lines.Sum(l => l.FurtherTax) is var further and not 0)
            Totals.Add(new EInvoiceField("Further tax {0}%".TranslateFormat(Rate(FbrDigitalInvoicing.FurtherTaxRate)), CurrencyInfo.FormatAmount(further, currency)));
        Totals.Add(new EInvoiceField(totalWord, CurrencyInfo.FormatAmount(lines.Sum(l => l.Total), currency)));
    }

    private void AddPakistanActions(EInvoiceRecord record, Action<string, string, bool> add)
    {
        if (DownloadOf(record) != null)
            add(DownloadFile, DownloadText(record), false);
        if (_note != null)
            return;
        add(PrintAgain, "Print invoice".Translate(), false);
        if (record.Ids.FbrCancelledInIrisAt != null)
            return;
        if (FbrDigitalInvoicing.CancelBy(record) is { } by && by > _now())
            add(CancelledInIris, "I cancelled it in IRIS".Translate(), false);
        add(Correct, "Post a debit note".Translate(), true);
    }

    /// <summary>A post FBR didn't answer: the owner enters the number IRIS lists for it, or posts it again when IRIS doesn't.</summary>
    private void AddPakistanNoAnswerActions(EInvoiceRecord record, Action<string, string, bool> add)
    {
        if (DownloadOf(record) != null)
            add(DownloadFile, DownloadText(record), false);
        add(PostAgain, "Post again".Translate(), false);
        add(EnterFbrNumber, "Enter the FBR number".Translate(), true);
    }

    private async Task PostAgainAsync(EInvoiceRecord record)
    {
        if (_data == null || _invoice == null)
            return;
        var kind = _note != null ? EInvoiceDocumentKind.CorrectionNote : EInvoiceDocumentKind.Invoice;
        if (!FbrNoAnswer.PostAgain(_data, kind, _note?.Id ?? _invoice.Id, record, _now()))
            return;
        IsFbrNumberPanelOpen = false;
        Changed("Posting it to FBR again.".Translate());
        await RunOutbox();
        Refresh();
    }

    [RelayCommand]
    private void SaveFbrNumber()
    {
        if (Record is not { } record)
            return;
        if (!FbrNoAnswer.EnterNumber(record, FbrNumber, _now()))
        {
            Message = "Type the FBR invoice number IRIS shows, such as 4821736DI1801912807413.".Translate();
            return;
        }
        IsFbrNumberPanelOpen = false;
        Changed("FBR number saved. It now prints with its QR code.".Translate());
    }

    /// <summary>Records that the owner cancelled the invoice in IRIS, which FBR offers no API for, and cancels it in the books as one step to undo.</summary>
    private void MarkCancelledInIris(EInvoiceRecord record)
    {
        if (_data == null || _invoice is not { } invoice)
            return;
        var now = _now();
        EInvoiceHistoryEntry? entry = null;
        void Mark()
        {
            record.Ids.FbrCancelledInIrisAt = now;
            record.Log(now, CancelledInIrisHistory);
            entry = record.History[^1];
        }
        void Unmark()
        {
            record.Ids.FbrCancelledInIrisAt = null;
            if (entry != null)
                record.History.Remove(entry);
        }

        // An invoice with payments can't be cancelled in the books until they are deleted, so only FBR's side is recorded.
        if (_data.Payments.Any(p => p.InvoiceId == invoice.Id) || App.InvoiceModalsViewModel is not { } invoices)
        {
            Mark();
            App.UndoRedoManager.RecordAction(new DelegateAction($"Cancelled in IRIS '{invoice.Id}'", Unmark, Mark));
            Changed("Marked as cancelled in IRIS, so it no longer counts for sales tax. It has payments, so it stays in your books until they are deleted.".Translate());
            return;
        }
        invoices.CancelInvoice(invoice, alsoApply: Mark, alsoUndo: Unmark);
        Changed("Marked as cancelled in IRIS and cancelled in your books. It no longer counts for sales tax.".Translate());
    }

    public const string CancelledInIrisHistory = "Cancelled in IRIS";
}
