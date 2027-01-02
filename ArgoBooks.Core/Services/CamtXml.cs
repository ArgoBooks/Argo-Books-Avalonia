using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ArgoBooks.Core.Services;

/// <summary>Reading ISO 20022 camt.053 statements, whichever version and namespace the bank writes, by each element's local name.</summary>
internal static partial class CamtXml
{
    /// <summary>Every XML document in the text under one element, or null when the text is not a camt.053 statement or not XML.</summary>
    internal static XElement? ParseStatements(string text)
    {
        if (!text.Contains("BkToCstmrStmt", StringComparison.Ordinal)) return null;

        // ČSOB's merged download puts several XML documents one after another in a single file, so they are read as one.
        var body = XmlDeclaration().Replace(text.Replace("\uFEFF", ""), "");
        try
        {
            return XElement.Parse("<Statements>" + body + "</Statements>", LoadOptions.None);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    internal static DateTime? Date(XElement? element)
    {
        var text = Value(element, "Dt") ?? Value(element, "DtTm");
        return text is { Length: >= 10 } && DateTime.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    internal static XElement? Child(XElement? parent, string name) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    internal static IEnumerable<XElement> Children(XElement? parent, string name) =>
        parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    internal static IEnumerable<XElement> Descendants(XElement? parent, string name) =>
        parent?.Descendants().Where(e => e.Name.LocalName == name) ?? [];

    /// <summary>The trimmed text at the end of a path of child elements, or null when the path or its text is missing.</summary>
    internal static string? Value(XElement? parent, params string[] path)
    {
        var element = parent;
        foreach (var name in path)
            element = Child(element, name);
        var value = element?.Value.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    [GeneratedRegex(@"<\?xml[^>]*\?>")]
    private static partial Regex XmlDeclaration();
}
