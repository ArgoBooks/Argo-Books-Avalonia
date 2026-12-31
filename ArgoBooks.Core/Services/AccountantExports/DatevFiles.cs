using System.Globalization;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.AccountantExports;

/// <summary>The tax adviser's DATEV numbers for the business, which every file's header carries.</summary>
public sealed record DatevClient(string AdviserNumber, string ClientNumber)
{
    /// <summary>Whether both numbers are in the ranges DATEV's header allows: 1001 to 9999999 for the adviser, 1 to 99999 for the client.</summary>
    public bool IsValid => IsAdviserNumber(AdviserNumber) && IsClientNumber(ClientNumber);

    public static bool IsAdviserNumber(string? value) => InRange(value, 1001, 9_999_999);

    public static bool IsClientNumber(string? value) => InRange(value, 1, 99_999);

    private static bool InRange(string? value, int min, int max) =>
        !string.IsNullOrEmpty(value) && value.All(char.IsAsciiDigit) && value.Length <= 7
        && int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max;
}

/// <summary>Writes DATEV-Format (EXTF) files from developer.datev.de: a header line, a line of column headings, then one line per record, in Windows-1252 with CRLF.</summary>
public static class DatevFiles
{
    public const int AccountLength = 4;

    private static readonly Lazy<(string Heading, bool IsText)[]> BookingColumns = new(() => Columns("datev-booking-columns.txt"));
    private static readonly Lazy<(string Heading, bool IsText)[]> ContactColumns = new(() => Columns("datev-contact-columns.txt"));

    public static readonly Encoding Windows1252 =
        CodePagesEncodingProvider.Instance.GetEncoding(1252, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback)!;

    public static byte[] Encode(string text) => Windows1252.GetBytes(text);

    /// <summary>A booking batch (Buchungsstapel, format 21 version 13) for the bookings dated <paramref name="from"/> to <paramref name="to"/>, which lie in one financial year.</summary>
    public static string BookingBatch(IEnumerable<DatevBooking> bookings, DatevClient client, DatevChart chart, DateTime yearStart,
        DateTime from, DateTime to, string currency, string label, DateTime createdAt)
    {
        var header = string.Join(";",
            Text("EXTF"), "700", "21", Text("Buchungsstapel"), "13", Stamp(createdAt), "", Text("RE"), Text(""), Text(""),
            client.AdviserNumber, client.ClientNumber, Day(yearStart), AccountLength.ToString(CultureInfo.InvariantCulture),
            Day(from), Day(to), Text(BatchLabel(label)), Text(""), "1", "0", "0", Text(currency), "", Text(""), "", "",
            Text(ChartCode(chart)), "", "", Text(""), Text(""));

        var columns = BookingColumns.Value;
        var text = new StringBuilder();
        text.Append(header).Append("\r\n");
        text.Append(string.Join(";", columns.Select(c => c.Heading))).Append("\r\n");
        foreach (var booking in bookings)
        {
            var fields = EmptyRow(columns);
            fields[0] = booking.Amount.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');
            fields[1] = Text(booking.Credit ? "H" : "S");
            fields[6] = AccountNumber(booking.Account);
            fields[7] = AccountNumber(booking.ContraAccount);
            fields[8] = Text(booking.TaxKey);
            fields[9] = booking.Date.ToString("ddMM", CultureInfo.InvariantCulture);
            fields[10] = Text(DocumentField(booking.Document));
            fields[13] = Text(Clean(booking.Text, 60));
            text.Append(string.Join(";", fields)).Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>Customer and supplier master data (Debitoren/Kreditoren, format 16 version 5): name, address, phone and email, never bank details.</summary>
    public static string Contacts(IEnumerable<DatevContact> contacts, DatevClient client, DatevChart chart, DateTime yearStart, DateTime createdAt)
    {
        var columns = ContactColumns.Value;
        var text = new StringBuilder();
        text.Append(MasterDataHeader(16, "Debitoren/Kreditoren", 5, client, chart, yearStart, createdAt)).Append("\r\n");
        text.Append(string.Join(";", columns.Select(c => c.Heading))).Append("\r\n");
        foreach (var contact in contacts)
        {
            var fields = EmptyRow(columns);
            fields[0] = AccountNumber(contact.Account);
            if (contact.IsCompany)
                fields[1] = Text(Clean(contact.Name, 50));
            else
                fields[5] = Text(Clean(contact.Name, 50));
            fields[6] = Text(contact.IsCompany ? "2" : "0");
            fields[7] = Text(Clean(contact.Name, 15));
            var street = Clean(contact.Address.Street, 36);
            if (street.Length > 0)
            {
                fields[14] = Text("STR");
                fields[15] = Text(street);
            }
            var postalCode = contact.Address.ZipCode.Trim();
            if (postalCode.Length is > 0 and <= 10 && postalCode.All(char.IsAsciiDigit))
                fields[17] = Text(postalCode);
            fields[18] = Text(Clean(contact.Address.City, 30));
            fields[19] = Text(Countries.Find(contact.Address.Country)?.Code ?? "");
            fields[28] = Text(Clean(contact.Phone, 60));
            fields[32] = Text(Clean(contact.Email, 60));
            fields[34] = Text(Clean(contact.Website, 60));
            text.Append(string.Join(";", fields)).Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>Account labels (Kontenbeschriftungen, format 20 version 3) for the account numbers the owner typed themselves, which the standard chart has no name for.</summary>
    public static string AccountLabels(IEnumerable<DatevAccount> accounts, DatevClient client, DatevChart chart, DateTime yearStart, DateTime createdAt)
    {
        var text = new StringBuilder();
        text.Append(MasterDataHeader(20, "Kontenbeschriftungen", 3, client, chart, yearStart, createdAt)).Append("\r\n");
        text.Append("Konto;Kontobeschriftung;SprachId;Kontenbeschriftung lang\r\n");
        foreach (var account in accounts)
            text.Append(AccountNumber(account.Number)).Append(';').Append(Text(Clean(account.Name, 40))).Append(';')
                .Append(Text("de-DE")).Append(';').Append(Text(Clean(account.Name, 300))).Append("\r\n");
        return text.ToString();
    }

    /// <summary>The file name DATEV's import expects, which starts with EXTF_.</summary>
    public static string FileName(string name) => "EXTF_" + name + ".csv";

    private static string MasterDataHeader(int category, string name, int version, DatevClient client, DatevChart chart, DateTime yearStart, DateTime createdAt) =>
        string.Join(";",
            Text("EXTF"), "700", category.ToString(CultureInfo.InvariantCulture), Text(name), version.ToString(CultureInfo.InvariantCulture),
            Stamp(createdAt), "", Text("RE"), Text(""), Text(""), client.AdviserNumber, client.ClientNumber, Day(yearStart),
            AccountLength.ToString(CultureInfo.InvariantCulture), "", "", Text(""), Text(""), "", "", "", Text(""), "", Text(""), "", "",
            Text(ChartCode(chart)), "", "", Text(""), Text(""));

    public static string ChartCode(DatevChart chart) => chart == DatevChart.Skr04 ? "04" : "03";

    private static string[] EmptyRow((string Heading, bool IsText)[] columns) => columns.Select(c => c.IsText ? Text("") : "").ToArray();

    /// <summary>An account number as DATEV writes it, without the leading zeros the charts print.</summary>
    public static string AccountNumber(string number) => number.TrimStart('0') is { Length: > 0 } trimmed ? trimmed : "0";

    /// <summary>A document number cut to the 36 characters DATEV allows, keeping only letters, digits and $ &amp; % * + - /.</summary>
    public static string DocumentField(string value)
    {
        var kept = value.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_' || "$&%*+-/".Contains(c));
        return new string(kept.Take(36).ToArray());
    }

    private static string BatchLabel(string label) =>
        new string(label.Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '.' or '-' or '/' or '_').Take(30).ToArray());

    /// <summary>Text on one line with no control characters, cut to <paramref name="max"/> characters.</summary>
    public static string Clean(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        var oneLine = new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        while (oneLine.Contains("  ", StringComparison.Ordinal))
            oneLine = oneLine.Replace("  ", " ", StringComparison.Ordinal);
        return oneLine.Length <= max ? oneLine : oneLine[..max].TrimEnd();
    }

    private static string Text(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Day(DateTime date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Stamp(DateTime date) => date.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);

    private static (string Heading, bool IsText)[] Columns(string resource)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ArgoBooks.Core.Resources.AccountantExports." + resource)
                           ?? throw new InvalidOperationException("The DATEV column list is missing from the app.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => (line[2..], line[0] == 'T'))
            .ToArray();
    }
}
