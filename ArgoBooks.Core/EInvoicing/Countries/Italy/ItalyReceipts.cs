using System.Security.Cryptography;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>What SdI said, when the owner types it from the receipt in Fatture e Corrispettivi.</summary>
public enum SdiTypedOutcome
{
    Delivered,
    NotDelivered,
    Rejected
}

public enum SdiReceiptAdded
{
    Added,
    NotAReceipt,
    OtherFile,
    NotWaiting
}

/// <summary>The file route's own steps: the owner uploads the file to SdI, marks it sent, then adds SdI's receipt by importing or typing it.</summary>
public static class ItalyReceipts
{
    public const string MarkedSent = "Uploaded to SdI, waiting for SdI's receipt";

    public static bool CanMarkSent(EInvoiceRecord record) =>
        record.Country == EInvoiceCountry.Italy && record.Status == EInvoiceStatus.Exported;

    public static bool CanAddReceipt(EInvoiceRecord record) =>
        record.Country == EInvoiceCountry.Italy && record.Status is EInvoiceStatus.Exported or EInvoiceStatus.Sending;

    /// <summary>Notes that the owner uploaded the saved file, which locks the invoice until SdI answers.</summary>
    public static bool MarkSent(CompanyData data, EInvoiceRecord record, DateTime now)
    {
        if (!CanMarkSent(record))
            return false;

        record.Status = EInvoiceStatus.Sending;
        record.SentAt = now;
        record.Log(now, MarkedSent, EInvoiceHistoryState.Waiting);
        data.MarkAsModified();
        return true;
    }

    /// <summary>Applies an RC, NS or MC receipt the owner downloaded from SdI, plain or as .p7m, after checking it is about this record's file.</summary>
    public static SdiReceiptAdded AddReceipt(CompanyData data, EInvoiceRecord record, byte[] content, string fileName, DateTime now)
    {
        if (!CanAddReceipt(record))
            return SdiReceiptAdded.NotWaiting;
        if (!SdiReceipts.TryRead(content, out var receipt))
            return SdiReceiptAdded.NotAReceipt;
        if (!SdiReceipts.IsFor(receipt, record.FileName) || !HashMatches(receipt, record))
            return SdiReceiptAdded.OtherFile;
        if (SdiReceipts.Result(receipt, content, fileName, now) is not { } result)
            return SdiReceiptAdded.NotAReceipt;

        EInvoiceResults.Apply(record, result, now, record.IssuedAt ?? now);
        data.MarkAsModified();
        return SdiReceiptAdded.Added;
    }

    /// <summary>Applies what the owner typed from SdI's receipt: the outcome, SdI's identifier and, for a rejection, its error codes.</summary>
    public static bool AddTypedReceipt(CompanyData data, EInvoiceRecord record, SdiTypedOutcome outcome, string? sdiId,
        IEnumerable<string>? errorCodes, DateTime now)
    {
        if (!CanAddReceipt(record))
            return false;

        var codes = (errorCodes ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).Distinct().ToList();
        var receipt = new SdiReceipt
        {
            Kind = outcome switch
            {
                SdiTypedOutcome.Delivered => SdiReceiptKind.Delivered,
                SdiTypedOutcome.NotDelivered => SdiReceiptKind.NotDelivered,
                _ => SdiReceiptKind.Rejected
            },
            Code = outcome switch
            {
                SdiTypedOutcome.Delivered => "RC",
                SdiTypedOutcome.NotDelivered => "MC",
                _ => "NS"
            },
            SdiId = string.IsNullOrWhiteSpace(sdiId) ? null : sdiId.Trim(),
            FileName = record.FileName,
            Errors = codes.Select(c => new SdiError(c, string.Empty, null)).ToList()
        };

        var result = SdiReceipts.Result(receipt, [], string.Empty, now)!;
        result.Receipts.Clear();
        EInvoiceResults.Apply(record, result, now, record.IssuedAt ?? now);
        data.MarkAsModified();
        return true;
    }

    /// <summary>SdI's Hash is the SHA-256 of the file it received, so a receipt with a different hash is about another copy of the file.</summary>
    private static bool HashMatches(SdiReceipt receipt, EInvoiceRecord record) =>
        string.IsNullOrWhiteSpace(receipt.Hash) || record.File == null
        || string.Equals(Convert.ToHexString(SHA256.HashData(record.File)), receipt.Hash.Trim(), StringComparison.OrdinalIgnoreCase);
}
