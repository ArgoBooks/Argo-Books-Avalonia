using System.Globalization;
using ArgoBooks.Core.EInvoicing;
using ArgoBooks.Core.EInvoicing.Details;
using ArgoBooks.Core.EInvoicing.French;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Mexican;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Localization;
using ArgoBooks.Services;

namespace ArgoBooks.ViewModels;

/// <summary>How an e-invoicing status chip is coloured.</summary>
public enum EInvoiceChip
{
    Neutral,
    Waiting,
    Ok,
    Failed
}

/// <summary>A label and value the details window shows, with a copy button for identifiers.</summary>
public sealed record EInvoiceField(string Label, string Value);

/// <summary>The words the Invoices page and the e-invoice windows use for a document's place with its tax system.</summary>
public static partial class EInvoiceTexts
{
    /// <summary>The short status a chip shows.</summary>
    public static string Status(EInvoiceRecord record, Customer? customer = null) => PeruChileStatus(record) ?? record.Status switch
    {
        _ when record.France?.Latest is { } french => FrenchStatuses.Name(french.Code),
        _ when GulfStatus(record) is { } gulf => gulf,
        EInvoiceStatus.WaitingToSend => "Waiting to send".Translate(),
        EInvoiceStatus.Sending when record.AwaitsOwner => "No answer".Translate(),
        EInvoiceStatus.Sending => "Sending".Translate(),
        EInvoiceStatus.Accepted when IsFiscalisedReceipt(record, customer) => "Fiscalised".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Germany => "File made".Translate(),
        EInvoiceStatus.Accepted when CfdiCancellation.CancelledOn(record) != null => "Cancelled".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Mexico => "Stamped".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Colombia => "Validated".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Spain && record.Problems.Count > 0 => "Accepted with errors".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Singapore => "Delivered".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil && record.Ids.NfseCancelledAt != null => "Cancelled".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil && record.Ids.NfseReplacedBy != null => "Replaced".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil => "Issued".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan && record.Ids.FbrCancelledInIrisAt != null => "Cancelled in IRIS".Translate(),
        EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan => "Posted".Translate(),
        EInvoiceStatus.Accepted => "Accepted".Translate(),
        EInvoiceStatus.AcceptedNotDelivered => "Accepted, not delivered".Translate(),
        EInvoiceStatus.Rejected when EInvoiceAttention.StoppedByChecks(record) => "Needs fixing".Translate(),
        EInvoiceStatus.Rejected => "Rejected".Translate(),
        EInvoiceStatus.RejectedByCustomer => "Rejected by customer".Translate(),
        EInvoiceStatus.Exported => "Saved for upload".Translate(),
        EInvoiceStatus.NotNeeded when record.Country == EInvoiceCountry.France => "In e-reporting".Translate(),
        _ => "Not needed".Translate()
    };

    /// <summary>The chip's colour for a record, which for a voided Peruvian comprobante is neutral whatever SUNAT said before.</summary>
    public static EInvoiceChip Chip(EInvoiceRecord record) => PeruChileChip(record)
        // A Spanish record the AEAT accepted with errors still needs a corrected record, and a cancelled or replaced NFS-e or an invoice cancelled in IRIS no longer counts.
        ?? (record is { Country: EInvoiceCountry.Spain, Status: EInvoiceStatus.Accepted, Problems.Count: > 0 } ? EInvoiceChip.Waiting
            : record is { Country: EInvoiceCountry.Brazil, Status: EInvoiceStatus.Accepted } && (record.Ids.NfseCancelledAt != null || record.Ids.NfseReplacedBy != null)
                ? EInvoiceChip.Neutral
            : record is { Country: EInvoiceCountry.Pakistan, Status: EInvoiceStatus.Accepted, Ids.FbrCancelledInIrisAt: not null }
                ? EInvoiceChip.Neutral
                : Chip(record.Status));

    public static EInvoiceChip Chip(EInvoiceStatus status) => status switch
    {
        EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered => EInvoiceChip.Ok,
        EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer => EInvoiceChip.Failed,
        EInvoiceStatus.WaitingToSend or EInvoiceStatus.Sending or EInvoiceStatus.Exported => EInvoiceChip.Waiting,
        _ => EInvoiceChip.Neutral
    };

    /// <summary>A problem's meaning in the owner's language, with the values it names, such as the line a check found.</summary>
    public static string MeaningOf(EInvoiceProblem problem) => Fill(problem.Meaning, problem.Values);

    /// <summary>A problem's steps in the owner's language, with the values they name.</summary>
    public static List<string> StepsOf(EInvoiceProblem problem) => problem.WhatToDo.Select(w => Fill(w, problem.Values)).ToList();

    private static string Fill(string text, string[]? values) => values is { Length: > 0 } ? text.TranslateFormat(values) : text.Translate();

    /// <summary>The chip's colour for a record, which a French invoice takes from its latest status.</summary>
    public static EInvoiceChip ChipFor(EInvoiceRecord record) => record.France?.Latest?.Code switch
    {
        null => Chip(record),
        FrenchStatuses.Refused or FrenchStatuses.Rejected or FrenchStatuses.RoutingError => EInvoiceChip.Failed,
        FrenchStatuses.Deposited or FrenchStatuses.Issued or FrenchStatuses.Received or FrenchStatuses.PartlyApproved
            or FrenchStatuses.Disputed or FrenchStatuses.Suspended => EInvoiceChip.Waiting,
        FrenchStatuses.Cancelled => EInvoiceChip.Neutral,
        _ => EInvoiceChip.Ok
    };

    /// <summary>The line under the chip in the invoices list: the tax system's number once it has one, or what went wrong.</summary>
    public static string? ListLine(EInvoiceRecord record)
    {
        if (record.France?.Latest is { } french && record.Problems.Count == 0)
            return FrenchListLine(french);
        if (GulfListLine(record) is { } gulf)
            return gulf;
        if (record.Status is EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer && record.Problems.FirstOrDefault() is { } problem)
        {
            var meaning = string.IsNullOrWhiteSpace(problem.Meaning) ? problem.SystemText ?? string.Empty : MeaningOf(problem);
            return string.IsNullOrWhiteSpace(problem.Code) ? meaning : "{0}, {1}".TranslateFormat(problem.Code, meaning);
        }
        if (record.Country == EInvoiceCountry.Brazil && record.Ids.NfseNumber is { } number)
            return "NFS-e nº {0}".TranslateFormat(number);
        return PeruChileListLine(record) ?? MainId(record.Ids);
    }

    private static string FrenchListLine(FrenchStatusEvent status)
    {
        var day = DateFormatService.Format(Local(status.At));
        return status.By switch
        {
            FrenchStatusParty.Buyer => "Set by the customer on {0}".TranslateFormat(day),
            FrenchStatusParty.Seller => "Sent by you on {0}".TranslateFormat(day),
            FrenchStatusParty.Agent => "Set by the customer's agent on {0}".TranslateFormat(day),
            _ => "From the platforms on {0}".TranslateFormat(day)
        };
    }

    /// <summary>The identifier the tax system or provider gave the document, the one a corrective document quotes.</summary>
    public static string? MainId(EInvoiceIdentifiers ids) =>
        ids.KsefNumber ?? ids.NavTransactionId ?? ids.SdiIdentifier ?? ids.Mark ?? ids.AnafDownloadId ?? ids.AnafUploadIndex
        ?? ids.FinaElectronicId ?? ids.Jir ?? ids.B2BrouterId ?? ids.InvopopId
        // Slovak and Croatian files carry a UUID too, but only a Mexican CFDI is known by it.
        ?? (ids.FacturapiId != null ? ids.Uuid : null)
        ?? ids.Csv ?? ids.NfseKey
        ?? ids.FbrInvoiceNumber;

    /// <summary>The panel's heading: the system's name, or Croatia's fiscalisation for a receipt to a consumer.</summary>
    public static string SystemTitle(EInvoiceRecord record, Customer? customer) =>
        IsFiscalisedReceipt(record, customer) || (record.Country == EInvoiceCountry.Croatia && record.Ids.Zki != null && record.Ids.FinaElectronicId == null)
            ? "Fiscalisation (CIS)".Translate()
            : EInvoiceCountries.SystemName(record.Country);

    /// <summary>A Croatian invoice to a consumer that CIS fiscalised, which prints its JIR and ZKI.</summary>
    public static bool IsFiscalisedReceipt(EInvoiceRecord record, Customer? customer) =>
        record.Country == EInvoiceCountry.Croatia && record.Ids.Jir != null && (customer == null || CustomerKind.IsConsumer(customer));

    /// <summary>Every identifier the record holds, in the order the details window lists them.</summary>
    public static List<EInvoiceField> Identifiers(EInvoiceRecord record)
    {
        var ids = record.Ids;
        var fields = new List<EInvoiceField>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                fields.Add(new EInvoiceField(label, value));
        }

        if (record.Country == EInvoiceCountry.Italy || record.Route == EInvoiceRouteKind.FileExport)
            Add("File name".Translate(), record.FileName);
        Add("KSeF number".Translate(), ids.KsefNumber);
        if (ids.KsefNumber == null)
            Add("KSeF reference".Translate(), ids.KsefReference);
        if (ids.KsefAcquiredAt is { } acquired)
            Add("Received by KSeF".Translate(), Stamp(acquired, seconds: true));
        Add("NAV transaction ID".Translate(), ids.NavTransactionId);
        Add("Identificativo SdI", ids.SdiIdentifier);
        if (ids.SdiIdentifier == null)
            Add("Sent to".Translate(), ids.SdiPecAddress);
        Add("MARK", ids.Mark);
        Add("UID", ids.Uid);
        Add("Authentication code".Translate(), ids.AuthenticationCode);
        Add("Invopop ID".Translate(), ids.InvopopId);
        Add("Provider".Translate(), ids.ProviderName);
        Add("ANAF upload index".Translate(), ids.AnafUploadIndex);
        Add("ANAF download ID".Translate(), ids.AnafDownloadId);
        Add("FINA electronic ID".Translate(), ids.FinaElectronicId);
        Add("JIR", ids.Jir);
        Add("ZKI", ids.Zki);
        Add("B2Brouter ID".Translate(), ids.B2BrouterId);
        if (record.Country is EInvoiceCountry.Slovakia or EInvoiceCountry.Croatia && ids.Jir == null)
            Add("UUID", ids.Uuid);
        if (record.Country == EInvoiceCountry.Singapore)
        {
            Add("Access point reference".Translate(), ids.AccessPointId);
            Add("Invoice UUID".Translate(), ids.Uuid);
            if (record.DecidedAt is { } delivered)
                Add("Delivered on".Translate(), Stamp(delivered, seconds: true));
            Add("Data to IRAS".Translate(), ids.IrasStatus is { } iras ? iras.Translate() : null);
        }
        AddPeruChileIdentifiers(record, Add);
        AddGulfIdentifiers(record, Add);
        if (record.Country == EInvoiceCountry.Mexico)
        {
            Add("Folio fiscal (UUID)".Translate(), ids.Uuid);
            if (record.DecidedAt is { } stamped && !CfdiCancellation.IsRequest(record))
                Add("Stamped on".Translate(), Stamp(stamped, seconds: true));
            if (CfdiCancellation.CancelledOn(record) is { } cancelled)
                Add("Cancelled on".Translate(), Stamp(cancelled, seconds: true));
            Add("SAT certificate number".Translate(), ids.SatCertificateNumber);
            Add("Facturapi ID".Translate(), ids.FacturapiId);
        }
        if (record.Country == EInvoiceCountry.Colombia)
        {
            Add("CUFE", ids.Cufe);
            if (record.Status == EInvoiceStatus.Accepted && record.DecidedAt is { } validated)
                Add("Validated by DIAN on".Translate(), Stamp(validated, seconds: true));
            Add("Dataico ID".Translate(), ids.DataicoId);
        }
        if (record.Country == EInvoiceCountry.Brazil)
        {
            Add("NFS-e number".Translate(), ids.NfseNumber);
            Add("Access key (chave de acesso)".Translate(), ids.NfseKey);
            Add("DPS".Translate(), ids.DpsId);
            if (record.Status == EInvoiceStatus.Accepted && record.DecidedAt is { } issued)
                Add("Issued by the Sefin Nacional".Translate(), Stamp(issued, seconds: true));
            if (ids.NfseCancelledAt is { } cancelled)
                Add("Cancelled on".Translate(), Stamp(cancelled, seconds: true));
            Add("Replaces".Translate(), ids.NfseReplaces);
            Add("Replaced by".Translate(), ids.NfseReplacedBy);
        }
        if (record.Country == EInvoiceCountry.Spain)
        {
            Add("Record".Translate(), ids.Cancellation ? "Cancellation (RegistroAnulacion)".Translate() : "{0} (RegistroAlta)".TranslateFormat(ids.InvoiceType ?? "F1"));
            Add("Fingerprint (huella)".Translate(), ids.Huella);
            Add("Chained to".Translate(), ids.PreviousHuella ?? "First record".Translate());
            Add("Record time".Translate(), ids.RecordTime);
            Add("AEAT's receipt (CSV)".Translate(), ids.Csv);
        }

        if (record.Country == EInvoiceCountry.Pakistan)
        {
            Add("FBR invoice number".Translate(), ids.FbrInvoiceNumber);
            if (ids.FbrItemNumbers is { Count: > 0 } items)
                Add("Item numbers".Translate(), string.Join(", ", items));
            if (record.Status == EInvoiceStatus.Accepted && record.DecidedAt is { } posted)
                Add("Posted to FBR".Translate(), Stamp(posted, seconds: true));
            if (ids.FbrCancelledInIrisAt is { } cancelled)
                Add("Cancelled in IRIS".Translate(), Stamp(cancelled));
        }
        return fields;
    }

    /// <summary>The sentence under the chip saying what the status means for this document.</summary>
    public static string Sentence(EInvoiceRecord record, Customer? customer)
    {
        var system = EInvoiceCountries.SystemName(record.Country);
        var decided = record.DecidedAt ?? record.SentAt ?? record.IssuedAt;
        var day = decided is { } d ? DateFormatService.Format(Local(d)) : string.Empty;
        var time = decided is { } t ? Local(t).ToString("HH:mm", CultureInfo.InvariantCulture) : string.Empty;

        if (PeruChileSentence(record, day, time) is { } own)
            return own;
        if (GulfSentence(record, day, time) is { } gulf)
            return gulf;
        return record.Status switch
        {
            EInvoiceStatus.WaitingToSend when record.Offline =>
                "Issued while {0} couldn't be reached. Argo sends it as soon as {0} answers.".TranslateFormat(system),
            EInvoiceStatus.WaitingToSend when record.Country == EInvoiceCountry.Romania && record.Route == EInvoiceRouteKind.FileExport =>
                "Waiting for ANAF's validator. Argo checks the file as soon as ANAF can be reached, and you can already download it.".Translate(),
            EInvoiceStatus.WaitingToSend => "Waiting to go to {0}. Argo sends it as soon as {0} can be reached.".TranslateFormat(system),
            EInvoiceStatus.Sending when record.Country == EInvoiceCountry.Italy && record.Route == EInvoiceRouteKind.Mailbox =>
                "Sent from your PEC mailbox. SdI checks it and delivers it, usually within a few hours and at most within 5 days. Argo reads SdI's receipt from your mailbox.".Translate(),
            EInvoiceStatus.Sending when record.Country == EInvoiceCountry.Romania && record.Route == EInvoiceRouteKind.FileExport =>
                "You uploaded the file in SPV. When ANAF has processed it, download its answer from SPV and add it here.".Translate(),
            EInvoiceStatus.Sending when record.Route == EInvoiceRouteKind.FileExport =>
                "You uploaded the file to {0}. Add {0}'s receipt here when it arrives.".TranslateFormat(system),
            EInvoiceStatus.Sending when record is { Country: EInvoiceCountry.Pakistan, AwaitsOwner: true } =>
                "Posted to FBR on {0} at {1}, but FBR didn't answer, so Argo won't post it again by itself in case FBR already has it. Check IRIS: if it lists the invoice, enter its FBR number; if not, choose Post again.".TranslateFormat(day, time),
            EInvoiceStatus.Sending when CfdiCancellation.IsRequest(record) =>
                "Argo is cancelling the CFDI with the SAT and checks for the answer by itself. The history below says what it is waiting for.".Translate(),
            EInvoiceStatus.Sending => "Sent to {0}, waiting for its answer. Argo checks for it by itself.".TranslateFormat(system),
            EInvoiceStatus.Accepted when IsFiscalisedReceipt(record, customer) =>
                "The Tax Administration fiscalised this invoice before it printed. The JIR, ZKI and QR code are on the customer's copy.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Germany =>
                "The e-invoice file was made on {0}. Send it to your customer with the invoice.".TranslateFormat(day),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Poland =>
                "KSeF accepted the invoice on {0} at {1} and gave it the number below. Your customer can also download it from KSeF.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when CfdiCancellation.CancelledOn(record) is { } cancelled =>
                "The SAT cancelled the CFDI on {0} at {1}, so it no longer counts for tax.".TranslateFormat(
                    DateFormatService.Format(Local(cancelled)), Local(cancelled).ToString("HH:mm", CultureInfo.InvariantCulture)),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Mexico && record.Environment == EInvoiceEnvironment.Test =>
                "Facturapi stamped this test CFDI on {0} at {1}. Test CFDIs never reach the SAT and don't count for tax.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Mexico =>
                "Facturapi stamped the CFDI on {0} at {1} and sent it to the SAT. Your customer can check it with the folio fiscal below.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Colombia =>
                "DIAN validated the invoice on {0} at {1}. Dataico emailed it to your customer with its XML and the DIAN's application response.".TranslateFormat(day, time),
            EInvoiceStatus.Rejected when record.Country == EInvoiceCountry.Colombia && !EInvoiceAttention.StoppedByChecks(record) =>
                "DIAN rejected the invoice on {0} at {1}. For tax purposes it was never issued, so it is open again: fix what is listed below and send it again with the same number.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Spain && record.Problems.Count > 0 =>
                "The AEAT took the record on {0} at {1} but found errors in it. The invoice stands; send a corrected record (subsanación) to put the record right.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Spain =>
                "The AEAT took the record on {0} at {1} and gave the receipt below. Your customer can check the invoice with the QR code.".TranslateFormat(day, time),
            EInvoiceStatus.Rejected when record.Country == EInvoiceCountry.Spain =>
                "The AEAT refused the record on {0} at {1}. The invoice still stands, so fix what is listed below and Argo sends the record again.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Singapore && record.Environment == EInvoiceEnvironment.Test =>
                "Your access point's sandbox delivered this test invoice on {0} at {1}. Sandbox invoices never reach IRAS.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Singapore && record.Ids.IrasStatus == "Successful" =>
                "Delivered over InvoiceNow to your customer's access point on {0} at {1}. IRAS has the invoice's data for your GST return.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Singapore =>
                "Delivered over InvoiceNow to your customer's access point on {0} at {1}. Its data is on its way to IRAS.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil && record.Ids.NfseCancelledAt is { } gone =>
                "The Sefin Nacional registered the cancellation on {0} at {1}. The NFS-e no longer counts, and its DANFSe prints CANCELADA.".TranslateFormat(
                    DateFormatService.Format(Local(gone)), Local(gone).ToString("HH:mm", CultureInfo.InvariantCulture)),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil && record.Ids.NfseReplacedBy != null =>
                "A replacement NFS-e took this one's place, so it no longer counts. Its DANFSe prints SUBSTITUÍDA.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil && record.Environment == EInvoiceEnvironment.Test =>
                "The Sefin Nacional's test environment issued this NFS-e on {0} at {1}. It has no legal value and doesn't count for tax.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil =>
                "The Sefin Nacional issued the NFS-e on {0} at {1}. Your customer can check it with the access key or the QR code on the DANFSe.".TranslateFormat(day, time),
            EInvoiceStatus.Rejected when record.Country == EInvoiceCountry.Brazil =>
                "The Sefin Nacional refused the DPS on {0} at {1}, so no NFS-e was issued. Fix what is listed below and issue it again with the same DPS number.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan && record.Ids.FbrCancelledInIrisAt is { } gone =>
                "You cancelled this invoice in IRIS on {0}. It no longer counts for sales tax and drops out of your Annex-C.".TranslateFormat(DateFormatService.Format(Local(gone))),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan && record.Environment == EInvoiceEnvironment.Test =>
                "FBR's sandbox took this invoice on {0} at {1}. Sandbox invoices don't count for sales tax.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan =>
                "FBR took the invoice through PRAL on {0} at {1} and gave it the number below, which prints with its QR code. It loads into your Annex-C for the month.".TranslateFormat(day, time),
            EInvoiceStatus.Rejected when record.Country == EInvoiceCountry.Pakistan =>
                "FBR refused the invoice on {0} at {1}, so it has no FBR number and doesn't count as issued. Fix what is listed below and save it to post it again.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Romania && record.Receipts.Any(r => r.Kind == "ZIP") =>
                "ANAF accepted the invoice on {0} at {1}. Its signed copy is saved with the invoice, and for a business customer that copy is the legal invoice.".TranslateFormat(day, time),
            EInvoiceStatus.Accepted => "{0} accepted the invoice on {1} at {2}.".TranslateFormat(system, day, time),
            EInvoiceStatus.AcceptedNotDelivered when record.Country == EInvoiceCountry.Italy =>
                "SdI accepted the invoice on {0} but couldn't deliver it. It still counts as issued, and the customer finds it in their Fatture e Corrispettivi area, so let them know it is there.".TranslateFormat(day),
            EInvoiceStatus.AcceptedNotDelivered =>
                "{0} accepted the invoice on {1} but couldn't deliver it to the customer. It still counts as issued, so let the customer know.".TranslateFormat(system, day),
            EInvoiceStatus.Rejected when EInvoiceAttention.StoppedByChecks(record) =>
                "Argo's checks stopped this invoice before it went to {0}. Fix what is listed below and save it to send it.".TranslateFormat(system),
            EInvoiceStatus.Rejected =>
                "{0} rejected the file on {1} at {2}. For tax purposes the invoice was never issued, so it is open again for you to fix.".TranslateFormat(system, day, time),
            EInvoiceStatus.RejectedByCustomer =>
                "The customer rejected the invoice on {0}. To change it, make a corrective invoice.".TranslateFormat(day),
            EInvoiceStatus.Exported when record.Country == EInvoiceCountry.Romania =>
                "ANAF's validator passed the file. Upload it in SPV within 5 working days of the invoice date, then add the upload index here.".Translate(),
            EInvoiceStatus.Exported when record.Country == EInvoiceCountry.Italy =>
                "Saved as a file for you to upload in Fatture e Corrispettivi. Once it is uploaded, mark it sent, then add SdI's receipt when it arrives.".Translate(),
            EInvoiceStatus.Exported => "Saved as a file for you to upload to {0}.".TranslateFormat(system),
            _ => "This invoice doesn't go to {0}, so nothing was sent.".TranslateFormat(system)
        };
    }

    /// <summary>The line under the invoice summary saying why it can't be changed, or null when it can.</summary>
    public static string? LockLine(EInvoiceRecord record, Customer? customer)
    {
        var system = EInvoiceCountries.SystemName(record.Country);
        if (PeruChileLockLine(record) is { } own)
            return own;
        if (GulfLockLine(record) is { } gulf)
            return gulf;
        return record.Status switch
        {
            EInvoiceStatus.Sending when record.AwaitsOwner =>
                "Locked because {0} may already have it. It stays as it is until you enter {0}'s number or post it again.".TranslateFormat(system),
            EInvoiceStatus.Sending =>
                "Locked while {0} checks it. If {0} rejects it, you can fix it and send it again with the same number and date.".TranslateFormat(system),
            EInvoiceStatus.Accepted when IsFiscalisedReceipt(record, customer) =>
                "Locked because it was fiscalised. A refund is made with a fiscalised credit note.".Translate(),
            EInvoiceStatus.Accepted when CfdiCancellation.CancelledOn(record) != null =>
                "Cancelled with the SAT, so it stays as it is.".Translate(),
            EInvoiceStatus.Accepted or EInvoiceStatus.Rejected when record.Country == EInvoiceCountry.Spain =>
                "Locked because its record went to the AEAT. To change it, issue a factura rectificativa. If it should never have been issued, cancel its record.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil && (record.Ids.NfseCancelledAt != null || record.Ids.NfseReplacedBy != null) =>
                "The NFS-e no longer counts, so the invoice stays as it is.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Brazil =>
                "Locked because its NFS-e was issued. To change it, replace it with a new NFS-e (substituição), or cancel it if the service didn't happen.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Mexico =>
                "Locked because it was stamped. To change it, cancel it with the SAT and issue a replacement, or issue a credit note (CFDI de egreso).".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Colombia =>
                "Locked because DIAN validated it. An invoice can't be cancelled in Colombia: to change it, issue a nota crédito or a nota débito.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan && record.Ids.FbrCancelledInIrisAt != null =>
                "Cancelled in IRIS, so it stays as it is.".Translate(),
            EInvoiceStatus.Accepted when record.Country == EInvoiceCountry.Pakistan =>
                "Locked because FBR has it. To take value off, post a debit note against it. To add more, issue a new invoice.".Translate(),
            EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered when record.Country == EInvoiceCountry.Poland =>
                "Locked because KSeF accepted it. To change it, make a corrective invoice (faktura korygująca), which goes to KSeF the same way.".Translate(),
            EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered =>
                "Locked because {0} accepted it. To change it, make a corrective invoice, which goes to {0} the same way.".TranslateFormat(system),
            EInvoiceStatus.RejectedByCustomer =>
                "Locked because {0} delivered it. The customer rejected it, so put it right with a corrective invoice.".TranslateFormat(system),
            _ => null
        };
    }

    /// <summary>What the QR code beside the identifiers is for.</summary>
    public static string QrCaption(EInvoiceRecord record) => record.Country switch
    {
        EInvoiceCountry.Poland => "QR code I, printed with the KSeF number on every copy you give outside KSeF, so anyone can check the invoice.".Translate(),
        EInvoiceCountry.Croatia => "Printed on the receipt, so your customer can check it with the Tax Administration.".Translate(),
        EInvoiceCountry.Mexico => "Printed on the invoice, so anyone can check it on the SAT's Verifica CFDI page.".Translate(),
        EInvoiceCountry.Colombia => "Printed on every page of the invoice, so anyone can check it in DIAN's catalogue with the CUFE.".Translate(),
        EInvoiceCountry.Peru => "SUNAT's QR code, printed on the comprobante so your customer can check it with SUNAT.".Translate(),
        EInvoiceCountry.Chile => "The timbre electrónico, printed on the DTE so anyone can check it at sii.cl.".Translate(),
        EInvoiceCountry.Spain => "Printed at the top of the invoice under «QR tributario:», so your customer can check it on the AEAT's website.".Translate(),
        EInvoiceCountry.Singapore => "Printed on the invoice.".Translate(),
        EInvoiceCountry.Brazil => "Printed at the top of the DANFSe, so anyone can check the NFS-e on the national portal.".Translate(),
        EInvoiceCountry.Pakistan => "Printed beside FBR's Digital Invoicing logo. It holds the FBR invoice number, so anyone can check the invoice with FBR.".Translate(),
        EInvoiceCountry.SaudiArabia => "Printed on the invoice. Anyone can scan it with ZATCA's app to see the seller, the VAT and the total.".Translate(),
        _ => "Printed on the invoice, so anyone can check it with {0}.".TranslateFormat(EInvoiceCountries.SystemName(record.Country))
    };

    /// <summary>The word the country's invoices are titled with, which the details window heads its summary with.</summary>
    public static string InvoiceWord(EInvoiceRecord record) => record.Country switch
    {
        EInvoiceCountry.Poland => "Faktura",
        EInvoiceCountry.Hungary => "Számla",
        EInvoiceCountry.Italy => "Fattura",
        EInvoiceCountry.Greece => "Τιμολόγιο",
        EInvoiceCountry.Romania => "Factura",
        EInvoiceCountry.Croatia => "Račun",
        EInvoiceCountry.Slovakia => "Faktúra",
        EInvoiceCountry.Mexico or EInvoiceCountry.Spain => "Factura",
        EInvoiceCountry.Colombia => "Factura electrónica de venta",
        EInvoiceCountry.Singapore => "Tax Invoice",
        EInvoiceCountry.France => "Facture",
        EInvoiceCountry.Brazil => "NFS-e",
        EInvoiceCountry.Peru or EInvoiceCountry.Chile => "Factura",
        EInvoiceCountry.Pakistan => "Invoice",
        EInvoiceCountry.SaudiArabia when record.Zatca?.Flow == Core.EInvoicing.Saudi.ZatcaFlow.Reporting => "Simplified tax invoice".Translate(),
        EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates => "Tax invoice".Translate(),
        _ => "Rechnung"
    };

    /// <summary>The customer as an e-invoice names it: the company when there is one, otherwise the person.</summary>
    public static string PartyName(Customer? customer) =>
        string.IsNullOrWhiteSpace(customer?.CompanyName) ? customer?.Name ?? string.Empty : customer.CompanyName.Trim();

    /// <summary>The customer a country's windows name: the company for a DIAN document, whose NIT is the company's, and otherwise the contact.</summary>
    public static string ShownName(EInvoiceCountry country, Customer? customer) =>
        country == EInvoiceCountry.Colombia ? PartyName(customer) : customer?.Name ?? string.Empty;

    /// <summary>What the country calls a customer's tax number on an invoice.</summary>
    public static string TaxIdLabel(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => "NIP",
        EInvoiceCountry.Hungary => "Adószám",
        EInvoiceCountry.Italy => "Partita IVA",
        EInvoiceCountry.Greece => "ΑΦΜ",
        EInvoiceCountry.Romania => "CUI",
        EInvoiceCountry.Croatia => "OIB",
        EInvoiceCountry.Slovakia => "IČ DPH",
        EInvoiceCountry.Mexico => "RFC",
        EInvoiceCountry.Colombia => "NIT",
        EInvoiceCountry.France => "N° TVA",
        EInvoiceCountry.Peru => "RUC",
        EInvoiceCountry.Chile => "RUT",
        EInvoiceCountry.Spain => "NIF",
        EInvoiceCountry.Singapore => "GST Reg No.",
        EInvoiceCountry.Brazil => "CNPJ",
        EInvoiceCountry.Pakistan => "NTN",
        EInvoiceCountry.SaudiArabia => "VAT number".Translate(),
        EInvoiceCountry.UnitedArabEmirates => "TRN",
        _ => "USt-IdNr."
    };

    /// <summary>The words the country's invoices total with: the amount before VAT, the VAT and the total.</summary>
    public static (string Net, string Vat, string Total) TotalWords(EInvoiceCountry country) => country switch
    {
        EInvoiceCountry.Poland => ("Netto", "VAT", "Brutto"),
        EInvoiceCountry.Hungary => ("Nettó", "ÁFA", "Bruttó"),
        EInvoiceCountry.Italy => ("Imponibile", "IVA", "Totale"),
        EInvoiceCountry.Greece => ("Καθαρή αξία", "ΦΠΑ", "Σύνολο"),
        EInvoiceCountry.Romania => ("Total fără TVA", "TVA", "Total"),
        EInvoiceCountry.Croatia => ("Osnovica", "PDV", "Ukupno"),
        EInvoiceCountry.Slovakia => ("Základ dane", "DPH", "Spolu"),
        EInvoiceCountry.Mexico => ("Subtotal", "IVA", "Total"),
        EInvoiceCountry.Colombia => ("Subtotal", "IVA", "Total"),
        EInvoiceCountry.France => ("Total HT", "TVA", "Total TTC"),
        EInvoiceCountry.Peru => ("Op. gravada", "IGV", "Importe total"),
        EInvoiceCountry.Chile => ("Neto", "IVA", "Total"),
        EInvoiceCountry.Spain => ("Base imponible", "IVA", "Total factura"),
        EInvoiceCountry.Singapore => ("Subtotal", "GST", "Total"),
        EInvoiceCountry.Brazil => ("Valor do serviço", "ISS retido", "Valor líquido"),
        EInvoiceCountry.Pakistan => ("Value excl. sales tax", "Sales tax", "Value incl. tax"),
        EInvoiceCountry.SaudiArabia or EInvoiceCountry.UnitedArabEmirates => ("Total excluding VAT".Translate(), "VAT".Translate(), "Total".Translate()),
        _ => ("Netto", "USt.", "Brutto")
    };

    /// <summary>A history line's time: the day and time, or the time alone when it was today.</summary>
    public static string HistoryTime(DateTime at)
    {
        var local = Local(at);
        return local.Date == DateTime.Today
            ? local.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : local.ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);
    }

    public static string Stamp(DateTime at, bool seconds = false) =>
        DateFormatService.Format(Local(at)) + " " + Local(at).ToString(seconds ? "HH:mm:ss" : "HH:mm", CultureInfo.InvariantCulture);

    private static DateTime Local(DateTime at) => at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at;
}
