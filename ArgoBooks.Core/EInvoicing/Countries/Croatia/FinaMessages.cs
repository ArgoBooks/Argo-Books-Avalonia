using System.Globalization;
using System.Xml.Linq;

namespace ArgoBooks.Core.EInvoicing.Croatian;

/// <summary>FINA's answer header (MessageAck), with ACCEPTED, MSG_NOT_VALID or SYSTEM_ERROR.</summary>
public sealed record FinaAck(string Status, int Code, string? Text)
{
    public bool Accepted => Status == "ACCEPTED";
}

/// <summary>An invoice FINA lists for the business, from GetB2BIncomingInvoiceList.</summary>
public sealed record FinaIncoming(long InvoiceId, string SupplierId, string SupplierName, string SupplierInvoiceId, DateOnly? IssueDate, decimal Amount,
    string? Currency, string Status);

/// <summary>
/// The SOAP bodies of FINA e-Račun's web services for business users: sending (SendB2BOutgoingInvoicePKIWebService) and
/// the synchronous B2BFinaInvoiceWebService for status, incoming invoices and status changes, from FINA's WSDL and schemas.
/// </summary>
public static class FinaMessages
{
    public const string HrCiusSpecification = "urn:cen.eu:en16931:2017#compliant#urn:mfin.gov.hr:cius-2025:1.0#conformant#urn:mfin.gov.hr:ext-2025:1.0";
    private static readonly XNamespace Components = "http://fina.hr/eracun/b2b/invoicewebservicecomponents/v0.1";
    private static readonly XNamespace Send = "http://fina.hr/eracun/b2b/pki/SendB2BOutgoingInvoice/v0.1";
    private static readonly XNamespace Status = "http://fina.hr/eracun/b2b/pki/GetB2BOutgoingInvoiceStatus/v0.1";
    private static readonly XNamespace Echo = "http://fina.hr/eracun/b2b/pki/Echo/v0.1";
    private static readonly XNamespace List = "http://fina.hr/eracun/b2b/sync/GetB2BIncomingInvoiceList/v0.1";
    private static readonly XNamespace Get = "http://fina.hr/eracun/b2b/sync/GetB2BIncomingInvoice/v0.1";
    private static readonly XNamespace Change = "http://fina.hr/eracun/b2b/ChangeB2BIncomingInvoiceStatus/v0.1";

    public const string EchoAction = "http://fina.hr/eracun/b2b/Echo";
    public const string SendAction = "http://fina.hr/eracun/b2b/SendB2BOutgoingInvoice";
    public const string StatusAction = "http://fina.hr/eracun/b2b/GetB2BOutgoingInvoiceStatus";
    public const string ListAction = "http://fina.hr/eracun/b2b/GetB2BIncomingInvoiceList";
    public const string GetAction = "http://fina.hr/eracun/b2b/GetB2BIncomingInvoice";
    public const string ChangeAction = "http://fina.hr/eracun/b2b/ChangeB2BIncomingInvoiceStatus";

    private static XElement Supplier(string oib, int type) => new(Components + "HeaderSupplier",
        new XElement(Components + "MessageID", Guid.NewGuid().ToString()),
        new XElement(Components + "SupplierID", "9934:" + oib),
        new XElement(Components + "MessageType", type.ToString(CultureInfo.InvariantCulture)));

    private static XElement Buyer(string oib, int type) => new(Components + "HeaderBuyer",
        new XElement(Components + "MessageID", Guid.NewGuid().ToString()),
        new XElement(Components + "BuyerID", "9934:" + oib),
        new XElement(Components + "MessageType", type.ToString(CultureInfo.InvariantCulture)));

    private static string Text(XElement element) => element.ToString(SaveOptions.DisableFormatting);

    public static string EchoMessage(string oib) => Text(new XElement(Echo + "EchoMsg", Supplier(oib, 9999),
        new XElement(Echo + "Data", new XElement(Echo + "EchoData", new XElement(Echo + "Echo", "Argo Books")))));

    /// <summary>SendB2BOutgoingInvoiceMsg (9001) with the signed HR-CIUS invoice or credit note in base64.</summary>
    public static string SendMessage(string oib, string number, string buyerId, byte[] ubl, bool creditNote) => Text(
        new XElement(Send + "SendB2BOutgoingInvoiceMsg", Supplier(oib, 9001),
            new XElement(Send + "Data",
                new XElement(Send + "B2BOutgoingInvoiceEnvelope",
                    new XElement(Send + "XMLStandard", "UBL"),
                    new XElement(Send + "SpecificationIdentifier", HrCiusSpecification),
                    new XElement(Send + "SupplierInvoiceID", number),
                    new XElement(Send + "BuyerID", buyerId),
                    new XElement(Send + (creditNote ? "CreditNoteEnvelope" : "InvoiceEnvelope"), Convert.ToBase64String(ubl))))));

    /// <summary>GetB2BOutgoingInvoiceStatusMsg (9011), found by the invoice number and its year.</summary>
    public static string StatusMessage(string oib, string number, int year) => Text(
        new XElement(Status + "GetB2BOutgoingInvoiceStatusMsg", Supplier(oib, 9011),
            new XElement(Status + "Data",
                new XElement(Status + "B2BOutgoingInvoiceStatus",
                    new XElement(Status + "SupplierInvoiceID", number),
                    new XElement(Status + "InvoiceYear", year.ToString(CultureInfo.InvariantCulture))))));

    /// <summary>GetB2BIncomingInvoiceListMsg (9101) for invoices still in RECEIVED, the ones the business hasn't taken yet.</summary>
    public static string ListMessage(string oib) => Text(
        new XElement(List + "GetB2BIncomingInvoiceListMsg", Buyer(oib, 9101),
            new XElement(List + "Data",
                new XElement(List + "B2BIncomingInvoiceList",
                    new XElement(Components + "Filter",
                        new XElement(Components + "InvoiceStatus", new XElement(Components + "StatusCode", "RECEIVED")))))));

    public static string GetMessage(string oib, long invoiceId) => Text(
        new XElement(Get + "GetB2BIncomingInvoiceMsg", Buyer(oib, 9103),
            new XElement(Get + "Data", new XElement(Get + "B2BIncomingInvoice", new XElement(Get + "InvoiceID", invoiceId.ToString(CultureInfo.InvariantCulture))))));

    /// <summary>ChangeB2BIncomingInvoiceStatusMsg (107): RECEIVING_CONFIRMED once taken, or REJECTED with its reason code and note.</summary>
    public static string ChangeMessage(string oib, long invoiceId, string status, string? reasonCode = null, string? note = null) => Text(
        new XElement(Change + "ChangeB2BIncomingInvoiceStatusMsg", Buyer(oib, 107),
            new XElement(Change + "Data",
                new XElement(Change + "B2BIncomingInvoiceStatus",
                    new XElement(Change + "InvoiceID", invoiceId.ToString(CultureInfo.InvariantCulture)),
                    new XElement(Components + "InvoiceStatus",
                        new XElement(Components + "StatusCode", status),
                        reasonCode == null ? null : new XElement(Components + "CodeReason", reasonCode),
                        note == null ? null : new XElement(Components + "Note", note))))));

    public static FinaAck Ack(XDocument answer)
    {
        var ack = answer.Descendants(Components + "MessageAck").FirstOrDefault();
        var code = int.TryParse((string?)ack?.Element(Components + "AckStatusCode"), out var parsed) ? parsed : 0;
        return new FinaAck((string?)ack?.Element(Components + "AckStatus") ?? "SYSTEM_ERROR", code, (string?)ack?.Element(Components + "AckStatusText"));
    }

    /// <summary>The answer to a send: FINA's InvoiceID when the invoice was taken, or its error codes and text.</summary>
    public static (string? InvoiceId, string? ErrorCode, string? ErrorMessage) SendResult(XDocument answer)
    {
        var correct = answer.Descendants().FirstOrDefault(e => e.Name.LocalName == "CorrectB2BOutgoingInvoice");
        if (correct != null)
            return (Child(correct, "InvoiceID"), null, null);
        var incorrect = answer.Descendants().FirstOrDefault(e => e.Name.LocalName == "IncorrectB2BOutgoingInvoice");
        return incorrect == null ? (null, null, null) : (null, Child(incorrect, "ErrorCode"), Child(incorrect, "ErrorMessage"));
    }

    /// <summary>The latest status FINA holds for an outgoing invoice, with its note, such as the buyer's reason for rejecting it.</summary>
    public static (string? Status, string? Note, string? InvoiceId) StatusResult(XDocument answer)
    {
        var statuses = answer.Descendants(Components + "DocumentStatus").ToList();
        var latest = statuses.OrderBy(s => (DateTime?)s.Element(Components + "StatusTimestamp") ?? DateTime.MinValue).LastOrDefault();
        var id = answer.Descendants().FirstOrDefault(e => e.Name.LocalName == "InvoiceID")?.Value;
        return ((string?)latest?.Element(Components + "StatusCode"), (string?)latest?.Element(Components + "Note"), id);
    }

    public static List<FinaIncoming> ListResult(XDocument answer) => answer.Descendants()
        .Where(e => e.Name.LocalName == "B2BIncomingInvoice")
        .Select(e => new FinaIncoming(
            long.TryParse(Child(e, "InvoiceID"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0,
            Child(e, "SupplierID") ?? string.Empty,
            Child(e, "SupplierRegistrationName") ?? string.Empty,
            Child(e, "SupplierInvoiceID") ?? string.Empty,
            DateOnly.TryParse(Child(e, "InvoiceIssueDate"), CultureInfo.InvariantCulture, out var date) ? date : null,
            decimal.TryParse(Child(e, "InvoicePayableAmount"), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0,
            Child(e, "DocumentCurrencyCode"),
            e.Descendants(Components + "StatusCode").FirstOrDefault()?.Value ?? "RECEIVED"))
        .Where(i => i.InvoiceId > 0)
        .ToList();

    /// <summary>The UBL file of one incoming invoice, decoded from its envelope.</summary>
    public static byte[]? Document(XDocument answer)
    {
        var envelope = answer.Descendants().FirstOrDefault(e => e.Name.LocalName is "InvoiceEnvelope" or "CreditNoteEnvelope");
        return envelope == null ? null : Convert.FromBase64String(envelope.Value.Trim());
    }

    public static string? Error(XDocument answer)
    {
        var error = answer.Descendants(Components + "Error").FirstOrDefault();
        return error == null ? null : $"{(string?)error.Element(Components + "ErrorCode")} {(string?)error.Element(Components + "ErrorMessage")}".Trim();
    }

    private static string? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim();
}
