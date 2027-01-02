using System.Globalization;
using System.Xml.Linq;
using ArgoBooks.Core.EInvoicing.Settings;

namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>Why a CAF file couldn't be loaded.</summary>
public enum ChileCafProblem
{
    None,
    NotACaf,
    OtherRut,
    NotIssued,
    AlreadyLoaded
}

/// <summary>Reads the CAF XML the SII gives when the business asks for folios, and adds it to the settings and credentials.</summary>
public static class ChileCafFile
{
    /// <summary>Reads the DTE type, the folio range and the authorisation day from the CAF's DA block.</summary>
    public static (ChileCaf? Caf, string? Rut) Read(string fileName, byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content);
            var da = XDocument.Load(stream).Descendants("CAF").FirstOrDefault()?.Element("DA");
            if (da == null
                || !int.TryParse(da.Element("TD")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var type)
                || !int.TryParse(da.Element("RNG")?.Element("D")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var from)
                || !int.TryParse(da.Element("RNG")?.Element("H")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var to)
                || !DateTime.TryParseExact(da.Element("FA")?.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var authorised)
                || to < from)
                return (null, null);
            return (new ChileCaf
            {
                Type = type,
                From = from,
                To = to,
                AuthorisedOn = authorised,
                FileName = fileName,
                NextFolio = from
            }, da.Element("RE")?.Value);
        }
        catch (System.Xml.XmlException)
        {
            return (null, null);
        }
    }

    /// <summary>Adds the file's folios to the settings and its XML to the encrypted credentials, unless the file is another RUT's, a type Argo doesn't issue or a range already loaded.</summary>
    public static ChileCafProblem Add(ChileEInvoiceSettings settings, EInvoiceCredentials credentials, string? companyRut, string fileName, byte[] content)
    {
        var (caf, rut) = Read(fileName, content);
        if (caf == null)
            return ChileCafProblem.NotACaf;
        if (!string.IsNullOrWhiteSpace(companyRut) && ChileRut.Format(rut) != ChileRut.Format(companyRut))
            return ChileCafProblem.OtherRut;
        if (!DteTypes.Issued.Contains(caf.Type))
            return ChileCafProblem.NotIssued;
        if (settings.Cafs.Any(c => c.Type == caf.Type && c.From <= caf.To && caf.From <= c.To))
            return ChileCafProblem.AlreadyLoaded;
        settings.Cafs.Add(caf);
        (credentials.ChileCafs ??= [])[caf.Key] = content;
        return ChileCafProblem.None;
    }
}
