using System.Text;

namespace ArgoBooks.Core.Services;

/// <summary>Turns an imported text file, such as a CSV or a bank download, into text whichever program wrote it.</summary>
public static class TextFileDecoder
{
    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    /// <summary>
    /// UTF-8, or the encoding a byte order mark names, and otherwise Windows-1252, which Excel's plain
    /// "CSV" save and many older bank exports write.
    /// </summary>
    public static string Decode(byte[] content)
    {
        string text;
        using (var reader = new StreamReader(new MemoryStream(content), new UTF8Encoding(false, throwOnInvalidBytes: true), detectEncodingFromByteOrderMarks: true))
        {
            try { text = reader.ReadToEnd(); }
            catch (DecoderFallbackException) { text = Windows1252.GetString(content); }
        }

        // Some bank downloads, FNB's among them, are two-byte text with no byte order mark, which reads as each letter followed by a zero.
        return text.Contains('\0') ? text.Replace("\0", "") : text;
    }

    /// <summary>Reads and decodes a whole file, sharing it so it still reads while open in Excel or another program.</summary>
    public static string ReadAllText(string path) => Decode(ReadAllBytes(path));

    /// <summary>Reads a whole file's bytes, sharing it so it still reads while open in Excel or another program.</summary>
    public static byte[] ReadAllBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
