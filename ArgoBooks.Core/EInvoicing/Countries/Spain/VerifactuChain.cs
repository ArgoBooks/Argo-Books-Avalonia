using System.Xml.Linq;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Outbox;
using ArgoBooks.Core.Models.Invoices;

namespace ArgoBooks.Core.EInvoicing.Spanish;

/// <summary>A VERI*FACTU record with the customer of the document it is for.</summary>
public sealed record VerifactuEntry(VerifactuLink Link, string CustomerId, bool IsCorrection)
{
    public string Number => Link.Number;
    public DateTime IssueDate => Link.IssueDate;
    public decimal Total => Link.ImporteTotal;
    public bool IsCancellation => Link.Kind == VerifactuLinkKind.Anulacion;
}

/// <summary>The company's chain of VERI*FACTU records: each one carries the fingerprint of the one before it, in the order they were made.</summary>
public static class VerifactuChain
{
    /// <summary>Every record the company made, oldest first.</summary>
    public static IReadOnlyList<VerifactuLink> Links(CompanyData data) => data.Verifactu ?? [];

    /// <summary>Every record with the customer of its document, oldest first.</summary>
    public static IEnumerable<VerifactuEntry> Records(CompanyData data)
    {
        foreach (var link in Links(data))
        {
            if (link.DocumentKind == EInvoiceDocumentKind.CorrectionNote)
            {
                var note = data.CorrectionNotes?.FirstOrDefault(n => n.Id == link.DocumentId);
                yield return new VerifactuEntry(link, note?.CustomerId ?? string.Empty, true);
            }
            else
            {
                yield return new VerifactuEntry(link, data.GetInvoice(link.DocumentId)?.CustomerId ?? string.Empty, false);
            }
        }
    }

    /// <summary>The last record made, which the next one chains to, or null before the first.</summary>
    public static VerifactuLink? Last(CompanyData data) => Links(data).LastOrDefault();

    /// <summary>The fingerprint the next record chains to, or null for the company's first record.</summary>
    public static string? LastHuella(CompanyData data) => Last(data)?.Huella;

    /// <summary>The record before the next one, as Encadenamiento quotes it, or null for the company's first record.</summary>
    public static (VerifactuInvoiceId Id, string Huella)? Previous(CompanyData data) =>
        Last(data) is { } last ? (new VerifactuInvoiceId(last.Nif, last.Number, last.IssueDate), last.Huella) : null;

    /// <summary>The record with this fingerprint.</summary>
    public static VerifactuLink? Find(CompanyData data, string? huella) =>
        huella == null ? null : Links(data).LastOrDefault(l => l.Huella == huella);

    /// <summary>The records made for one document, oldest first.</summary>
    public static IEnumerable<VerifactuLink> For(CompanyData data, EInvoiceDocumentKind kind, string documentId) =>
        Links(data).Where(l => l.DocumentKind == kind && l.DocumentId == documentId);

    /// <summary>Adds a record to the end of the chain.</summary>
    public static void Append(CompanyData data, VerifactuLink link)
    {
        (data.Verifactu ??= []).Add(link);
        if (data.Settings.EInvoicing?.Spain is { } settings)
            settings.LastHuella = link.Huella;
    }

    /// <summary>Takes the last record off the chain while the AEAT has not seen it, as undoing the action that made it does.</summary>
    public static bool TakeBack(CompanyData data, VerifactuLink link)
    {
        if (data.Verifactu is not { Count: > 0 } links || links[^1] != link || link.SentAt != null)
            return false;
        links.RemoveAt(links.Count - 1);
        if (links.Count == 0)
            data.Verifactu = null;
        if (data.Settings.EInvoicing?.Spain is { } settings)
            settings.LastHuella = LastHuella(data);
        return true;
    }

    /// <summary>True when every record's fingerprint is the one its own fields give, its XML carries that fingerprint, and each quotes the record before it.</summary>
    public static bool IsUnbroken(CompanyData data) => FirstBreak(data) == null;

    /// <summary>The first record that doesn't match its fingerprint or the record before it, or null when the chain is whole.</summary>
    public static VerifactuLink? FirstBreak(CompanyData data)
    {
        VerifactuLink? before = null;
        foreach (var link in Links(data))
        {
            if (link.PreviousHuella != before?.Huella || link.Huella != Recompute(link, before?.Huella) || !XmlCarries(link))
                return link;
            before = link;
        }
        return null;
    }

    /// <summary>The records that wait to go to the AEAT, oldest first.</summary>
    public static IEnumerable<VerifactuLink> Waiting(CompanyData data) => Links(data).Where(l => l.Status == VerifactuLinkStatus.Waiting);

    private static string Recompute(VerifactuLink link, string? previous) => link.Kind == VerifactuLinkKind.Anulacion
        ? Verifactu.AnulacionHuella(link.Nif, link.Number, link.IssueDate, previous, link.RecordTime)
        : Verifactu.AltaHuella(link.Nif, link.Number, link.IssueDate, link.InvoiceType ?? "F1", link.CuotaTotal, link.ImporteTotal, previous, link.RecordTime);

    private static bool XmlCarries(VerifactuLink link)
    {
        try
        {
            var record = XElement.Parse(link.Xml);
            var own = record.Elements(VerifactuXml.Sf + "Huella").FirstOrDefault()?.Value;
            var chained = record.Element(VerifactuXml.Sf + "Encadenamiento")?.Element(VerifactuXml.Sf + "RegistroAnterior")?.Element(VerifactuXml.Sf + "Huella")?.Value;
            return own == link.Huella && chained == link.PreviousHuella;
        }
        catch (System.Xml.XmlException)
        {
            return false;
        }
    }

    /// <summary>The credit or debit note a correction record is for.</summary>
    internal static CorrectionNote? NoteOf(CompanyData data, VerifactuLink link) =>
        link.DocumentKind == EInvoiceDocumentKind.CorrectionNote ? data.CorrectionNotes?.FirstOrDefault(n => n.Id == link.DocumentId) : null;
}
