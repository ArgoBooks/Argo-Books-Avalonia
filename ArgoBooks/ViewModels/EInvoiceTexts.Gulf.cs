using System.Globalization;
using ArgoBooks.Core.EInvoicing.Emirati;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Saudi;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>The words for Saudi documents, which ZATCA clears or takes reports of, and UAE ones, which have three separate answers.</summary>
public static partial class EInvoiceTexts
{
    private static string? GulfStatus(EInvoiceRecord record)
    {
        if (record.Zatca is { } zatca)
        {
            var cleared = zatca.Flow == ZatcaFlow.Clearance;
            return record.Status switch
            {
                EInvoiceStatus.WaitingToSend => cleared ? "Waiting for clearance".Translate() : "Waiting to report".Translate(),
                EInvoiceStatus.Sending => "With ZATCA".Translate(),
                EInvoiceStatus.Accepted when zatca.Warnings.Count > 0 => cleared ? "Cleared with warnings".Translate() : "Reported with warnings".Translate(),
                EInvoiceStatus.Accepted => cleared ? "Cleared".Translate() : "Reported".Translate(),
                EInvoiceStatus.Rejected => "Rejected".Translate(),
                _ => null
            };
        }
        if (record.Uae is { } uae)
        {
            return record.Status switch
            {
                EInvoiceStatus.Accepted when uae.Delivery == UaeDelivery.ReportedOnly => "Reported to the FTA".Translate(),
                EInvoiceStatus.Accepted when uae.BuyerResponse == UaeBuyerResponse.Accepted => "Accepted by buyer".Translate(),
                EInvoiceStatus.Accepted => "Delivered".Translate(),
                EInvoiceStatus.Sending => "With {0}".TranslateFormat(ProviderName(record)),
                _ => null
            };
        }
        return null;
    }

    private static string? GulfListLine(EInvoiceRecord record)
    {
        if (record.Zatca is { } zatca)
        {
            if (record.Status == EInvoiceStatus.WaitingToSend && zatca.ReportBy is { } by)
                return "Report by {0}".TranslateFormat(HistoryTime(by));
            if (record.Status == EInvoiceStatus.Accepted && zatca.Warnings.Count > 0)
                return zatca.Warnings.Count == 1 ? "1 warning, nothing to resend".Translate() : "{0} warnings, nothing to resend".TranslateFormat(zatca.Warnings.Count);
            if (record.Status == EInvoiceStatus.Accepted && record.DecidedAt is { } at)
                return zatca.Flow == ZatcaFlow.Clearance
                    ? "Cleared {0}".TranslateFormat(HistoryTime(at))
                    : "Reported {0}".TranslateFormat(HistoryTime(at));
            return null;
        }
        if (record.Uae is { } uae && record.Status == EInvoiceStatus.Accepted)
        {
            return uae.Reporting switch
            {
                UaeReporting.Accepted when uae.BuyerEndpoint == UaeFacts.ExportNotOnPeppol => "Export, PDF sent".Translate(),
                UaeReporting.Accepted => uae.Delivery == UaeDelivery.ReportedOnly
                    ? "Buyer not on the system, PDF sent".Translate()
                    : "Reported to the FTA".Translate(),
                UaeReporting.Rejected or UaeReporting.Failed => "FTA report failed".Translate(),
                _ => "FTA report pending".Translate()
            };
        }
        return null;
    }

    private static void AddGulfIdentifiers(EInvoiceRecord record, Action<string, string?> add)
    {
        if (record.Zatca is { } zatca)
        {
            add("UUID", record.Ids.Uuid);
            add("Invoice counter (ICV)".Translate(), zatca.Counter.ToString(CultureInfo.InvariantCulture));
            add("Invoice hash".Translate(), zatca.Hash);
            add("Previous invoice hash (PIH)".Translate(), zatca.PreviousHash);
            add("Signed on unit".Translate(), zatca.Unit);
            if (record.DecidedAt is { } at && record.Status == EInvoiceStatus.Accepted)
                add(zatca.Flow == ZatcaFlow.Clearance ? "Cleared by ZATCA".Translate() : "Reported to ZATCA".Translate(), Stamp(at, seconds: true));
            return;
        }
        if (record.Uae is { } uae)
        {
            add("UUID", record.Ids.Uuid);
            add("{0} ID".TranslateFormat(ProviderName(record)), uae.ProviderId);
            add("Sent to".Translate(), uae.BuyerEndpoint == UaeFacts.NotOnSystem
                ? "{0}, the FTA only".TranslateFormat(uae.BuyerEndpoint)
                : uae.BuyerEndpoint);
            add("Transaction type".Translate(), uae.Flags);
            if (uae.DeliveredAt is { } delivered)
                add("Delivered".Translate(), Stamp(delivered, seconds: true));
            if (uae.ReportedAt is { } reported)
                add("Reported to the FTA".Translate(), Stamp(reported, seconds: true));
            if (uae.RespondedAt is { } responded)
                add(uae.BuyerResponse == UaeBuyerResponse.Rejected ? "Rejected by buyer".Translate() : "Accepted by buyer".Translate(), Stamp(responded, seconds: true));
        }
    }

    private static string? GulfSentence(EInvoiceRecord record, string day, string time)
    {
        if (record.Zatca is { } zatca)
        {
            var cleared = zatca.Flow == ZatcaFlow.Clearance;
            return record.Status switch
            {
                EInvoiceStatus.WaitingToSend when cleared =>
                    "ZATCA couldn't be reached, so Argo keeps trying. Your customer can have this copy now, but can't claim its VAT until ZATCA clears it.".Translate(),
                EInvoiceStatus.WaitingToSend =>
                    "Your customer already has this invoice. Argo reports it to ZATCA by itself, at the latest by {0}, 24 hours after it was issued.".TranslateFormat(
                        zatca.ReportBy is { } by ? Stamp(by) : string.Empty),
                EInvoiceStatus.Accepted when cleared && zatca.Warnings.Count > 0 =>
                    "ZATCA cleared this tax invoice on {0} at {1}, with warnings. Nothing needs resending; put the details below right before your next invoice.".TranslateFormat(day, time),
                EInvoiceStatus.Accepted when cleared =>
                    "ZATCA cleared this tax invoice on {0} at {1} and added its stamp and QR code. Your customer gets the cleared copy.".TranslateFormat(day, time),
                EInvoiceStatus.Accepted when zatca.Warnings.Count > 0 =>
                    "Reported to ZATCA on {0} at {1}, with warnings. Nothing needs resending; put the details below right before your next invoice.".TranslateFormat(day, time),
                EInvoiceStatus.Accepted =>
                    "Reported to ZATCA on {0} at {1}, within the 24 hours. Your customer got it when you issued it.".TranslateFormat(day, time),
                EInvoiceStatus.Rejected when cleared =>
                    "ZATCA rejected this tax invoice on {0} at {1}, so your customer mustn't get it. Fix what is listed below; Argo then issues it again as a new document, with the same number and today's date.".TranslateFormat(day, time),
                EInvoiceStatus.Rejected =>
                    "ZATCA rejected the report on {0} at {1}. Fix what is listed below, then issue a credit note for it and a new invoice.".TranslateFormat(day, time),
                _ => null
            };
        }
        if (record.Uae is { } uae)
        {
            var provider = ProviderName(record);
            return record.Status switch
            {
                EInvoiceStatus.Accepted when uae.Delivery == UaeDelivery.ReportedOnly =>
                    "Your customer isn't on the e-invoicing system yet, so {0} reported the invoice to the FTA only, on {1}. Send your customer the PDF; it is their tax invoice.".TranslateFormat(provider, day),
                EInvoiceStatus.Accepted when uae.BuyerResponse == UaeBuyerResponse.Accepted =>
                    "{0} delivered the invoice over Peppol and reported it to the FTA. Your customer accepted it.".TranslateFormat(provider),
                EInvoiceStatus.Accepted when uae.Reporting == UaeReporting.Accepted =>
                    "{0} delivered the invoice over Peppol on {1} and reported it to the FTA.".TranslateFormat(provider, day),
                EInvoiceStatus.Accepted =>
                    "{0} delivered the invoice over Peppol on {1}. Its report to the FTA is on the way, and Argo checks for the answer by itself.".TranslateFormat(provider, day),
                EInvoiceStatus.Sending =>
                    "Sent to {0}, which checks it against PINT AE and delivers it. Argo checks for the answer by itself.".TranslateFormat(provider),
                EInvoiceStatus.Rejected =>
                    "{0} stopped the invoice on {1} at {2}, so it wasn't delivered or reported. Fix what is listed below and send it again.".TranslateFormat(provider, day, time),
                EInvoiceStatus.RejectedByCustomer =>
                    "Your customer rejected the invoice on {0}. It still counts as issued, so put it right with a credit note.".TranslateFormat(day),
                _ => null
            };
        }
        return null;
    }

    private static string? GulfLockLine(EInvoiceRecord record)
    {
        if (record.Zatca is { } zatca && record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.WaitingToSend)
            return zatca.Flow == ZatcaFlow.Clearance && record.Status == EInvoiceStatus.Accepted
                ? "Locked because ZATCA cleared it. To change it, issue a credit or debit note, which ZATCA clears the same way.".Translate()
                : "Locked because it was signed and given to your customer. To change it, issue a credit or debit note.".Translate();
        if (record.Uae != null && record.Status is EInvoiceStatus.Accepted or EInvoiceStatus.RejectedByCustomer)
            return "Locked because it went through the e-invoicing system. To change it, issue a credit note.".Translate();
        return null;
    }

    private static string ProviderName(EInvoiceRecord record) => record.Ids.ProviderName ?? UaeFacts.Provider(UaeProvider.ACube).Name;
}
