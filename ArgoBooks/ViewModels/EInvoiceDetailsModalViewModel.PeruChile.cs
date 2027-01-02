using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>Peru and Chile in the details window: the comprobante's type and payment, the QR code or the timbre, a baja for a Peruvian comprobante, and the XML and CDR to download.</summary>
public partial class EInvoiceDetailsModalViewModel
{
    public const string VoidWithBaja = "VoidWithBaja";
    public const string DownloadXml = "DownloadXml";
    public const string DownloadCdr = "DownloadCdr";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTimbre))]
    private Bitmap? _timbreImage;

    public bool HasTimbre => TimbreImage != null;

    [ObservableProperty]
    private bool _isBajaPanelOpen;

    [ObservableProperty]
    private string _bajaReason = string.Empty;

    [ObservableProperty]
    private string _bajaDeadline = string.Empty;

    private void FillPeruChile(EInvoiceRecord record)
    {
        if (record.Peru is { } peru)
        {
            if (_note == null && _invoice != null)
                Title = "{0} {1}".TranslateFormat(PeruDocuments.Name(peru.Type), peru.Number);
            if (peru.QrText != QrPayload)
            {
                QrPayload = peru.QrText;
                QrImage = string.IsNullOrEmpty(peru.QrText) ? null : RenderQr(peru.QrText);
            }
            QrCaption = HasQr ? EInvoiceTexts.QrCaption(record) : string.Empty;
            if (_note == null && _invoice?.EInvoiceDetails?.Peru is { } choices)
            {
                var payment = choices.OnCredit
                    ? choices.Instalments.Count == 1
                        ? "Crédito, 1 cuota due {0}".TranslateFormat(DateFormatService.Format(choices.Instalments[0].DueDate))
                        : "Crédito, {0} cuotas".TranslateFormat(choices.Instalments.Count)
                    : string.IsNullOrWhiteSpace(choices.PaidWith) ? "Contado".Translate() : "Contado, {0}".TranslateFormat(choices.PaidWith);
                SummaryFields.Add(new EInvoiceField("Payment".Translate(), payment));
                if (!string.IsNullOrWhiteSpace(choices.TableNote))
                    SummaryFields.Add(new EInvoiceField("Table".Translate(), choices.TableNote));
            }
            TimbreImage = null;
            return;
        }

        if (record.Chile is { } chile)
        {
            if (_note == null && _invoice != null)
                Title = "{0} N° {1}".TranslateFormat(DteTypes.Name(chile.DteType), chile.Folio);
            QrPayload = null;
            QrImage = null;
            QrCaption = EInvoiceTexts.QrCaption(record);
            TimbreImage = chile.Timbre is { Length: > 0 } timbre ? new Bitmap(new MemoryStream(timbre)) : null;
            if (_note == null && _invoice?.EInvoiceDetails?.Chile is { } choices)
            {
                SummaryFields.Add(new EInvoiceField("Payment".Translate(), choices.PaymentForm switch
                {
                    2 => "Crédito".Translate(),
                    3 => "Sin costo".Translate(),
                    _ => "Contado".Translate()
                }));
                foreach (var reference in choices.References)
                    SummaryFields.Add(new EInvoiceField(ChileanPrintout.ReferenceName(reference.Type), reference.Date is { } on
                        ? "{0}, {1}".TranslateFormat(reference.Folio, DateFormatService.Format(on))
                        : reference.Folio));
            }
            if (chile.BuyerEvents.Count > 0 || chile.SiiReceivedAt != null)
                AddBuyerHistory(chile);
            return;
        }
        TimbreImage = null;
    }

    // The buyer's steps in the SII's registry read as part of the document's history.
    private void AddBuyerHistory(ChileTrack chile)
    {
        foreach (var buyerEvent in chile.BuyerEvents.OrderBy(e => e.At))
        {
            var text = "The buyer recorded {0} ({1})".TranslateFormat(ChileBuyerActions.Name(buyerEvent.Code), buyerEvent.Code);
            History.Add(new EInvoiceHistoryRow(EInvoiceTexts.HistoryTime(buyerEvent.At), text,
                ChileBuyerActions.IsClaim(buyerEvent.Code) ? EInvoiceHistoryState.Failed : EInvoiceHistoryState.Done));
        }
        if (chile.BuyerEvents.Count == 0 && DteTypes.BuyerAnswers(chile.DteType) && chile.ClaimDeadline is { } deadline && EInvoiceTexts.Today() <= deadline)
            History.Add(new EInvoiceHistoryRow(DateFormatService.Format(deadline), "The buyer's eight days to claim end".Translate(), EInvoiceHistoryState.Waiting));
    }

    /// <summary>Peru's and Chile's footer buttons, or false to leave the usual ones.</summary>
    private bool FillPeruChileActions(EInvoiceRecord record)
    {
        if (record.Peru == null && record.Chile == null || record.Status == EInvoiceStatus.Rejected)
            return false;

        void Add(string key, string text, bool primary = false) => Actions.Add(new EInvoiceAction(key, text, primary));
        if (record.Receipts.Any(r => r.Kind == "XML"))
            Add(DownloadXml, "Download XML".Translate());
        if (record.Receipts.Any(r => r.Kind == "CDR"))
            Add(DownloadCdr, "Download CDR".Translate());

        if (record.Peru is { } own)
        {
            var voidable = _note == null && _invoice != null && own.Baja == null && PeruBajas.CanVoid(_invoice, EInvoiceTexts.Today());
            if (voidable)
                Add(VoidWithBaja, "Void with a baja".Translate());
            if (_note == null && own.Baja?.State != PeruBajaState.Accepted && record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.Sending)
                Add(Correct, "Make a nota de crédito".Translate(), primary: true);
        }
        else if (_note == null && record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.RejectedByCustomer)
        {
            Add(Correct, record.Status == EInvoiceStatus.RejectedByCustomer ? "Cancel with a nota de crédito".Translate() : "Make a nota de crédito".Translate(), primary: true);
        }

        if (!Actions.Any(a => a.IsPrimary))
            Add(Close, "Close".Translate(), primary: true);
        return true;
    }

    private async Task<bool> RunPeruChileAction(string key, EInvoiceRecord record)
    {
        switch (key)
        {
            case DownloadXml when record.Receipts.LastOrDefault(r => r.Kind == "XML") is { } xml:
                await SaveFile(xml.FileName, xml.Content);
                return true;
            case DownloadCdr when record.Receipts.LastOrDefault(r => r.Kind == "CDR") is { } cdr:
                await SaveFile(cdr.FileName, cdr.Content);
                return true;
            case VoidWithBaja:
                OpenBajaPanel(record);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Opens the baja panel, which says by when SUNAT takes it.</summary>
    public void OpenBajaPanel(EInvoiceRecord record)
    {
        BajaReason = string.Empty;
        BajaDeadline = "SUNAT takes a baja until {0}, and only for a comprobante the customer hasn't received. Otherwise issue a nota de crédito.".TranslateFormat(
            DateFormatService.Format(PeruDeadlines.VoidBy(record.IssuedAt ?? EInvoiceTexts.Today())));
        IsBajaPanelOpen = true;
    }

    /// <summary>Queues the comunicación de baja for Nubefact to send with the reason the owner gave, and sends it straight away.</summary>
    [RelayCommand]
    private async Task SendBaja()
    {
        if (_data == null || _invoice == null || _note != null || Record is not { Peru: not null } || string.IsNullOrWhiteSpace(BajaReason))
            return;
        if (!PeruBajas.Request(_data, _invoice, BajaReason, _now()))
            return;
        IsBajaPanelOpen = false;
        Changed("The baja goes to SUNAT through Nubefact. Argo checks for SUNAT's answer by itself.".Translate());
        await RunOutbox();
    }
}
