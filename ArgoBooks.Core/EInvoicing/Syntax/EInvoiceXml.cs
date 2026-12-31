using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace ArgoBooks.Core.EInvoicing.Syntax;

/// <summary>How the UBL and CII writers and readers turn numbers and dates into text and back, the same on every machine.</summary>
public static class EInvoiceXml
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>An amount with exactly two decimals, as EN 16931 allows.</summary>
    public static string Amount(decimal value) => Clean(Math.Round(value, 2, MidpointRounding.AwayFromZero)).ToString("0.00", Invariant);

    /// <summary>A unit price, which may carry more than two decimals.</summary>
    public static string Price(decimal value) => Clean(Math.Round(value, 6, MidpointRounding.AwayFromZero)).ToString("0.00####", Invariant);

    public static string Quantity(decimal value) => Clean(Math.Round(value, 6, MidpointRounding.AwayFromZero)).ToString("0.######", Invariant);

    public static string Percent(decimal value) => Clean(Math.Round(value, 4, MidpointRounding.AwayFromZero)).ToString("0.####", Invariant);

    public static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", Invariant);

    /// <summary>The CII date format 102, yyyyMMdd.</summary>
    public static string Date102(DateOnly date) => date.ToString("yyyyMMdd", Invariant);

    public static string Time(TimeOnly time) => time.ToString("HH:mm:ss", Invariant);

    public static decimal? ParseDecimal(string? text) =>
        decimal.TryParse(text?.Trim(), NumberStyles.Number | NumberStyles.AllowExponent, Invariant, out var value) ? value : null;

    public static DateOnly? ParseDate(string? text)
    {
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return null;
        foreach (var format in new[] { "yyyy-MM-dd", "yyyyMMdd" })
        {
            if (DateOnly.TryParseExact(text.Length > 10 ? text[..10] : text, format, Invariant, DateTimeStyles.None, out var date))
                return date;
        }

        return null;
    }

    public static TimeOnly? ParseTime(string? text) =>
        TimeOnly.TryParse(text?.Trim(), Invariant, DateTimeStyles.None, out var time) ? time : null;

    /// <summary>Saves the document as UTF-8 without a byte order mark, indented by two spaces with Unix line ends, so the same document always gives the same bytes.</summary>
    public static byte[] Save(XDocument document)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            IndentChars = "  ",
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace
        };
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, settings))
            document.Save(writer);
        return stream.ToArray();
    }

    /// <summary>Loads XML without resolving any outside entity, since supplier files are untrusted.</summary>
    public static XDocument Load(byte[] content)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
        using var stream = new MemoryStream(content);
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.None);
    }

    /// <summary>The root element's name, or null when the bytes are not XML.</summary>
    public static XName? RootName(byte[] content)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };
            using var stream = new MemoryStream(content);
            using var reader = XmlReader.Create(stream, settings);
            return reader.MoveToContent() == XmlNodeType.Element ? XName.Get(reader.LocalName, reader.NamespaceURI) : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>An element holding the text, or null when there is no text, so empty elements are never written.</summary>
    internal static XElement? Text(XName name, string? value, params object?[] attributes)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return new XElement(name, attributes.Where(a => a != null), value.Trim());
    }

    /// <summary>An element with its children, or null when every child is missing.</summary>
    internal static XElement? Group(XName name, params object?[] children)
    {
        var present = Flatten(children).ToList();
        return present.OfType<XElement>().Any() ? new XElement(name, present) : null;
    }

    private static IEnumerable<object> Flatten(IEnumerable<object?> items)
    {
        foreach (var item in items)
        {
            if (item is IEnumerable<object?> many)
            {
                foreach (var inner in Flatten(many))
                    yield return inner;
            }
            else if (item != null)
            {
                yield return item;
            }
        }
    }

    internal static XAttribute? Attribute(XName name, string? value) => string.IsNullOrWhiteSpace(value) ? null : new XAttribute(name, value.Trim());

    /// <summary>A contact read from a file, or null when the file's contact element is empty.</summary>
    internal static Model.EInvoiceContact? Contact(string? name, string? phone, string? email) =>
        name == null && phone == null && email == null ? null : new Model.EInvoiceContact { Name = name, Phone = phone, Email = email };

    internal static string? Value(this XElement? element) => element == null ? null : string.IsNullOrWhiteSpace(element.Value) ? null : element.Value.Trim();

    internal static string? AttributeValue(this XElement? element, string name) =>
        element?.Attribute(name)?.Value is { } value && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static decimal Clean(decimal value) => value == 0m ? 0m : value;
}
