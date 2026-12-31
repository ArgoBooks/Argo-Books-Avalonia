using System.IO.Compression;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Issuing;
using ArgoBooks.Core.EInvoicing.Records;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Invoices;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Core.EInvoicing.Nav;

/// <summary>One issued invoice or corrective document, in the order of its series.</summary>
public sealed record NavIssuedDocument(string Number, DateOnly IssueDate, string InvoiceId, CorrectionNote? Note, SeriesNumber? Series);

/// <summary>One file of the audit export: a document's invoiceData.</summary>
public sealed record NavAuditFile(string Number, DateOnly IssueDate, string FileName, byte[] Content);

/// <summary>The export decree 23/2014 NGM § 11/A asks for: every invoice in a date or number range, in NAV's invoiceData structure.</summary>
public static class NavAuditExport
{
    /// <summary>Every issued invoice and corrective document, in issue order.</summary>
    public static IReadOnlyList<NavIssuedDocument> Issued(CompanyData data)
    {
        var invoices = data.Invoices.Where(i => i.Status != InvoiceStatus.Draft && !string.IsNullOrWhiteSpace(i.InvoiceNumber))
            .Select(i => new NavIssuedDocument(i.InvoiceNumber.Trim(), DateOnly.FromDateTime(i.IssueDate), i.Id, null, i.Series));
        var notes = CorrectionNotes.All(data).Where(n => n.Status != CorrectionNoteStatus.Draft && !string.IsNullOrWhiteSpace(n.Number))
            .Select(n => new NavIssuedDocument(n.Number.Trim(), DateOnly.FromDateTime(n.Date), n.InvoiceId, n, n.Series));
        return [.. invoices.Concat(notes).OrderBy(d => d.IssueDate).ThenBy(d => d.Number, NumberOrder.Instance)];
    }

    public static IReadOnlyList<NavAuditFile> ByDate(CompanyData data, DateOnly from, DateOnly to) =>
        [.. Issued(data).Where(d => d.IssueDate >= from && d.IssueDate <= to).Select(d => File(data, d))];

    /// <summary>The documents numbered from <paramref name="first"/> to <paramref name="last"/> within one series.</summary>
    public static IReadOnlyList<NavAuditFile> ByNumber(CompanyData data, string first, string last)
    {
        var (from, to) = (first.Trim(), last.Trim());
        return [.. Issued(data)
            .Where(d => NumberOrder.SameSeries(d.Number, from) && NumberOrder.Instance.Compare(d.Number, from) >= 0 && NumberOrder.Instance.Compare(d.Number, to) <= 0)
            .Select(d => File(data, d))];
    }

    /// <summary>The export as one ZIP file holding each document's XML.</summary>
    public static byte[] Zip(IReadOnlyList<NavAuditFile> files)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                var name = file.FileName;
                for (var copy = 2; !names.Add(name); copy++)
                    name = $"{Path.GetFileNameWithoutExtension(file.FileName)}_{copy}.xml";
                using var entry = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                entry.Write(file.Content);
            }
        }
        return stream.ToArray();
    }

    /// <summary>The file NAV received when there is one, otherwise the document written now from its saved data.</summary>
    private static NavAuditFile File(CompanyData data, NavIssuedDocument document)
    {
        var invoice = data.Invoices.First(i => i.Id == document.InvoiceId);
        var record = document.Note == null ? invoice.EInvoice : document.Note.EInvoice;
        var content = record is { Format: EInvoiceFormat.NavInvoiceData, File: { } sent }
            ? sent
            : NavInvoiceDataWriter.Write(data, EInvoiceIssuer.DocumentFor(data, EInvoiceCountry.Hungary, invoice, document.Note));
        return new NavAuditFile(document.Number, document.IssueDate, HungaryModule.FileName(document.Number), content);
    }
}

/// <summary>Orders invoice numbers by their prefix and then by their running number, so INV-9 comes before INV-10.</summary>
public sealed partial class NumberOrder : IComparer<string>
{
    public static readonly NumberOrder Instance = new();

    public int Compare(string? x, string? y)
    {
        var (px, nx) = Split(x ?? string.Empty);
        var (py, ny) = Split(y ?? string.Empty);
        var byPrefix = string.CompareOrdinal(px, py);
        return byPrefix != 0 ? byPrefix : nx != ny ? nx.CompareTo(ny) : string.CompareOrdinal(x, y);
    }

    public static bool SameSeries(string a, string b) => Split(a).Prefix == Split(b).Prefix;

    /// <summary>The text before the last run of digits, and that run's value.</summary>
    public static (string Prefix, long Number) Split(string number)
    {
        var match = TrailingDigits().Match(number);
        return match.Success && long.TryParse(match.Groups[2].Value, out var value) ? (match.Groups[1].Value, value) : (number, -1);
    }

    [GeneratedRegex(@"^(.*?)(\d{1,18})(\D*)$")]
    private static partial Regex TrailingDigits();
}
