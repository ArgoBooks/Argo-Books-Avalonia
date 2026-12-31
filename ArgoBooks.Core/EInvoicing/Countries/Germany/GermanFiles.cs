using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.EInvoicing.Model;
using ArgoBooks.Core.EInvoicing.Records;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>Names German e-invoice files and saves them to the company's e-invoice folder.</summary>
public static partial class GermanFiles
{
    /// <summary>The name the XML inside a ZUGFeRD or Factur-X PDF carries (Factur-X 1.10, BR-HYBRID-13).</summary>
    public const string FacturXName = "factur-x.xml";

    // The history lines are constants because the details window translates them when it shows them.
    public const string SavedText = "Saved to the e-invoice folder";
    public const string NotSavedText = "Made, but couldn't be saved to the e-invoice folder. Save it again from the invoice.";

    /// <summary>The default folder: Documents\Argo Books\E-Rechnungen.</summary>
    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Argo Books", "E-Rechnungen");

    /// <summary>The folder the company's e-invoices are saved to.</summary>
    public static string FolderFor(CompanyData data) =>
        data.Settings.EInvoicing?.Germany?.SaveFolder is { Length: > 0 } chosen && !string.IsNullOrWhiteSpace(chosen) ? chosen.Trim() : DefaultFolder;

    /// <summary>The full path a record's file is saved under, or null when it has no file.</summary>
    public static string? PathOf(CompanyData data, EInvoiceRecord record) =>
        string.IsNullOrWhiteSpace(record.FileName) ? null : Path.Combine(FolderFor(data), record.FileName);

    /// <summary>"Seller - number - buyer" with the legal form left off, as German invoice files are usually named.</summary>
    public static string FileName(EInvoiceDocument document, string extension)
    {
        var parts = new[] { ShortName(document.Seller.Name), document.Number.Trim(), ShortName(document.Buyer.Name) }
            .Where(p => p.Length > 0);
        var name = Clean(string.Join(" - ", parts));
        return (name.Length == 0 ? "E-Rechnung" : name) + extension;
    }

    /// <summary>A company name without its legal form, such as "Müller Maschinenbau" for "Müller Maschinenbau GmbH".</summary>
    public static string ShortName(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        var shorter = LegalForm().Replace(value, string.Empty).Trim().TrimEnd(',', '&').Trim();
        return shorter.Length == 0 ? value : shorter;
    }

    /// <summary>Writes the record's file to the folder, removing the file an earlier format of the same invoice left; false when it couldn't be written.</summary>
    public static bool Save(CompanyData data, EInvoiceRecord record, string? replacing = null)
    {
        if (record.File == null || PathOf(data, record) is not { } path)
            return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, record.File);
            if (!string.IsNullOrWhiteSpace(replacing) && !string.Equals(replacing, record.FileName, StringComparison.OrdinalIgnoreCase))
            {
                var old = Path.Combine(FolderFor(data), replacing);
                if (File.Exists(old))
                    File.Delete(old);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }

    private static string Clean(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var cleaned = new string(value.Select(c => invalid.Contains(c) || char.IsControl(c) ? '-' : c).ToArray()).Trim(' ', '.');
        return cleaned.Length > 150 ? cleaned[..150].Trim() : cleaned;
    }

    [GeneratedRegex(@"[\s,]+(GmbH\s*&\s*Co\.?\s*KG(aA)?|UG\s*\(haftungsbeschränkt\)|gGmbH|GmbH|mbH|AG|KGaA|KG|OHG|GbR|PartG(\s*mbB)?|e\.\s*K\.|e\.\s*Kfr\.|e\.\s*Kfm\.|e\.\s*V\.|SE|UG|Ltd\.?|Inc\.?)\.?$", RegexOptions.IgnoreCase)]
    private static partial Regex LegalForm();
}
