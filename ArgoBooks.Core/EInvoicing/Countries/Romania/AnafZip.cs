using System.IO.Compression;
using System.Xml;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Routes;
using ArgoBooks.Core.EInvoicing.Syntax;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>Reads the ZIPs ANAF gives back: the invoice and ANAF's signature (semnatura_), or the file of errors for a rejected upload.</summary>
public static class AnafZip
{
    // ANAF takes files of up to 10 MB, so anything far larger in one of its ZIPs is not one of its answers.
    private const long MaxEntry = 32L * 1024 * 1024;
    private const int MaxEntries = 20;

    public static bool IsZip(byte[] content) => content.Length > 4 && content[0] == (byte)'P' && content[1] == (byte)'K' && content[2] == 3 && content[3] == 4;

    /// <summary>The XML files in the ZIP, or none when it isn't a ZIP Argo can open.</summary>
    public static IReadOnlyList<(string Name, byte[] Content)> Files(byte[] zip)
    {
        if (!IsZip(zip))
            return [];
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            var files = new List<(string, byte[])>();
            foreach (var entry in archive.Entries.Take(MaxEntries))
            {
                if (!entry.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || entry.Length > MaxEntry)
                    continue;
                using var stream = entry.Open();
                using var copy = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (copy.Length + read > MaxEntry)
                        return [];
                    copy.Write(buffer, 0, read);
                }
                files.Add((entry.Name, copy.ToArray()));
            }
            return files;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return [];
        }
    }

    /// <summary>The invoice or credit note in the ZIP, as it was uploaded, or null when it holds none.</summary>
    public static (string Name, byte[] Content)? Invoice(byte[] zip)
    {
        foreach (var file in Files(zip))
        {
            if (file.Name.StartsWith("semnatura", StringComparison.OrdinalIgnoreCase))
                continue;
            var root = SafeRoot(file.Content);
            if (root == Ubl.Invoice + "Invoice" || root == Ubl.CreditNote + "CreditNote" || root == Cii.Rsm + "CrossIndustryInvoice")
                return file;
        }
        return null;
    }

    /// <summary>The errorMessage of every error in the ZIP's error file (mesajEroriFactuta), or none when the ZIP holds an invoice.</summary>
    public static IReadOnlyList<string> Errors(byte[] zip)
    {
        foreach (var file in Files(zip))
        {
            if (file.Name.StartsWith("semnatura", StringComparison.OrdinalIgnoreCase) || SafeRoot(file.Content) is not { LocalName: "header" } root
                || !root.NamespaceName.Contains("mesajErori", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                return EInvoiceXml.Load(file.Content).Root!.Elements().Where(e => e.Name.LocalName is "Error" or "Errors")
                    .Select(e => ((string?)e.Attribute("errorMessage"))?.Trim()).OfType<string>().Where(m => m.Length > 0).ToList();
            }
            catch (XmlException)
            {
                return [];
            }
        }
        return [];
    }

    /// <summary>Whether the ZIP is ANAF's answer for this upload index: its files are named after the index.</summary>
    public static bool IsFor(byte[] zip, string uploadIndex) =>
        Files(zip).Any(f => Path.GetFileNameWithoutExtension(f.Name).EndsWith(uploadIndex, StringComparison.Ordinal));

    private static System.Xml.Linq.XName? SafeRoot(byte[] content) => EInvoiceXml.RootName(content);
}

/// <summary>Reads the invoice inside one of ANAF's signed ZIPs, as the incoming window and SPV downloads hand them over.</summary>
public sealed class AnafZipReader : IEInvoiceReader
{
    public EInvoiceSourceFormat Format => EInvoiceSourceFormat.Ubl;

    public bool CanRead(byte[] content, string? fileName) => AnafZip.IsZip(content) && AnafZip.Invoice(content) != null;

    public EInvoiceDocument Read(byte[] content)
    {
        var inner = AnafZip.Invoice(content) ?? throw new FormatException("The ZIP holds no invoice.");
        IEInvoiceReader reader = EInvoiceXml.RootName(inner.Content) == Cii.Rsm + "CrossIndustryInvoice" ? new CiiReader() : new UblReader();
        return reader.Read(inner.Content);
    }
}
