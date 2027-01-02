using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>What adding ANAF's answer found.</summary>
public enum AnafAnswerAdded
{
    Accepted,
    Rejected,
    NotAnAnswer,
    OtherUpload,
    NotWaiting
}

/// <summary>The file route's steps after the validator: the owner uploads in SPV, notes the upload index, then adds the ZIP ANAF answers with.</summary>
public static class RomaniaUploads
{
    // History lines are constants because the details window translates them when it shows them.
    public const string UploadedText = "Uploaded in SPV, waiting for ANAF's answer";
    public const string AcceptedText = "Accepted by ANAF, its signed copy is saved with the invoice";
    public const string RejectedText = "Rejected by ANAF";

    public static bool CanRecordUpload(EInvoiceRecord record) => record is { Country: EInvoiceCountry.Romania, Status: EInvoiceStatus.Exported };

    public static bool CanAddAnswer(EInvoiceRecord record) =>
        record.Country == EInvoiceCountry.Romania
        && (record.Status == EInvoiceStatus.Exported || (record.Status == EInvoiceStatus.Sending && record.Route == EInvoiceRouteKind.FileExport));

    /// <summary>Notes the upload index SPV showed, a number, so the invoice waits for ANAF's answer; false when the index isn't one.</summary>
    public static bool RecordUploadIndex(EInvoiceRecord record, string? index, DateTime now)
    {
        var digits = index?.Trim();
        if (!CanRecordUpload(record) || string.IsNullOrEmpty(digits) || digits.Length > 20 || !digits.All(char.IsAsciiDigit))
            return false;
        record.Ids.AnafUploadIndex = digits;
        record.Status = EInvoiceStatus.Sending;
        record.Route = EInvoiceRouteKind.FileExport;
        record.SentAt ??= now;
        record.Log(now, UploadedText, EInvoiceHistoryState.Waiting);
        return true;
    }

    /// <summary>Adds the ZIP downloaded from SPV: the signed invoice makes it Accepted, and the file of errors Rejected with what to fix.</summary>
    public static AnafAnswerAdded AddAnswer(EInvoiceRecord record, byte[] zip, string fileName, DateTime now, DateTime issuedOn)
    {
        if (!CanAddAnswer(record))
            return AnafAnswerAdded.NotWaiting;
        var invoice = AnafZip.Invoice(zip);
        var errors = AnafZip.Errors(zip);
        if (invoice == null && errors.Count == 0)
            return AnafAnswerAdded.NotAnAnswer;
        var index = UploadIndex(zip);
        if (record.Ids.AnafUploadIndex is { } known ? index != known : invoice is { } signed && !SameInvoice(signed.Content, record.File))
            return AnafAnswerAdded.OtherUpload;

        var name = Path.GetFileNameWithoutExtension(fileName);
        var accepted = errors.Count == 0;
        var result = new EInvoiceRouteResult
        {
            Status = accepted ? EInvoiceStatus.Accepted : EInvoiceStatus.Rejected,
            Ids = new EInvoiceIdentifiers
            {
                AnafUploadIndex = index,
                AnafDownloadId = name.Length > 0 && name.All(char.IsAsciiDigit) ? name : null
            },
            Receipts = [new EInvoiceReceipt { At = now, Kind = "ZIP", FileName = Path.GetFileName(fileName), Content = zip }],
            Problems = AnafMessages.Problems(errors),
            HistoryText = accepted ? AcceptedText : RejectedText
        };
        record.Route = EInvoiceRouteKind.FileExport;
        record.SentAt ??= now;
        EInvoiceResults.Apply(record, result, now, issuedOn);
        return accepted ? AnafAnswerAdded.Accepted : AnafAnswerAdded.Rejected;
    }

    /// <summary>The upload index ANAF names the ZIP's files after, such as 3828.xml and semnatura_3828.xml.</summary>
    private static string? UploadIndex(byte[] zip)
    {
        foreach (var (name, _) in AnafZip.Files(zip))
        {
            var stem = Path.GetFileNameWithoutExtension(name);
            if (stem.StartsWith("semnatura_", StringComparison.OrdinalIgnoreCase))
                stem = stem["semnatura_".Length..];
            if (stem.Length > 0 && stem.All(char.IsAsciiDigit))
                return stem;
        }
        return null;
    }

    private static bool SameInvoice(byte[] signed, byte[]? ours)
    {
        if (ours == null)
            return true;
        return Number(signed) is { } a && a == Number(ours);
    }

    private static string? Number(byte[] xml)
    {
        try
        {
            var root = EInvoiceXml.Load(xml).Root;
            return root?.Elements().FirstOrDefault(e => e.Name.LocalName == "ID")?.Value.Trim();
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
