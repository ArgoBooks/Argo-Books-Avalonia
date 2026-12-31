using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.BankMatching;

namespace ArgoBooks.Core.Services.Czech;

public static partial class CzechBankStatements
{
    /// <summary>Fio banka's CSV: account details as name;value lines, then a row naming the columns, separated by semicolons. Null when the text is not that layout.</summary>
    internal static CzechStatement? ReadFioCsv(string text)
    {
        var rows = CsvReader.ParseRows(text, ';').Select(r => r.Select(c => c.Trim()).ToList()).ToList();
        var headerIndex = rows.FindIndex(r =>
            r.Contains("Datum", StringComparer.OrdinalIgnoreCase) && r.Contains("Objem", StringComparer.OrdinalIgnoreCase)
            && (r.Contains("ID pohybu", StringComparer.OrdinalIgnoreCase) || r.Contains("ID operace", StringComparer.OrdinalIgnoreCase)));
        if (headerIndex < 0) return null;

        var header = rows[headerIndex];
        int Column(string name) => header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        var id = Math.Max(Column("ID pohybu"), Column("ID operace"));
        var date = Column("Datum");
        var amount = Column("Objem");
        var counterAccount = Column("Protiúčet");
        var counterName = Column("Název protiúčtu");
        var counterBank = Column("Kód banky");
        var ks = Column("KS");
        var vs = Column("VS");
        var ss = Column("SS");
        var userId = Column("Uživatelská identifikace");
        var message = Column("Zpráva pro příjemce");
        var type = Column("Typ");
        var comment = Column("Komentář");

        var info = rows.Take(headerIndex)
            .Where(r => r.Count >= 2 && r[0].Length > 0)
            .GroupBy(r => r[0], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First()[1], StringComparer.OrdinalIgnoreCase);
        var account = info.TryGetValue("accountId", out var accountId) && accountId.Length > 0
            ? DomesticAccount(accountId, info.GetValueOrDefault("bankId") is { Length: 4 } bankId ? bankId : "2010")
            : info.TryGetValue("iban", out var iban) && iban.Length > 0 ? IbanText(iban) : null;

        var lines = new List<BankStatementLine>();
        foreach (var row in rows.Skip(headerIndex + 1))
        {
            string Cell(int column) => column >= 0 && column < row.Count ? row[column] : "";
            var lineDate = DottedDate(Cell(date));
            var value = ParseAmount(Cell(amount));
            if (lineDate == null || value == null) continue;

            var name = Text(Cell(counterName));
            var description = Join(name, Cell(message), Cell(userId));
            if (description.Length == 0) description = Join(Cell(type), Cell(comment));

            var other = Cell(counterAccount);
            var line = NewLine(lineDate.Value, value.Value, description, lines.Count);
            line.CounterpartyName = name;
            line.CounterpartyAccount = other.Length == 0 ? null
                : IbanPattern().IsMatch(other.Replace(" ", "")) ? IbanText(other)
                : DomesticAccount(other, Cell(counterBank) is { Length: 4 } code ? code : null);
            line.VariableSymbol = Symbol(Cell(vs));
            line.ConstantSymbol = ConstantSymbol(Cell(ks));
            line.SpecificSymbol = Symbol(Cell(ss));
            line.RawReference = Cell(id);
            lines.Add(line);
        }

        return new CzechStatement(CzechStatementFormat.FioCsv, "2010", account, lines);
    }

    /// <summary>Komerční banka's CSV from MojeBanka Business: no row of column names, and 27 fields on every row, the first 13 of them the account's details for that day. Null when the text is not that layout.</summary>
    internal static CzechStatement? ReadKbCsv(string text)
    {
        var rows = CsvReader.ParseRows(text, ';')
            .Where(r => r.Any(c => c.Trim().Length > 0))
            .Select(r => r.Select(c => c.Trim()).ToArray())
            .ToList();
        if (rows.Count == 0 || !rows.All(IsKbRow)) return null;

        var lines = new List<BankStatementLine>();
        foreach (var row in rows)
        {
            string Cell(int index) => index < row.Length ? row[index] : "";
            // A day with no movement has only the account's details and no amount.
            var amount = KbAmount(Cell(18));
            var date = DottedDate(Cell(5)) ?? DottedDate(Cell(13));
            if (amount == null || date == null) continue;

            var name = Text(Cell(17));
            var description = Join(name, Cell(25), Cell(26), Cell(24));
            if (description.Length == 0) description = Join(Cell(23));

            var line = NewLine(date.Value, amount.Value, description, lines.Count);
            line.CounterpartyName = name;
            line.CounterpartyAccount = Cell(15).Any(c => c is >= '1' and <= '9')
                ? DomesticAccount(Cell(15), Cell(16) is { Length: 4 } code ? code : null)
                : null;
            line.VariableSymbol = Symbol(Cell(19));
            line.ConstantSymbol = ConstantSymbol(Cell(20));
            line.SpecificSymbol = Symbol(Cell(21));
            line.RawReference = Cell(22);
            lines.Add(line);
        }

        return new CzechStatement(CzechStatementFormat.KbCsv, "0100", DomesticAccount(rows[0][1], "0100"), lines);
    }

    private static bool IsKbRow(string[] row) =>
        row.Length >= 13
        && DottedDate(row[0]) != null
        && KbAccount().IsMatch(row[1])
        && CurrencyCode().IsMatch(row[2])
        && IbanPattern().IsMatch(row[3].Replace(" ", ""))
        && row[3].StartsWith("CZ", StringComparison.OrdinalIgnoreCase);

    /// <summary>A KB amount: as written when it has a decimal mark, and otherwise digits whose last two are the haléře, as the layout's 9(13)V9(2) means.</summary>
    private static decimal? KbAmount(string value)
    {
        var compact = value.Replace(" ", "");
        if (compact.Length == 0) return null;
        var negative = compact.StartsWith('-') || compact.EndsWith('-');
        compact = compact.Trim('-', '+');
        if (compact.Contains(',') || compact.Contains('.'))
            return ParseAmount(compact) is { } amount ? negative ? -amount : amount : null;
        if (compact.Length == 0 || !compact.All(char.IsAsciiDigit)) return null;
        var halere = decimal.Parse(compact, CultureInfo.InvariantCulture) / 100m;
        return negative ? -halere : halere;
    }

    private static DateTime? DottedDate(string value) =>
        DateTime.TryParseExact(value.Trim(), ["dd.MM.yyyy", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    [GeneratedRegex(@"^(\d{1,6}-)?\d{2,10}$")]
    private static partial Regex KbAccount();

    [GeneratedRegex(@"^[A-Z]{3}$")]
    private static partial Regex CurrencyCode();

    [GeneratedRegex(@"^[A-Z]{2}\d{2}[A-Z0-9]{11,30}$", RegexOptions.IgnoreCase)]
    private static partial Regex IbanPattern();
}
