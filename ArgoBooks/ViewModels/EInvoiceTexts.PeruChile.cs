using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Chilean;
using ArgoBooks.Core.EInvoicing.Peruvian;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>Peru's and Chile's words: SUNAT's observations, boletas waiting for the daily summary and bajas; the SII's reparos and the buyer's eight days.</summary>
public static partial class EInvoiceTexts
{
    /// <summary>The day the buyer's eight days are counted against; the screens tool fixes it.</summary>
    internal static Func<DateTime> Today { get; set; } = () => DateTime.Today;

    private static string? PeruChileStatus(EInvoiceRecord record) => record switch
    {
        { Peru.Baja.State: PeruBajaState.Accepted } => "Voided".Translate(),
        { Peru.Baja.State: PeruBajaState.Sent } => "Voiding".Translate(),
        { Status: EInvoiceStatus.Sending, Peru.InDailySummary: true } => "In the daily summary".Translate(),
        { Status: EInvoiceStatus.Accepted, Peru.Answer: PeruSunatAnswer.AcceptedWithObservations } => "Accepted with observations".Translate(),
        { Status: EInvoiceStatus.Accepted, Chile.Answer: ChileSiiAnswer.AcceptedWithReparos } => "Accepted with reparos".Translate(),
        { Status: EInvoiceStatus.RejectedByCustomer, Chile.IsClaimed: true } => "Claimed by the buyer".Translate(),
        { Status: EInvoiceStatus.Accepted, Chile.IsAcceptedByBuyer: true } => "Accepted by the buyer".Translate(),
        _ => null
    };

    /// <summary>The chip's words in the invoices lists, whose column is narrow: a Peruvian or Chilean status in short, otherwise the usual one.</summary>
    public static string ListStatus(EInvoiceRecord record, Customer? customer = null) => record switch
    {
        { Peru.Baja: not null } => Status(record, customer),
        { Status: EInvoiceStatus.Accepted, Peru.Answer: PeruSunatAnswer.AcceptedWithObservations } => "Observed".Translate(),
        { Status: EInvoiceStatus.Accepted, Chile.Answer: ChileSiiAnswer.AcceptedWithReparos } => "With reparos".Translate(),
        { Status: EInvoiceStatus.RejectedByCustomer, Chile.IsClaimed: true } => "Claimed".Translate(),
        { Status: EInvoiceStatus.Accepted, Chile.IsAcceptedByBuyer: true } => "Buyer accepted".Translate(),
        _ => Status(record, customer)
    };

    private static EInvoiceChip? PeruChileChip(EInvoiceRecord record) => record.Peru?.Baja?.State switch
    {
        PeruBajaState.Accepted => EInvoiceChip.Neutral,
        PeruBajaState.Sent => EInvoiceChip.Waiting,
        _ => null
    };

    private static string? PeruChileListLine(EInvoiceRecord record)
    {
        if (record.Peru is { } peru)
        {
            if (peru.Baja is { State: PeruBajaState.Accepted, AnsweredAt: { } voided })
                return "Baja accepted {0}".TranslateFormat(DayMonth(voided));
            if (record.Status == EInvoiceStatus.Sending && peru.InDailySummary && record.IssuedAt is { } issued)
                return "To SUNAT by {0}".TranslateFormat(DayMonth(PeruDeadlines.SendBy(PeruDocumentType.Boleta, issued)));
            if (peru.Answer == PeruSunatAnswer.AcceptedWithObservations)
                return "Observation {0}".TranslateFormat(peru.SunatCode ?? string.Empty);
            return null;
        }
        if (record.Chile is { } chile && record.Status == EInvoiceStatus.Accepted)
        {
            if (chile.Answer == ChileSiiAnswer.AcceptedWithReparos)
                return "Reparo from the SII".Translate();
            if (chile.BuyerEvents.FirstOrDefault(e => e.Code is "ACD" or "ERM") is { } accepted)
                return "On {0}".TranslateFormat(DayMonth(accepted.At));
            if (DteTypes.BuyerAnswers(chile.DteType) && chile.ClaimDeadline is { } deadline && Today() <= deadline)
                return "Buyer has until {0}".TranslateFormat(DayMonth(deadline));
        }
        return null;
    }

    /// <summary>When the step a document waits on happens: now, or for a boleta in the daily summary the day it reaches SUNAT by.</summary>
    public static string WaitingTime(EInvoiceRecord record) =>
        record is { Peru.InDailySummary: true, IssuedAt: { } issued }
            ? "By {0}".TranslateFormat(DayMonth(PeruDeadlines.SendBy(PeruDocumentType.Boleta, issued)))
            : "Now".Translate();

    // The list column is narrow, so its lines give the day and month only, as the history does.
    private static string DayMonth(DateTime date) => date.ToString("dd/MM", CultureInfo.InvariantCulture);

    private static void AddPeruChileIdentifiers(EInvoiceRecord record, Action<string, string?> add)
    {
        if (record.Peru is { } peru)
        {
            if (peru.SunatCode != null)
                add("SUNAT's answer".Translate(), string.IsNullOrWhiteSpace(peru.SunatDescription) ? peru.SunatCode : $"{peru.SunatCode} · {peru.SunatDescription}");
            add("Observation".Translate(), peru.SunatNote);
            add("Hash (valor resumen)".Translate(), peru.Hash);
            add("Ticket of the baja".Translate(), peru.Baja?.Ticket);
            add("Link for the customer".Translate(), peru.Link);
        }
        if (record.Chile is { } chile)
        {
            add("Folio", chile.Folio.ToString(CultureInfo.InvariantCulture));
            add("SII track ID".Translate(), chile.TrackId);
            if (chile.SiiReceivedAt is { } received)
                add("Received by the SII".Translate(), Stamp(received));
            add("SII's note".Translate(), chile.SiiText);
        }
    }

    private static string? PeruChileSentence(EInvoiceRecord record, string day, string time)
    {
        if (record.Peru is { } peru)
        {
            var word = PeruDocuments.Name(peru.Type).Replace(" electrónica", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
            if (peru.Baja is { State: PeruBajaState.Accepted } voided)
                return "You voided this {0} with a comunicación de baja, which SUNAT accepted on {1}. It no longer counts for tax.".TranslateFormat(
                    word, DateFormatService.Format(voided.AnsweredAt ?? voided.SentAt));
            if (peru.Baja is { State: PeruBajaState.Sent } sent)
                return "The comunicación de baja went to SUNAT on {0} with ticket {1}. Argo checks for SUNAT's answer by itself.".TranslateFormat(
                    DateFormatService.Format(sent.SentAt), sent.Ticket ?? string.Empty);
            if (record.Status == EInvoiceStatus.Sending && peru.InDailySummary)
                return "The boleta counts as issued from the moment you gave it. Nubefact sends it to SUNAT in its daily summary by itself, at the latest by {0}.".TranslateFormat(
                    DateFormatService.Format(PeruDeadlines.SendBy(PeruDocumentType.Boleta, record.IssuedAt ?? Today())));
            if (record.Status == EInvoiceStatus.Accepted && peru.Answer == PeruSunatAnswer.AcceptedWithObservations)
                return "SUNAT accepted the {0} on {1} at {2} with an observation. It counts as issued; put right what SUNAT noted on your next comprobantes.".TranslateFormat(word, day, time);
            if (record.Status == EInvoiceStatus.Accepted)
                return "SUNAT accepted the {0} on {1} at {2}. Your customer can check it with SUNAT using the QR code.".TranslateFormat(word, day, time);
            return null;
        }
        if (record.Chile is not { } chile)
            return null;
        if (record.Status == EInvoiceStatus.RejectedByCustomer && chile.IsClaimed)
        {
            var claim = chile.BuyerEvents.First(e => ChileBuyerActions.IsClaim(e.Code));
            return "The buyer claimed this factura in the SII's registry on {0}. Cancel it with a nota de crédito that cites it.".TranslateFormat(DateFormatService.Format(claim.At));
        }
        if (record.Status != EInvoiceStatus.Accepted)
            return null;
        if (chile.Answer == ChileSiiAnswer.AcceptedWithReparos)
            return "The SII accepted the DTE on {0} at {1} with reparos. It counts as issued; the SII's note says what to correct next time.".TranslateFormat(day, time);
        if (chile.BuyerEvents.FirstOrDefault(e => e.Code is "ACD" or "ERM") is { } accepted)
            return "The SII accepted the DTE on {0}, and the buyer accepted it on {1}, so it can no longer be claimed.".TranslateFormat(day, DateFormatService.Format(accepted.At));
        if (!DteTypes.BuyerAnswers(chile.DteType))
            return "The SII accepted the {0} on {1} at {2}.".TranslateFormat(DteTypes.Name(chile.DteType).ToLowerInvariant(), day, time);
        if (chile.ClaimDeadline is { } deadline && Today() <= deadline)
            return "The SII accepted the DTE on {0} at {1}. The buyer has until {2} to accept or claim it; after that it counts as accepted.".TranslateFormat(
                day, time, DateFormatService.Format(deadline));
        return "The SII accepted the DTE on {0}. The buyer's eight days have passed, so it counts as accepted.".TranslateFormat(day);
    }

    private static string? PeruChileLockLine(EInvoiceRecord record)
    {
        if (record.Peru is { } peru)
        {
            if (peru.Baja?.State == PeruBajaState.Accepted)
                return "Voided with SUNAT, so it stays as it is.".Translate();
            if (record.Status == EInvoiceStatus.Sending && peru.InDailySummary)
                return "Locked because the boleta was issued. To change it, issue a nota de crédito.".Translate();
            if (record.Status != EInvoiceStatus.Accepted)
                return null;
            var voidBy = PeruDeadlines.VoidBy(record.IssuedAt ?? Today());
            return Today() <= voidBy && peru.Baja == null
                ? "Locked because SUNAT accepted it. To change it, issue a nota de crédito or débito. If the customer hasn't received it, you can void it with a baja until {0}.".TranslateFormat(DateFormatService.Format(voidBy))
                : "Locked because SUNAT accepted it. To change it, issue a nota de crédito or débito.".Translate();
        }
        if (record.Chile == null)
            return null;
        return record.Status switch
        {
            EInvoiceStatus.Accepted => "Locked because the SII accepted it. To change it, issue a nota de crédito or débito that cites it.".Translate(),
            EInvoiceStatus.RejectedByCustomer => "Locked because the SII has it. The buyer's claim is settled with a nota de crédito that cites it.".Translate(),
            _ => null
        };
    }
}
