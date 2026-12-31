using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace ArgoBooks.Tests.EInvoicing;

/// <summary>The official UBL 2.1 and UN/CEFACT CII D16B schemas, for checking that a file is well formed for its syntax.</summary>
internal static class EInvoiceSchemas
{
    private static readonly Lazy<XmlSchemaSet> UblSet = new(() => Load("Ubl21"));
    private static readonly Lazy<XmlSchemaSet> CiiSet = new(() => Load("CiiD16B"));
    private static readonly Lock Gate = new();

    public const string CiiNamespace = "urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100";

    /// <summary>The schema errors in a UBL Invoice or CreditNote.</summary>
    public static List<string> Ubl(byte[] xml) => Validate(xml, UblSet.Value);

    /// <summary>The schema errors in a CII CrossIndustryInvoice.</summary>
    public static List<string> Cii(byte[] xml) => Validate(xml, CiiSet.Value);

    /// <summary>The schema errors in a UBL or CII file, picked by its root element.</summary>
    public static List<string> Either(byte[] xml) =>
        IsCii(xml) ? Cii(xml) : Ubl(xml);

    public static bool IsCii(byte[] xml) => XDocument.Load(new MemoryStream(xml)).Root!.Name.NamespaceName == CiiNamespace;

    private static List<string> Validate(byte[] xml, XmlSchemaSet schemas)
    {
        var errors = new List<string>();
        var document = XDocument.Load(new MemoryStream(xml), LoadOptions.SetLineInfo);
        // A schema set is safe for one validation at a time, and test classes run side by side.
        lock (Gate)
            document.Validate(schemas, (sender, e) =>
            {
                if (e.Severity == XmlSeverityType.Error)
                    errors.Add(sender is IXmlLineInfo line && line.HasLineInfo() ? $"line {line.LineNumber}: {e.Message}" : e.Message);
            });
        return errors;
    }

    // Every file is added from disk, so no import is ever fetched from the network.
    private static XmlSchemaSet Load(string folder)
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        var files = Directory.EnumerateFiles(EInvoiceTestData.Fixture("Schemas", folder), "*.xsd", SearchOption.AllDirectories)
            .OrderBy(f => f.Contains("maindoc", StringComparison.Ordinal))
            .ThenBy(f => f, StringComparer.Ordinal);
        foreach (var file in files)
        {
            using var reader = XmlReader.Create(file, new XmlReaderSettings { DtdProcessing = DtdProcessing.Parse, XmlResolver = null });
            set.Add(null, reader);
        }
        set.Compile();
        return set;
    }
}
