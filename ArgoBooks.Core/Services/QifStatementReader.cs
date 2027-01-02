using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;

namespace ArgoBooks.Core.Services;

/// <summary>Reads QIF (Quicken Interchange Format), which FNB and Nedbank offer beside CSV and OFX: one field to a line, a letter in front saying which field it is, and a ^ closing each transaction.</summary>
public static class QifStatementReader
{
    public static readonly string[] Extensions = [".qif"];

    public static bool IsQifFile(string? path) =>
        Extensions.Contains(Path.GetExtension(path ?? "").ToLowerInvariant());

    public static List<BankStatementLine> Read(string filePath, CancellationToken cancellationToken = default) =>
        Parse(TextFileDecoder.ReadAllText(filePath), cancellationToken);

    public static List<BankStatementLine> Parse(string qif, CancellationToken cancellationToken = default)
    {
        var records = Records(qif);
        var dayFirst = IsDayFirst(records.Select(r => r.Date));

        var lines = new List<BankStatementLine>();
        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ParseDate(record.Date, dayFirst) is not { } date || record.Amount.Length == 0) continue;

            lines.Add(new BankStatementLine
            {
                Id = Guid.NewGuid().ToString("N"),
                Date = date,
                Description = OfxStatementReader.Description(record.Payee, record.Memo),
                Amount = CurrencyCellDetector.ParseAmount(record.Amount),
                RawReference = record.Number,
                MatchStatus = BankLineMatchStatus.Unmatched,
                SourceRowIndex = lines.Count
            });
        }

        return lines;
    }

    private sealed record Record(string Date, string Amount, string Payee, string Memo, string Number);

    /// <summary>The transactions of the file's bank, cash, card and asset sections. An investment section, a list of categories and the account details hold none.</summary>
    private static List<Record> Records(string qif)
    {
        var records = new List<Record>();
        // A file that never names its section is a single bank account.
        var inTransactions = true;
        string date = "", total = "", fullTotal = "", payee = "", memo = "", number = "";

        foreach (var raw in qif.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;

            if (line[0] == '!')
            {
                if (line.StartsWith("!Type:", StringComparison.OrdinalIgnoreCase))
                {
                    var type = line[6..].Trim();
                    inTransactions = type.Equals("Bank", StringComparison.OrdinalIgnoreCase) || type.Equals("Cash", StringComparison.OrdinalIgnoreCase)
                        || type.Equals("CCard", StringComparison.OrdinalIgnoreCase) || type.StartsWith("Oth", StringComparison.OrdinalIgnoreCase);
                }
                else if (line.StartsWith("!Account", StringComparison.OrdinalIgnoreCase))
                    inTransactions = false;
                continue;
            }

            if (!inTransactions) continue;

            var value = line[1..].Trim();
            switch (char.ToUpperInvariant(line[0]))
            {
                case 'D': date = value; break;
                case 'T': total = value; break;
                case 'U': fullTotal = value; break;
                case 'P': payee = value; break;
                case 'M': memo = value; break;
                case 'N': number = value; break;
                case '^':
                    records.Add(new Record(date, total.Length > 0 ? total : fullTotal, payee, memo, number));
                    date = total = fullTotal = payee = memo = number = "";
                    break;
            }
        }

        return records;
    }

    /// <summary>QIF writes the month first, as FNB's specification shows (D03/27/2008), but a bank may write the day first. A first number over 12 can only be a day, so one such date settles the file.</summary>
    private static bool IsDayFirst(IEnumerable<string> dates)
    {
        bool dayFirst = false, monthFirst = false;
        foreach (var date in dates)
        {
            if (Parts(date) is not { YearFirst: false } parts) continue;
            if (parts.First > 12) dayFirst = true;
            if (parts.Second > 12) monthFirst = true;
        }
        return dayFirst && !monthFirst;
    }

    private static DateTime? ParseDate(string text, bool dayFirst)
    {
        if (Parts(text) is not { } parts) return null;

        int year, month, day;
        if (parts.YearFirst)
            (year, month, day) = (parts.First, parts.Second, parts.Third);
        else
        {
            (day, month) = dayFirst ? (parts.First, parts.Second) : (parts.Second, parts.First);
            // Quicken writes a year in the 2000s after an apostrophe, 3/27'08, and a short year without one belongs to the 1900s only from 70 up.
            year = parts.Third >= 100 ? parts.Third : parts.Apostrophe || parts.Third < 70 ? 2000 + parts.Third : 1900 + parts.Third;
        }

        return year is >= 1900 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateTime(year, month, day)
            : null;
    }

    private sealed record DateParts(int First, int Second, int Third, bool YearFirst, bool Apostrophe);

    /// <summary>The three numbers of a QIF date, which Quicken pads with spaces (D 3/ 7'08) and other programs write with slashes, dashes or dots.</summary>
    private static DateParts? Parts(string text)
    {
        var compact = text.Replace(" ", "");
        var pieces = compact.Split('/', '-', '.', '\'');
        if (pieces.Length != 3 || !pieces.All(p => p.Length is > 0 and <= 4 && p.All(char.IsAsciiDigit))) return null;

        var numbers = pieces.Select(int.Parse).ToArray();
        return new DateParts(numbers[0], numbers[1], numbers[2], pieces[0].Length == 4, compact.Contains('\''));
    }
}
