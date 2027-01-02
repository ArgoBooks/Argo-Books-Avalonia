using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>Reading and writing the JSON and CSV files ROS and the MyFutureFund portal take and give back.</summary>
internal static partial class IeFileText
{
    /// <summary>The name of the software both Revenue's and NAERSA's files carry.</summary>
    internal const string SoftwareUsed = "Argo Books";

    // Fadas and apostrophes stay readable in the file instead of becoming \u escapes; nothing here is shown in a web page.
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy", "yyyy/MM/dd"];

    private static readonly string[] DateTimeFormats =
    [
        "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fffzzz", "yyyy-MM-ddTHH:mm:ss.fffK", "yyyy-MM-ddTHH:mm:sszzz", "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-ddTHH:mm:ss", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy HH:mm", "d/M/yyyy H:mm", "dd/MM/yyyy",
    ];

    [GeneratedRegex(@"^[0-9]{5}[A-Wa-w]$")]
    private static partial Regex TainPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+$")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(@"(?<=\d)([+-])(\d{2})(\d{2})$")]
    private static partial Regex CompactOffset();

    internal static string Write(JsonNode node) => node.ToJsonString(WriteOptions);

    /// <summary>The text as UTF-8 without a byte order mark, as both portals read it.</summary>
    internal static byte[] Bytes(string text) => new UTF8Encoding(false).GetBytes(text);

    /// <summary>Whether the file is XML rather than JSON or CSV.</summary>
    internal static bool LooksLikeXml(string text) => text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n').StartsWith('<');

    internal static bool LooksLikeJson(string text) => text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n').StartsWith('{');

    /// <summary>A Tax Advisor Identification Number: five digits and a letter.</summary>
    internal static bool IsTain(string? tain) => tain != null && TainPattern().IsMatch(tain);

    /// <summary>Letters, digits, underscores and hyphens, as Revenue and NAERSA take ids and references.</summary>
    internal static bool IsReference(string? value, int maxLength) => value is { Length: > 0 } && value.Length <= maxLength && ReferencePattern().IsMatch(value);

    internal static string Date(DateTime day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>An amount to the cent with both decimals written, such as 650.00.</summary>
    internal static decimal Cents(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero) + 0.00m;

    /// <summary>The curly apostrophes a keyboard can put in a name, made plain, as Revenue's files take only the plain one.</summary>
    internal static string PlainName(string? name) => (name ?? string.Empty).Replace('\u2019', '\'').Replace('\u2018', '\'').Trim();

    /// <summary>Revenue's name characters: printable ASCII except the backtick, the fadas, and the pound and euro signs.</summary>
    internal static bool RevenueNameAllowed(string name) =>
        name.All(c => c is >= ' ' and <= '~' && c != '`' || "áéíóúÁÉÍÓÚ£€".Contains(c));

    internal static DateTime? ParseDate(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;
        if (DateTime.TryParseExact(text, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day))
            return day.Date;
        return ParseDateTime(text)?.Date;
    }

    /// <summary>A time as the file wrote it, an offset such as +0000 taken off, so NAERSA's download time goes back exactly as it came.</summary>
    internal static DateTime? ParseDateTime(string? value)
    {
        string text = (value ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;
        text = CompactOffset().Replace(text, "$1$2:$3");
        if (DateTimeOffset.TryParseExact(text, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset time))
            return time.DateTime;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out time) ? time.DateTime : null;
    }

    internal static decimal? ParseNumber(string? value)
    {
        string text = (value ?? string.Empty).Trim().Replace(",", string.Empty).Replace("€", string.Empty);
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal number) ? number : null;
    }

    internal static bool ParseBool(string? value) =>
        (value ?? string.Empty).Trim().ToUpperInvariant() is "TRUE" or "Y" or "YES" or "1";

    internal static JsonElement? Property(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }
        return null;
    }

    /// <summary>A string, or a number written as text, because NAERSA and Revenue send some ids either way.</summary>
    internal static string? Text(JsonElement element, string name) => Property(element, name) switch
    {
        { ValueKind: JsonValueKind.String } value => value.GetString(),
        { ValueKind: JsonValueKind.Number } value => value.GetRawText(),
        { ValueKind: JsonValueKind.True } => "true",
        { ValueKind: JsonValueKind.False } => "false",
        _ => null,
    };

    internal static decimal? Number(JsonElement element, string name) => Property(element, name) switch
    {
        { ValueKind: JsonValueKind.Number } value => value.GetDecimal(),
        { ValueKind: JsonValueKind.String } value => ParseNumber(value.GetString()),
        _ => null,
    };

    internal static bool Bool(JsonElement element, string name) => Property(element, name) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.String } value => ParseBool(value.GetString()),
        _ => false,
    };

    internal static IEnumerable<JsonElement> Array(JsonElement element, string name) =>
        Property(element, name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    /// <summary>The rows of a CSV file, with quoted cells and doubled quotes read as RFC 4180 has them.</summary>
    internal static List<List<string>> CsvRows(string text)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool quoted = false;
        string body = text.TrimStart('\uFEFF');

        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < body.Length && body[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < body.Length && body[i + 1] == '\n')
                    i++;
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add(row);
                row = [];
            }
            else
            {
                cell.Append(c);
            }
        }

        if (cell.Length > 0 || row.Count > 0)
        {
            row.Add(cell.ToString());
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>A CSV heading reduced to letters and digits in lower case, so "RPN Number" and "RPNNumber" read the same.</summary>
    internal static string HeadingKey(string heading) =>
        new string((heading ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
