using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>Reads the CSV, CAMT.053 and zip statements a business downloads from Wise, as one statement per currency.</summary>
public static partial class WiseStatementReader
{
    public static readonly string[] Extensions = [".csv", ".xml", ".zip"];

    public static WiseStatementReadResult Read(IEnumerable<WiseStatementFile> files)
    {
        var result = new WiseStatementReadResult();
        var parts = new List<WiseStatement>();
        foreach (var file in files)
            ReadFile(file.Name, file.Content, parts, result.NotWise);

        foreach (var currency in parts.GroupBy(p => p.Currency, StringComparer.OrdinalIgnoreCase))
            result.Statements.Add(Merge(currency.ToList()));
        return result;
    }

    private static void ReadFile(string name, byte[] content, List<WiseStatement> into, List<string> notWise)
    {
        if (IsZip(content))
        {
            ReadZip(name, content, into, notWise);
            return;
        }

        var text = TextFileDecoder.Decode(content).TrimStart('\uFEFF');
        var statements = ReadCamt(text) ?? ReadCsv(text);
        if (statements is not { Count: > 0 })
        {
            notWise.Add(name);
            return;
        }
        into.AddRange(statements);
    }

    private static void ReadZip(string name, byte[] content, List<WiseStatement> into, List<string> notWise)
    {
        var found = into.Count;
        var notWiseInside = new List<string>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(content), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0).OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                // A zip can hold a PDF copy or a readme beside the statements, which are not meant to be read.
                var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (extension is not (".csv" or ".xml" or ".zip"))
                    continue;
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                ReadFile(name + " / " + entry.FullName, buffer.ToArray(), into, notWiseInside);
            }
        }
        catch (InvalidDataException)
        {
            notWise.Add(name);
            return;
        }

        if (into.Count == found)
            notWise.Add(name);
        else
            notWise.AddRange(notWiseInside);
    }

    private static bool IsZip(byte[] content) =>
        content.Length >= 4 && content[0] == (byte)'P' && content[1] == (byte)'K' && content[2] == 3 && content[3] == 4;

    #region CSV

    /// <summary>The columns of Wise's statement CSV, older and newer, found by their names since Wise has added columns over time.</summary>
    private sealed class CsvColumns
    {
        public int Id, Date, DateTime = -1, Amount, Currency, Description, Reference = -1, RunningBalance, ExchangeFrom = -1, ExchangeTo = -1,
            ExchangeToAmount = -1, PayerName = -1, PayeeName = -1, PayeeAccount = -1, Merchant = -1, TotalFees = -1, TransactionType = -1,
            DetailsType = -1;

        public static CsvColumns? From(string[] header)
        {
            var names = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < header.Length; i++)
                names.TryAdd(Normalize(header[i]), i);

            int Find(params string[] aliases)
            {
                foreach (var alias in aliases)
                {
                    if (names.TryGetValue(alias, out var index))
                        return index;
                }
                return -1;
            }

            var columns = new CsvColumns
            {
                Id = Find("transferwiseid", "wiseid", "transactionid", "id"),
                Date = Find("date"),
                DateTime = Find("datetime"),
                Amount = Find("amount"),
                Currency = Find("currency"),
                Description = Find("description"),
                Reference = Find("paymentreference"),
                RunningBalance = Find("runningbalance"),
                ExchangeFrom = Find("exchangefrom"),
                ExchangeTo = Find("exchangeto"),
                ExchangeToAmount = Find("exchangetoamount"),
                PayerName = Find("payername"),
                PayeeName = Find("payeename"),
                PayeeAccount = Find("payeeaccountnumber"),
                Merchant = Find("merchant"),
                TotalFees = Find("totalfees"),
                TransactionType = Find("transactiontype"),
                DetailsType = Find("transactiondetailstype")
            };

            // The running balance and at least one column only Wise writes tell its statement from other banks' CSV files.
            var core = columns.Id >= 0 && columns.Date >= 0 && columns.Amount >= 0 && columns.Currency >= 0 && columns.Description >= 0
                       && columns.RunningBalance >= 0;
            var wiseOnly = columns.Reference >= 0 || columns.ExchangeFrom >= 0 || columns.TotalFees >= 0;
            return core && wiseOnly ? columns : null;
        }

        private static string Normalize(string header) =>
            new(header.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    private static List<WiseStatement>? ReadCsv(string text)
    {
        var rows = CsvReader.ParseRows(text, CsvReader.DetectDelimiter(text));
        for (var headerRow = 0; headerRow < Math.Min(rows.Count, 5); headerRow++)
        {
            if (CsvColumns.From(rows[headerRow]) is not { } columns)
                continue;

            var byCurrency = new Dictionary<string, List<WiseStatementLine>>(StringComparer.OrdinalIgnoreCase);
            for (var i = headerRow + 1; i < rows.Count; i++)
            {
                if (CsvLine(rows[i], columns) is not { } line)
                    continue;
                var currency = Cell(rows[i], columns.Currency)!.ToUpperInvariant();
                if (!byCurrency.TryGetValue(currency, out var lines))
                    byCurrency[currency] = lines = [];
                lines.Add(line);
            }

            return byCurrency.Select(pair => StatementOf(pair.Key, Chronological(pair.Value))).ToList();
        }
        return null;
    }

    private static WiseStatementLine? CsvLine(string[] row, CsvColumns columns)
    {
        if (Cell(row, columns.Currency) is not { Length: 3 } currency
            || ParseDate(Cell(row, columns.Date)) is not { } date
            || ParseAmount(Cell(row, columns.Amount)) is not { } amount)
            return null;

        var detailsType = Cell(row, columns.DetailsType)?.ToUpperInvariant();
        if (string.Equals(Cell(row, columns.TransactionType), "DEBIT", StringComparison.OrdinalIgnoreCase) && amount > 0)
            amount = -amount;

        var description = Cell(row, columns.Description) ?? string.Empty;
        var merchant = Cell(row, columns.Merchant);
        var counterparty = amount < 0 ? Cell(row, columns.PayeeName) ?? merchant : Cell(row, columns.PayerName);
        if (description.Length == 0)
            description = counterparty ?? merchant ?? string.Empty;

        var id = Cell(row, columns.Id) ?? SyntheticId(date, amount, description);
        var fees = Math.Abs(ParseAmount(Cell(row, columns.TotalFees)) ?? 0m);
        var from = Cell(row, columns.ExchangeFrom)?.ToUpperInvariant();
        var to = Cell(row, columns.ExchangeTo)?.ToUpperInvariant();
        var isFee = IsFeeText(id, description);
        var isConversion = !isFee && (detailsType != null
            ? detailsType == "CONVERSION"
            : description.StartsWith("Converted ", StringComparison.OrdinalIgnoreCase)
              || (id.StartsWith("BALANCE-", StringComparison.OrdinalIgnoreCase) && from != null && to != null && from != to));

        var (sourceCurrency, sourceAmount, targetCurrency, targetAmount) = Converted(description);
        if (isConversion && sourceCurrency == null)
        {
            sourceCurrency = from;
            targetCurrency = to;
            targetAmount = ParseAmount(Cell(row, columns.ExchangeToAmount)) ?? (currency.Equals(to, StringComparison.OrdinalIgnoreCase) ? amount : null);
            sourceAmount = currency.Equals(from, StringComparison.OrdinalIgnoreCase) ? Math.Abs(amount) - fees : null;
        }

        return new WiseStatementLine
        {
            Id = id,
            Date = date,
            Time = ParseDateTime(Cell(row, columns.DateTime)),
            Amount = amount,
            Fees = fees,
            RunningBalance = ParseAmount(Cell(row, columns.RunningBalance)),
            Description = description,
            Reference = Cell(row, columns.Reference),
            CounterpartyName = counterparty,
            CounterpartyAccount = amount < 0 ? Cell(row, columns.PayeeAccount) : null,
            IsFee = isFee,
            IsConversion = isConversion,
            SourceCurrency = isConversion ? sourceCurrency : null,
            SourceAmount = isConversion ? sourceAmount : null,
            TargetCurrency = isConversion ? targetCurrency : null,
            TargetAmount = isConversion ? targetAmount : null
        };
    }

    private static string? Cell(string[] row, int index)
    {
        if (index < 0 || index >= row.Length) return null;
        var value = row[index].Trim();
        return value.Length == 0 ? null : value;
    }

    #endregion

    #region Shared by both formats

    /// <summary>The lines oldest first. Wise lists the newest line first; a file saved the other way round is read as it is.</summary>
    private static List<WiseStatementLine> Chronological(List<WiseStatementLine> lines)
    {
        if (lines.Count < 2)
            return lines;

        if (lines.All(l => l.Time != null))
            return lines.OrderBy(l => l.Time).ToList();

        var first = lines[0].Date;
        var last = lines[^1].Date;
        var newestFirst = first != last
            ? first > last
            : RunsBackwards(lines);
        var ordered = newestFirst ? Enumerable.Reverse(lines).ToList() : lines;
        return ordered.OrderBy(l => l.Date).ToList();
    }

    /// <summary>Whether each line's running balance follows from the line after it, which is how a newest-first list of one day reads.</summary>
    private static bool RunsBackwards(List<WiseStatementLine> lines)
    {
        var forwards = 0;
        var backwards = 0;
        for (var i = 1; i < lines.Count; i++)
        {
            if (lines[i].RunningBalance is not { } current || lines[i - 1].RunningBalance is not { } previous)
                continue;
            if (current == previous + lines[i].Amount) forwards++;
            if (previous == current + lines[i - 1].Amount) backwards++;
        }
        return backwards > forwards;
    }

    private static WiseStatement StatementOf(string currency, List<WiseStatementLine> lines)
    {
        var statement = new WiseStatement { Currency = currency };
        statement.Lines.AddRange(lines);
        if (lines.Count > 0)
        {
            statement.StartDate = lines[0].Date;
            statement.EndDate = lines[^1].Date;
            statement.OpeningBalance = lines[0].RunningBalance - lines[0].Amount;
            statement.ClosingBalance = lines[^1].RunningBalance;
        }
        return statement;
    }

    /// <summary>One statement from several files of the same balance, leaving out the lines two files both hold.</summary>
    private static WiseStatement Merge(List<WiseStatement> parts)
    {
        if (parts.Count == 1)
            return parts[0];

        var ordered = parts.OrderBy(p => p.StartDate ?? DateTime.MaxValue).ThenBy(p => p.EndDate ?? DateTime.MaxValue).ToList();
        var merged = new WiseStatement { Currency = parts[0].Currency.ToUpperInvariant() };
        var held = new Dictionary<(string, DateTime, bool, bool), int>();
        foreach (var part in ordered)
        {
            var inThisPart = new Dictionary<(string, DateTime, bool, bool), int>();
            foreach (var line in part.Lines)
            {
                var key = (line.Id, line.Date.Date, line.Amount > 0, line.IsFee);
                var seen = inThisPart.GetValueOrDefault(key) + 1;
                inThisPart[key] = seen;
                if (seen <= held.GetValueOrDefault(key))
                    continue;
                merged.Lines.Add(line);
            }
            foreach (var (key, count) in inThisPart)
                held[key] = Math.Max(held.GetValueOrDefault(key), count);

            merged.AccountNumber ??= part.AccountNumber;
            merged.HolderName ??= part.HolderName;
        }

        var earliest = ordered.FirstOrDefault(p => p.StartDate != null) ?? ordered[0];
        var latest = ordered.LastOrDefault(p => p.EndDate != null) ?? ordered[^1];
        merged.StartDate = earliest.StartDate;
        merged.OpeningBalance = earliest.OpeningBalance;
        merged.EndDate = latest.EndDate;
        merged.ClosingBalance = latest.ClosingBalance;

        var sorted = merged.Lines.OrderBy(l => l.Date).ThenBy(l => l.Time ?? l.Date).ToList();
        merged.Lines.Clear();
        merged.Lines.AddRange(sorted);
        return merged;
    }

    /// <summary>Wise's own fee, by its id or by the words Wise starts a fee line with.</summary>
    private static bool IsFeeText(string id, string description) =>
        id.StartsWith("FEE-", StringComparison.OrdinalIgnoreCase) || FeeDescription().IsMatch(description);

    /// <summary>The two sides of "Converted 3,000.00 EUR to 2,583.60 GBP", as Wise describes a conversion.</summary>
    internal static (string? SourceCurrency, decimal? SourceAmount, string? TargetCurrency, decimal? TargetAmount) Converted(string description)
    {
        var match = ConvertedDescription().Match(description);
        if (!match.Success)
            return (null, null, null, null);
        return (match.Groups["from"].Value.ToUpperInvariant(), ParseAmount(match.Groups["sent"].Value),
            match.Groups["to"].Value.ToUpperInvariant(), ParseAmount(match.Groups["got"].Value));
    }

    /// <summary>An amount as Wise writes it, with a decimal point and maybe commas between the thousands.</summary>
    internal static decimal? ParseAmount(string? value)
    {
        var compact = (value ?? "").Replace(",", "").Replace(" ", "").Replace("\u00A0", "");
        return decimal.TryParse(compact, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : null;
    }

    private static readonly string[] DateFormats = ["dd-MM-yyyy", "d-M-yyyy", "yyyy-MM-dd", "dd/MM/yyyy", "dd.MM.yyyy"];

    private static DateTime? ParseDate(string? value) =>
        value != null && DateTime.TryParseExact(value.Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static readonly string[] DateTimeFormats =
        ["dd-MM-yyyy HH:mm:ss.fff", "dd-MM-yyyy HH:mm:ss", "dd-MM-yyyy HH:mm", "yyyy-MM-dd HH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss"];

    private static DateTime? ParseDateTime(string? value) =>
        value != null && DateTime.TryParseExact(value.Trim(), DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : null;

    /// <summary>An id made from the line itself, for a file that gives a line none, so importing the file again still finds it.</summary>
    private static string SyntheticId(DateTime date, decimal amount, string description)
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{date:yyyy-MM-dd}|{amount}|{description}");
        return "LINE-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    [GeneratedRegex(@"^\s*(wise|transferwise)\s+(charges?|fees?)\b|^\s*fees?\s+for\b", RegexOptions.IgnoreCase)]
    private static partial Regex FeeDescription();

    [GeneratedRegex(@"^\s*Converted\s+(?<sent>[\d,]+(?:\.\d+)?)\s+(?<from>[A-Za-z]{3})\s+to\s+(?<got>[\d,]+(?:\.\d+)?)\s+(?<to>[A-Za-z]{3})", RegexOptions.IgnoreCase)]
    private static partial Regex ConvertedDescription();

    #endregion
}
