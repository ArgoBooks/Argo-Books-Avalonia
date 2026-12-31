using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.EInvoicing.German;

/// <summary>A file embedded in a PDF, as a ZUGFeRD or Factur-X invoice carries its XML.</summary>
public sealed class PdfEmbeddedFile
{
    public string Name { get; init; } = string.Empty;

    /// <summary>The /AFRelationship of the file specification, such as Alternative or Data, or null when it has none.</summary>
    public string? Relationship { get; init; }

    /// <summary>The MIME type the embedded stream declares, such as text/xml.</summary>
    public string? MediaType { get; init; }

    /// <summary>True when the document catalog's /AF array lists the file, so it belongs to the whole document.</summary>
    public bool IsDocumentLevel { get; init; }

    public byte[] Content { get; init; } = [];
}

/// <summary>
/// Reads the embedded files and XMP metadata of a PDF: enough of the file structure to take the XML out of a
/// ZUGFeRD or Factur-X invoice, including objects packed in object streams. It doesn't open encrypted files.
/// </summary>
public static partial class PdfEmbeddedFiles
{
    /// <summary>True when the bytes start like a PDF file.</summary>
    public static bool IsPdf(byte[]? content)
    {
        if (content == null || content.Length < 8)
            return false;
        var head = Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 1024));
        return head.Contains("%PDF-", StringComparison.Ordinal);
    }

    /// <summary>Every embedded file in the PDF, those the catalog's /AF lists first; empty for a PDF with none or one Argo can't read.</summary>
    public static IReadOnlyList<PdfEmbeddedFile> Read(byte[] content)
    {
        if (!IsPdf(content))
            return [];
        try
        {
            var pdf = new PdfObjects(content);
            if (pdf.IsEncrypted)
                return [];
            var documentLevel = pdf.Catalog?.Get("AF") is List<object?> af
                ? af.OfType<PdfRef>().Select(r => r.Number).ToHashSet()
                : [];

            var files = new List<PdfEmbeddedFile>();
            foreach (var (number, value) in pdf.All)
            {
                if (value is not PdfDict spec || spec.Name("Type") is not ("Filespec" or null) || spec.Get("EF") is not PdfDict ef)
                    continue;
                if ((pdf.Resolve(ef.Get("UF")) ?? pdf.Resolve(ef.Get("F"))) is not PdfStream stream)
                    continue;
                files.Add(new PdfEmbeddedFile
                {
                    Name = PdfObjects.Text(spec.Get("UF")) ?? PdfObjects.Text(spec.Get("F")) ?? string.Empty,
                    Relationship = spec.Name("AFRelationship"),
                    MediaType = stream.Dict.Name("Subtype"),
                    IsDocumentLevel = documentLevel.Contains(number),
                    Content = stream.Decoded() ?? []
                });
            }
            return [.. files.OrderByDescending(f => f.IsDocumentLevel)];
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return [];
        }
    }

    /// <summary>The XMP metadata packet the catalog points to, or null when there is none.</summary>
    public static string? Metadata(byte[] content)
    {
        if (!IsPdf(content))
            return null;
        try
        {
            var pdf = new PdfObjects(content);
            return pdf.Resolve(pdf.Catalog?.Get("Metadata")) is PdfStream { } stream && stream.Decoded() is { } bytes
                ? Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')
                : null;
        }
        catch (Exception e) when (e is FormatException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The PDF version in the file header, such as "1.7".</summary>
    public static string? Version(byte[] content) =>
        IsPdf(content) && HeaderVersion().Match(Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 1024))) is { Success: true } m
            ? m.Groups[1].Value
            : null;

    [GeneratedRegex(@"%PDF-(\d\.\d)")]
    private static partial Regex HeaderVersion();
}

internal sealed record PdfRef(int Number, int Generation);

internal sealed record PdfName(string Value);

internal sealed class PdfDict : Dictionary<string, object?>
{
    public object? Get(string key) => TryGetValue(key, out var value) ? value : null;

    public string? Name(string key) => Get(key) is PdfName name ? name.Value : null;
}

internal sealed class PdfStream(PdfDict dict, byte[] raw)
{
    public PdfDict Dict { get; } = dict;

    /// <summary>The stream's bytes with its filter undone, or null for a filter Argo doesn't read.</summary>
    public byte[]? Decoded()
    {
        var filters = Dict.Get("Filter") switch
        {
            PdfName one => [one.Value],
            List<object?> many => many.OfType<PdfName>().Select(n => n.Value).ToList(),
            _ => new List<string>()
        };
        var bytes = raw;
        foreach (var filter in filters)
        {
            if (filter is not ("FlateDecode" or "Fl"))
                return null;
            using var input = new MemoryStream(bytes);
            using var zlib = new ZLibStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            zlib.CopyTo(output);
            bytes = output.ToArray();
        }
        return bytes;
    }
}

/// <summary>Every indirect object of a PDF, read in file order so a later revision's copy of an object replaces the earlier one.</summary>
internal sealed partial class PdfObjects
{
    private readonly Dictionary<int, object?> _objects = [];

    public PdfObjects(byte[] content)
    {
        var text = Encoding.Latin1.GetString(content);
        var position = 0;
        var streams = new List<PdfStream>();
        while (ObjectStart().Match(text, position) is { Success: true } match)
        {
            var parser = new PdfParser(content, match.Index + match.Length);
            object? value;
            try
            {
                value = parser.ParseValue();
            }
            catch (FormatException)
            {
                position = match.Index + match.Length;
                continue;
            }

            var after = parser.Position;
            if (value is PdfDict dict && parser.SkipToStream() is { } dataStart)
            {
                var length = dict.Get("Length") is long direct ? (int)direct : -1;
                var end = length >= 0 && dataStart + length <= content.Length && IsEndStream(text, dataStart + length)
                    ? dataStart + length
                    : text.IndexOf("endstream", dataStart, StringComparison.Ordinal);
                if (end < 0)
                    break;
                var raw = content.AsSpan(dataStart, TrimEol(content, dataStart, end) - dataStart).ToArray();
                var stream = new PdfStream(dict, raw);
                value = stream;
                if (dict.Name("Type") == "ObjStm")
                    streams.Add(stream);
                after = end + "endstream".Length;
            }

            _objects[int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)] = value;
            position = after;
        }

        foreach (var stream in streams)
            ReadObjectStream(stream);

        if (TrailerRoot().Matches(text) is { Count: > 0 } roots)
            Catalog = Resolve(new PdfRef(int.Parse(roots[^1].Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 0)) as PdfDict;
        Catalog ??= _objects.Values.OfType<PdfDict>().LastOrDefault(d => d.Name("Type") == "Catalog");
        IsEncrypted = EncryptKey().IsMatch(text);
    }

    public PdfDict? Catalog { get; }

    public bool IsEncrypted { get; }

    public IEnumerable<(int Number, object? Value)> All => _objects.Select(o => (o.Key, o.Value));

    public object? Resolve(object? value)
    {
        for (var depth = 0; value is PdfRef reference && depth < 16; depth++)
            value = _objects.GetValueOrDefault(reference.Number);
        return value;
    }

    /// <summary>A PDF text string as text: a literal or hex string, in PDFDocEncoding or UTF-16 with its byte order mark.</summary>
    public static string? Text(object? value)
    {
        if (value is not byte[] bytes)
            return null;
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        return Encoding.Latin1.GetString(bytes);
    }

    private void ReadObjectStream(PdfStream stream)
    {
        if (stream.Decoded() is not { } data || stream.Dict.Get("N") is not long count || stream.Dict.Get("First") is not long first)
            return;
        var header = new PdfParser(data, 0);
        var entries = new List<(int Number, int Offset)>();
        for (var i = 0; i < count; i++)
        {
            if (header.ParseValue() is not long number || header.ParseValue() is not long offset)
                return;
            entries.Add(((int)number, (int)offset));
        }

        foreach (var (number, offset) in entries)
        {
            if (_objects.TryGetValue(number, out var existing) && existing is not null and not PdfRef)
                continue;
            try
            {
                _objects[number] = new PdfParser(data, (int)first + offset).ParseValue();
            }
            catch (FormatException)
            {
                // An object that can't be read stays out; the rest of the stream is still used.
            }
        }
    }

    private static bool IsEndStream(string text, int index)
    {
        while (index < text.Length && text[index] is '\r' or '\n' or ' ' or '\t')
            index++;
        return string.CompareOrdinal(text, index, "endstream", 0, 9) == 0;
    }

    private static int TrimEol(byte[] content, int start, int end)
    {
        if (end > start && content[end - 1] == '\n')
            end--;
        if (end > start && content[end - 1] == '\r')
            end--;
        return end;
    }

    [GeneratedRegex(@"(?<![0-9])(\d+)\s+(\d+)\s+obj\b")]
    private static partial Regex ObjectStart();

    [GeneratedRegex(@"/Root\s+(\d+)\s+\d+\s+R")]
    private static partial Regex TrailerRoot();

    [GeneratedRegex(@"/Encrypt\s+(\d+\s+\d+\s+R|<<)")]
    private static partial Regex EncryptKey();
}

/// <summary>Reads PDF values: dictionaries, arrays, names, strings, numbers and references.</summary>
internal sealed class PdfParser(byte[] data, int position)
{
    public int Position { get; private set; } = position;

    public object? ParseValue()
    {
        SkipSpace();
        if (Position >= data.Length)
            throw new FormatException("The PDF ends inside an object.");
        var c = data[Position];
        switch (c)
        {
            case (byte)'<' when Peek(1) == '<':
                return ParseDict();
            case (byte)'<':
                return ParseHex();
            case (byte)'[':
                return ParseArray();
            case (byte)'(':
                return ParseLiteral();
            case (byte)'/':
                return new PdfName(ParseName());
        }

        if (c is (byte)'+' or (byte)'-' or (byte)'.' || IsDigit(c))
            return ParseNumberOrRef();

        var word = ParseWord();
        return word switch
        {
            "true" => true,
            "false" => false,
            "null" => null,
            _ => throw new FormatException($"Unexpected '{word}' in the PDF.")
        };
    }

    /// <summary>Moves past the "stream" keyword after a dictionary and returns where the data starts, or null when no stream follows.</summary>
    public int? SkipToStream()
    {
        SkipSpace();
        if (Position + 6 > data.Length || Encoding.Latin1.GetString(data, Position, 6) != "stream")
            return null;
        Position += 6;
        if (Position < data.Length && data[Position] == '\r')
            Position++;
        if (Position < data.Length && data[Position] == '\n')
            Position++;
        return Position;
    }

    private PdfDict ParseDict()
    {
        Position += 2;
        var dict = new PdfDict();
        while (true)
        {
            SkipSpace();
            if (Position + 1 >= data.Length)
                throw new FormatException("A dictionary in the PDF isn't closed.");
            if (data[Position] == '>' && data[Position + 1] == '>')
            {
                Position += 2;
                return dict;
            }
            if (data[Position] != '/')
                throw new FormatException("A dictionary key in the PDF isn't a name.");
            var key = ParseName();
            dict[key] = ParseValue();
        }
    }

    private List<object?> ParseArray()
    {
        Position++;
        var items = new List<object?>();
        while (true)
        {
            SkipSpace();
            if (Position >= data.Length)
                throw new FormatException("An array in the PDF isn't closed.");
            if (data[Position] == ']')
            {
                Position++;
                return items;
            }
            items.Add(ParseValue());
        }
    }

    private object ParseNumberOrRef()
    {
        var first = ParseWord();
        if (!IsInteger(first))
            return double.TryParse(first, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var real)
                ? real
                : throw new FormatException($"'{first}' isn't a number.");

        var number = long.Parse(first, System.Globalization.CultureInfo.InvariantCulture);
        var saved = Position;
        SkipSpace();
        if (Position < data.Length && IsDigit(data[Position]))
        {
            var second = ParseWord();
            SkipSpace();
            if (IsInteger(second) && Position < data.Length && data[Position] == 'R' && (Position + 1 >= data.Length || IsDelimiterOrSpace(data[Position + 1])))
            {
                Position++;
                return new PdfRef((int)number, int.Parse(second, System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        Position = saved;
        return number;
    }

    private string ParseName()
    {
        Position++;
        var bytes = new List<byte>();
        while (Position < data.Length && !IsDelimiterOrSpace(data[Position]))
        {
            if (data[Position] == '#' && Position + 2 < data.Length && Uri.IsHexDigit((char)data[Position + 1]) && Uri.IsHexDigit((char)data[Position + 2]))
            {
                bytes.Add(Convert.ToByte(Encoding.Latin1.GetString(data, Position + 1, 2), 16));
                Position += 3;
                continue;
            }
            bytes.Add(data[Position++]);
        }
        return Encoding.UTF8.GetString([.. bytes]);
    }

    private byte[] ParseHex()
    {
        Position++;
        var digits = new StringBuilder();
        while (Position < data.Length && data[Position] != '>')
        {
            var c = (char)data[Position++];
            if (Uri.IsHexDigit(c))
                digits.Append(c);
        }
        Position++;
        if (digits.Length % 2 == 1)
            digits.Append('0');
        return Convert.FromHexString(digits.ToString());
    }

    private byte[] ParseLiteral()
    {
        Position++;
        var bytes = new List<byte>();
        var depth = 1;
        while (Position < data.Length)
        {
            var c = data[Position++];
            if (c == '\\' && Position < data.Length)
            {
                var next = data[Position++];
                switch (next)
                {
                    case (byte)'n': bytes.Add((byte)'\n'); break;
                    case (byte)'r': bytes.Add((byte)'\r'); break;
                    case (byte)'t': bytes.Add((byte)'\t'); break;
                    case (byte)'b': bytes.Add((byte)'\b'); break;
                    case (byte)'f': bytes.Add((byte)'\f'); break;
                    case (byte)'\r':
                        if (Position < data.Length && data[Position] == '\n')
                            Position++;
                        break;
                    case (byte)'\n':
                        break;
                    case >= (byte)'0' and <= (byte)'7':
                        var value = next - '0';
                        for (var i = 0; i < 2 && Position < data.Length && data[Position] is >= (byte)'0' and <= (byte)'7'; i++)
                            value = value * 8 + (data[Position++] - '0');
                        bytes.Add((byte)value);
                        break;
                    default:
                        bytes.Add(next);
                        break;
                }
                continue;
            }
            if (c == '(')
                depth++;
            else if (c == ')' && --depth == 0)
                return [.. bytes];
            bytes.Add(c);
        }
        throw new FormatException("A string in the PDF isn't closed.");
    }

    private string ParseWord()
    {
        var start = Position;
        while (Position < data.Length && !IsDelimiterOrSpace(data[Position]))
            Position++;
        if (Position == start)
            throw new FormatException("Unexpected character in the PDF.");
        return Encoding.Latin1.GetString(data, start, Position - start);
    }

    private void SkipSpace()
    {
        while (Position < data.Length)
        {
            var c = data[Position];
            if (c == '%')
            {
                while (Position < data.Length && data[Position] is not ((byte)'\r' or (byte)'\n'))
                    Position++;
            }
            else if (IsSpace(c))
                Position++;
            else
                return;
        }
    }

    private char Peek(int ahead) => Position + ahead < data.Length ? (char)data[Position + ahead] : '\0';

    private static bool IsDigit(byte c) => c is >= (byte)'0' and <= (byte)'9';

    private static bool IsInteger(string word) => word.TrimStart('+', '-') is { Length: > 0 } digits && digits.All(char.IsAsciiDigit);

    private static bool IsSpace(byte c) => c is 0 or 9 or 10 or 12 or 13 or 32;

    private static bool IsDelimiterOrSpace(byte c) => IsSpace(c) || c is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';
}
