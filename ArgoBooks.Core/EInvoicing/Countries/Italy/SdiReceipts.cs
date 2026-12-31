using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Italian;

/// <summary>The kinds of SdI message Argo reads.</summary>
public enum SdiReceiptKind
{
    /// <summary>RC: accepted and delivered to the customer.</summary>
    Delivered,

    /// <summary>NS: rejected, with error codes.</summary>
    Rejected,

    /// <summary>MC: accepted, but SdI couldn't deliver it, so the customer finds it in their reserved area.</summary>
    NotDelivered,

    /// <summary>MT: the metadata SdI sends with an invoice it delivers to this business.</summary>
    Metadata
}

/// <summary>One SdI error from a rejection's ListaErrori.</summary>
public sealed record SdiError(string Code, string Description, string? Suggestion);

/// <summary>An SdI receipt read from its XML: what it says about which file, and when.</summary>
public sealed class SdiReceipt
{
    public SdiReceiptKind Kind { get; init; }

    /// <summary>RC, NS, MC or MT.</summary>
    public string Code { get; init; } = string.Empty;

    public string? SdiId { get; init; }

    /// <summary>The name of the invoice file the receipt is about.</summary>
    public string? FileName { get; init; }

    public string? Hash { get; init; }
    public DateTime? ReceivedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public string? Description { get; init; }
    public string? CodiceDestinatario { get; init; }
    public List<SdiError> Errors { get; init; } = [];
}

/// <summary>Reads SdI's receipts, signed as XAdES or wrapped in a .p7m, and turns them into a route's answer.</summary>
public static partial class SdiReceipts
{
    public static bool TryRead(byte[] content, out SdiReceipt receipt)
    {
        receipt = new SdiReceipt();
        XElement? root;
        try
        {
            root = EInvoiceXml.Load(SignedFiles.Unwrap(content)).Root;
        }
        catch (XmlException)
        {
            return false;
        }

        if (root == null)
            return false;

        (SdiReceiptKind Kind, string Code) found;
        switch (root.Name.LocalName)
        {
            case "RicevutaConsegna":
                found = (SdiReceiptKind.Delivered, "RC");
                break;
            case "RicevutaScarto" or "NotificaScarto":
                found = (SdiReceiptKind.Rejected, "NS");
                break;
            case "RicevutaImpossibilitaRecapito" or "NotificaMancataConsegna" or "AttestazioneTrasmissioneFattura":
                found = (SdiReceiptKind.NotDelivered, "MC");
                break;
            case "FileMetadati" or "MetadatiInvioFile":
                found = (SdiReceiptKind.Metadata, "MT");
                break;
            default:
                return false;
        }

        receipt = new SdiReceipt
        {
            Kind = found.Kind,
            Code = found.Code,
            SdiId = Text(root, "IdentificativoSdI"),
            FileName = Text(root, "NomeFile"),
            Hash = Text(root, "Hash"),
            ReceivedAt = Time(Text(root, "DataOraRicezione")),
            DeliveredAt = Time(Text(root, "DataOraConsegna")) ?? Time(Text(root, "DataMessaADisposizione")),
            Description = Text(root, "Descrizione"),
            CodiceDestinatario = Text(root, "CodiceDestinatario") ?? Text(Child(root, "Destinatario"), "Codice"),
            Errors = Child(root, "ListaErrori")?.Elements().Where(e => e.Name.LocalName == "Errore")
                .Select(e => new SdiError(Text(e, "Codice") ?? string.Empty, Text(e, "Descrizione") ?? string.Empty, Text(e, "Suggerimento")))
                .ToList() ?? []
        };
        return true;
    }

    /// <summary>Whether a file name is one of SdI's receipts for an invoice file, such as IT01234567890_00001_RC_001.xml.</summary>
    public static bool IsReceiptName(string? fileName) => fileName != null && ReceiptName().IsMatch(fileName);

    /// <summary>Whether a file name is an invoice file, such as IT01234567890_00001.xml or its signed .xml.p7m.</summary>
    public static bool IsInvoiceName(string? fileName) => fileName != null && InvoiceName().IsMatch(fileName);

    /// <summary>Whether the receipt is about this file, compared by name without its .xml or .p7m ending, since SdI keeps the name as sent.</summary>
    public static bool IsFor(SdiReceipt receipt, string? fileName) =>
        receipt.FileName != null && fileName != null && string.Equals(Stem(receipt.FileName), Stem(fileName), StringComparison.OrdinalIgnoreCase);

    public static string Stem(string fileName)
    {
        var name = Path.GetFileName(fileName.Trim());
        if (name.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name;
    }

    /// <summary>The route's answer for a receipt about one of this business's files; a metadata file is not an answer and gives null.</summary>
    public static EInvoiceRouteResult? Result(SdiReceipt receipt, byte[] content, string fileName, DateTime at)
    {
        var status = receipt.Kind switch
        {
            SdiReceiptKind.Delivered => EInvoiceStatus.Accepted,
            SdiReceiptKind.Rejected => EInvoiceStatus.Rejected,
            SdiReceiptKind.NotDelivered => EInvoiceStatus.AcceptedNotDelivered,
            _ => (EInvoiceStatus?)null
        };
        if (status == null)
            return null;

        var problems = receipt.Errors.Select(e => SdiErrors.Problem(e.Code, EInvoiceProblemSource.TaxSystem, e.Description, e.Suggestion)).ToList();
        return new EInvoiceRouteResult
        {
            Status = status.Value,
            HistoryText = HistoryFor(receipt),
            Ids = new EInvoiceIdentifiers { SdiIdentifier = receipt.SdiId },
            Receipts = [new EInvoiceReceipt { At = at, Kind = receipt.Code, FileName = fileName, Content = content, Summary = SummaryFor(receipt) }],
            Problems = problems
        };
    }

    // History lines are constants so the details window can translate them; codes and file names are left as SdI gave them.
    public const string DeliveredText = "Accepted by SdI and delivered to the customer (receipt RC)";
    public const string NotDeliveredText = "Accepted by SdI, not delivered: the customer finds it in their Fatture e Corrispettivi area (notice MC)";
    public const string RejectedText = "Rejected by SdI (notice NS)";

    private static string HistoryFor(SdiReceipt receipt) => receipt.Kind switch
    {
        SdiReceiptKind.Delivered => DeliveredText,
        SdiReceiptKind.NotDelivered => NotDeliveredText,
        _ when receipt.Errors.Count > 0 => $"Rejected by SdI (notice NS, code {string.Join(", ", receipt.Errors.Select(e => e.Code).Distinct())})",
        _ => RejectedText
    };

    private static string SummaryFor(SdiReceipt receipt) => receipt.Kind switch
    {
        SdiReceiptKind.Rejected => string.Join("; ", receipt.Errors.Select(e => $"{e.Code} {e.Description}".Trim())),
        _ => receipt.Description ?? receipt.SdiId ?? receipt.Code
    };

    private static XElement? Child(XElement? parent, string name) => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static string? Text(XElement? parent, string name) => Child(parent, name).Value();

    private static DateTime? Time(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.UtcDateTime : null;

    [GeneratedRegex(@"^[A-Za-z]{2}[A-Za-z0-9]{2,28}_[A-Za-z0-9]{1,5}_(RC|NS|MC|MT|NE|EC|SE|DT|AT)_[A-Za-z0-9]{3}\.xml(\.p7m)?$", RegexOptions.IgnoreCase)]
    private static partial Regex ReceiptName();

    [GeneratedRegex(@"^[A-Za-z]{2}[A-Za-z0-9]{2,28}_[A-Za-z0-9]{1,5}\.xml(\.p7m)?$", RegexOptions.IgnoreCase)]
    private static partial Regex InvoiceName();
}
