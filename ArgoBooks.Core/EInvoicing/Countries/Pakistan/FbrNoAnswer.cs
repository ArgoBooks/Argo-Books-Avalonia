using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Services.Pakistan;

namespace ArgoBooks.Core.EInvoicing.Pakistani;

/// <summary>What the owner does with a post FBR didn't answer, once they have looked for it in IRIS.</summary>
public static class FbrNoAnswer
{
    public static bool Is(EInvoiceRecord? record) => record is { Country: EInvoiceCountry.Pakistan, AwaitsOwner: true };

    /// <summary>Queues the document to post again, for when IRIS doesn't list it.</summary>
    public static bool PostAgain(CompanyData data, EInvoiceDocumentKind kind, string documentId, EInvoiceRecord record, DateTime now)
    {
        if (!Is(record))
            return false;
        record.AwaitsOwner = false;
        record.Status = EInvoiceStatus.WaitingToSend;
        record.Log(now, FbrRoute.PostingAgain, EInvoiceHistoryState.Waiting);
        EInvoiceIssuer.Queue(data, kind, documentId, record, now);
        return true;
    }

    /// <summary>Takes the FBR invoice number IRIS lists for the document, which stands for the answer FBR didn't give.</summary>
    public static bool EnterNumber(EInvoiceRecord record, string? number, DateTime now)
    {
        var typed = new string((number ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
        if (!Is(record) || !IsFbrNumber(typed))
            return false;
        record.AwaitsOwner = false;
        record.Status = EInvoiceStatus.Accepted;
        record.Ids.FbrInvoiceNumber = typed;
        // FBR took the document when it was posted, and IRIS's 72 hours to cancel it run from then.
        record.DecidedAt = record.History.LastOrDefault(h => h.Text is FbrRoute.PostedProduction or FbrRoute.PostedSandbox)?.At ?? now;
        record.Problems = [];
        record.Deadline = null;
        record.Offline = false;
        record.Log(now, FbrRoute.NumberFromIris);
        return true;
    }

    /// <summary>Whether a number is in FBR's form: the seller's NTN or CNIC, DI, and the time FBR received it, such as 4821736DI1801912807413.</summary>
    public static bool IsFbrNumber(string? number)
    {
        var at = number?.IndexOf("DI", StringComparison.Ordinal) ?? -1;
        return at > 0 && FbrDigitalInvoicing.IsNtnOrCnic(number![..at]) && number[(at + 2)..] is { Length: >= 10 } time && time.All(char.IsAsciiDigit);
    }
}
