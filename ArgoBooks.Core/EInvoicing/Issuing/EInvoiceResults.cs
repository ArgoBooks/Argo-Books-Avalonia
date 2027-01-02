using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Issuing;

/// <summary>Copies what a route answered onto the document's record.</summary>
public static class EInvoiceResults
{
    /// <summary>Whether a status is the tax system's last word on the document.</summary>
    public static bool IsFinal(EInvoiceStatus status) => status is EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered
        or EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer or EInvoiceStatus.NotNeeded;

    /// <summary>Applies a route's answer that is not a try-again: status, identifiers, receipts, problems, dates and a history line, which a repeated wait doesn't add again.</summary>
    public static void Apply(EInvoiceRecord record, EInvoiceRouteResult result, DateTime now, DateTime issuedOn)
    {
        record.Status = result.Status;
        if (result.Ids != null)
            CopySet(result.Ids, record.Ids);
        record.Receipts.AddRange(result.Receipts);
        if (result.Status is EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer || result.Problems.Count > 0)
            record.Problems = [.. result.Problems];
        else if (result.Status is EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered)
            record.Problems = [];

        if (result.Status != EInvoiceStatus.Exported)
            record.SentAt ??= now;
        if (IsFinal(result.Status))
        {
            record.DecidedAt = now;
            record.Offline = record.Offline && result.Status is not (EInvoiceStatus.Accepted or EInvoiceStatus.AcceptedNotDelivered);
        }

        record.Deadline = result.Status == EInvoiceStatus.Rejected
            ? EInvoiceDeadlines.ToResend(record.Country, now, issuedOn)
            : IsFinal(result.Status) ? null : record.Deadline;

        var state = result.Status switch
        {
            EInvoiceStatus.Rejected or EInvoiceStatus.RejectedByCustomer => EInvoiceHistoryState.Failed,
            EInvoiceStatus.Sending => EInvoiceHistoryState.Waiting,
            _ => EInvoiceHistoryState.Done
        };
        var text = result.HistoryText ?? DefaultText(result.Status);
        if (state != EInvoiceHistoryState.Waiting || record.History.LastOrDefault() is not { State: EInvoiceHistoryState.Waiting } last || last.Text != text)
            record.Log(now, text, state);
    }

    /// <summary>Notes a try-again on the record without changing what the tax system last said.</summary>
    public static void ApplyRetry(EInvoiceRecord record, EInvoiceRouteResult result, DateTime now, DateTime nextAttempt)
    {
        if (record.Status == EInvoiceStatus.Sending && record.SentAt == null)
            record.Status = EInvoiceStatus.WaitingToSend;
        record.Log(now, result.HistoryText ?? CouldNotReach, EInvoiceHistoryState.Waiting);
    }

    // The history lines are constants because the details window translates them when it shows them, and the translation tool reads constants.
    public const string Issued = "Issued and waiting to send";
    public const string SavedForUpload = "Saved as a file to upload";
    public const string WaitingForCheck = "Saved, waiting for the tax system's validator before you upload it";
    public const string FileMade = "E-invoice file made";
    public const string NotNeededText = "Not needed for this invoice";
    public const string StoppedByChecks = "Stopped before sending: something needs fixing";
    public const string SentText = "Sent, waiting for an answer";
    public const string AcceptedText = "Accepted";
    public const string AcceptedNotDeliveredText = "Accepted, not delivered to the customer";
    public const string RejectedText = "Rejected";
    public const string RejectedByCustomerText = "Rejected by the customer";
    public const string CouldNotReach = "Couldn't reach the tax system, trying again soon";
    public const string IssuedOffline = "Issued offline, to be sent when the tax system answers";
    public const string SentAgain = "Fixed and waiting to send again";
    public const string Withdrawn = "Taken out before it was sent";

    private static string DefaultText(EInvoiceStatus status) => status switch
    {
        EInvoiceStatus.Sending => SentText,
        EInvoiceStatus.Accepted => AcceptedText,
        EInvoiceStatus.AcceptedNotDelivered => AcceptedNotDeliveredText,
        EInvoiceStatus.Rejected => RejectedText,
        EInvoiceStatus.RejectedByCustomer => RejectedByCustomerText,
        EInvoiceStatus.Exported => SavedForUpload,
        EInvoiceStatus.NotNeeded => NotNeededText,
        _ => Issued
    };

    // Every identifier property is a nullable string, int or date, so copying the ones set by reflection keeps up with new countries' ids.
    private static void CopySet(EInvoiceIdentifiers from, EInvoiceIdentifiers to)
    {
        foreach (var property in typeof(EInvoiceIdentifiers).GetProperties())
        {
            if (property.CanWrite && property.GetValue(from) is { } value)
                property.SetValue(to, value);
        }
    }
}
