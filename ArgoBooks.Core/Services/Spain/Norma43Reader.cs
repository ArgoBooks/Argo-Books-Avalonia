using System.Globalization;
using System.Text;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;

namespace ArgoBooks.Core.Services.Spain;

/// <summary>One account's statement from a Norma 43 file, with the balances its header and footer give.</summary>
public sealed record Norma43Statement(
    string Entity, string Office, string Account, DateTime From, DateTime To, decimal OpeningBalance, decimal ClosingBalance,
    string Currency, string Holder, List<BankStatementLine> Lines)
{
    /// <summary>The account as Spanish banks print it: entity, office, then the ten-digit number.</summary>
    public string AccountText => $"{Entity} {Office} {Account}";

    /// <summary>True when the opening balance plus the movements comes to the closing balance the bank wrote, so no line was lost.</summary>
    public bool Balances => OpeningBalance + Lines.Sum(l => l.Amount) == ClosingBalance;
}

/// <summary>A Norma 43 file that can't be imported: a line in it is garbled, or it holds more than one account, which Bank Matching can't tell apart.</summary>
public sealed class Norma43FileException(string fileName, Exception innerException, IReadOnlyList<string>? accounts = null)
    : UnreadableStatementFileException(fileName, innerException)
{
    /// <summary>The accounts the file holds when there is more than one, otherwise empty.</summary>
    public IReadOnlyList<string> Accounts { get; } = accounts ?? [];
}

/// <summary>Reads Norma 43 (AEB Cuaderno 43): the fixed 80-character records every Spanish bank offers for downloading an account's movements.</summary>
public static class Norma43Reader
{
    /// <summary>The extensions banks save Norma 43 under; a .txt file is read as Norma 43 only when its records say so.</summary>
    public static readonly string[] Extensions = [".n43", ".q43", ".aeb", ".c43", ".csb"];

    // Cuaderno 43 files are MS-DOS text in code page 850, where character 165 is Ñ.
    private static readonly Encoding Dos850 = CodePagesEncodingProvider.Instance.GetEncoding(850)!;

    private static readonly Dictionary<string, string> Currencies = new(StringComparer.Ordinal)
    {
        ["978"] = "EUR", ["840"] = "USD", ["826"] = "GBP", ["756"] = "CHF", ["124"] = "CAD", ["392"] = "JPY"
    };

    /// <summary>The extensions the file pickers offer, which stay out while Spain is switched off.</summary>
    public static IEnumerable<string> OfferedExtensions => SpainRelease.Ready ? Extensions : [];

    public static bool IsNorma43File(string? path)
    {
        if (!SpainRelease.Ready)
            return false;
        var extension = Path.GetExtension(path ?? "").ToLowerInvariant();
        if (Extensions.Contains(extension))
            return true;
        if (extension != ".txt" || path == null || !File.Exists(path))
            return false;
        using var reader = new StreamReader(path, Dos850);
        return reader.ReadLine() is { } first && IsHeader(first);
    }

    /// <summary>Every statement in the file, all for one account, or an empty list when it holds none.</summary>
    /// <exception cref="UnreadableStatementFileException">The file can't be read, a figure or date in it is garbled, or it holds more than one account.</exception>
    public static List<Norma43Statement> Read(string path)
    {
        List<Norma43Statement> statements;
        try
        {
            statements = Parse(File.ReadAllText(path, Dos850));
        }
        catch (Exception ex) when (ex is FormatException or OverflowException)
        {
            throw new Norma43FileException(Path.GetFileName(path), ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UnreadableStatementFileException(Path.GetFileName(path), ex);
        }
        var accounts = statements.Select(s => s.AccountText).Distinct().ToList();
        if (accounts.Count > 1)
            throw new Norma43FileException(Path.GetFileName(path), new InvalidDataException($"The file holds {accounts.Count} accounts."), accounts);
        return statements;
    }

    public static List<Norma43Statement> Parse(string text)
    {
        var statements = new List<Norma43Statement>();
        string[]? header = null;
        decimal opening = 0;
        var lines = new List<BankStatementLine>();
        BankStatementLine? current = null;

        foreach (var raw in text.Split('\n'))
        {
            var record = raw.TrimEnd('\r').PadRight(80);
            switch (record[..2])
            {
                case "11":
                    header = [record[2..6], record[6..10], record[10..20], record[20..26], record[26..32], Currency(record[47..50]), record[51..77].Trim()];
                    opening = Signed(record[32], record[33..47]);
                    lines = [];
                    current = null;
                    break;
                case "22" when header != null:
                    current = new BankStatementLine
                    {
                        Id = Guid.NewGuid().ToString("N"),
                        Date = Date(record[10..16]),
                        Amount = record[27] == '1' ? -Amount(record[28..42]) : Amount(record[28..42]),
                        Description = record[64..80].Trim(),
                        RawReference = record[52..64].Trim() is { Length: > 0 } reference ? reference : record[42..52].Trim().TrimStart('0'),
                        // A transfer's first reference usually carries the invoice number, which Bank Matching reads as it reads a Czech variable symbol.
                        VariableSymbol = Czech.QrPlatba.VariableSymbol(record[52..64].Trim()),
                        MatchStatus = BankLineMatchStatus.Unmatched,
                        SourceRowIndex = lines.Count
                    };
                    lines.Add(current);
                    break;
                case "23" when current != null:
                    current.Description = string.Join(" ", new[] { Concept(record[4..42]), Concept(record[42..80]), current.Description }
                        .Where(part => part.Length > 0).Distinct());
                    break;
                case "33" when header != null:
                    statements.Add(new Norma43Statement(header[0], header[1], header[2], Date(header[3]), Date(header[4]), opening,
                        Signed(record[58], record[59..73]), header[5], header[6], lines));
                    header = null;
                    current = null;
                    break;
            }
        }
        return statements;
    }

    private static bool IsHeader(string line) => line.Length >= 80 && line.StartsWith("11", StringComparison.Ordinal) && line[2..32].All(char.IsAsciiDigit);

    private static string Concept(string text) => string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static decimal Amount(string digits) => long.Parse(digits, CultureInfo.InvariantCulture) / 100m;

    // A balance is 1 when the account is overdrawn (deudor) and 2 when it is in credit (acreedor).
    private static decimal Signed(char sign, string digits) => sign == '1' ? -Amount(digits) : Amount(digits);

    private static DateTime Date(string yymmdd) =>
        DateTime.ParseExact(yymmdd, "yyMMdd", CultureInfo.InvariantCulture);

    private static string Currency(string code) => Currencies.GetValueOrDefault(code, code);
}
