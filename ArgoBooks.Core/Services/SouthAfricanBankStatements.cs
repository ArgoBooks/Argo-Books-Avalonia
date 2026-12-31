using System.Globalization;
using System.Text.RegularExpressions;
using static ArgoBooks.Core.Services.BankStatementImportService;

namespace ArgoBooks.Core.Services;

/// <summary>Statement downloads from South Africa's main banks that finding the columns by name reads wrongly or not at all, put into the columns <see cref="BankStatementImportService"/> reads. Each layout and where it comes from is listed in docs/sources/za-statements/_manifest.md.</summary>
internal static partial class SouthAfricanBankStatements
{
    /// <summary>A statement in the reader's own column names.</summary>
    /// <param name="FeesCharged">Whether the fee column's fees come off the balance on their own row when the balances do not show it either way.</param>
    internal sealed record Table(List<string> Headers, List<List<object?>> Rows, bool FeesCharged = false);

    /// <summary>The file's rows, account details included, read as one of the banks' layouts, or null when they are none of them.</summary>
    public static Table? Read(List<List<object?>> rows) =>
        StandardBankRecords(rows) ?? FnbNumbered(rows) ?? Capitec(rows) ?? NedbankEnquiry(rows);

    /// <summary>Standard Bank's Internet Banking download: ACC-NO, OPEN, HIST and CLOSE records with no column names. A HIST record holds the date, an empty field, the amount, the description and the other party.</summary>
    private static Table? StandardBankRecords(List<List<object?>> rows)
    {
        var records = rows
            .Where(r => r.Count >= 5 && Text(r, 0).Equals("HIST", StringComparison.OrdinalIgnoreCase) && EightDigitDate().IsMatch(Text(r, 1)))
            .ToList();
        if (records.Count == 0) return null;

        return new Table(
            [ColDate, ColAmount, ColDescription, ColReference],
            records.Select(r => new List<object?> { Text(r, 1), At(r, 3), Join(Text(r, 4), Text(r, 5)), Text(r, 5) }).ToList());
    }

    /// <summary>FNB's numbered download: each row starts with its record type, the values sit in single quotes, and the description is split over three columns. Its accrued charges are charged later on a line of their own.</summary>
    private static Table? FnbNumbered(List<List<object?>> rows)
    {
        var headerIndex = rows.FindIndex(r => RecordType().IsMatch(Text(r, 0)) && r.Skip(1).Any(c => Text(c).Equals("'Date'", StringComparison.OrdinalIgnoreCase)));
        if (headerIndex < 0) return null;

        var header = FnbCells(rows[headerIndex]);
        var date = header.FindIndex(h => h.Equals("Date", StringComparison.OrdinalIgnoreCase));
        var amount = header.FindIndex(h => h.Equals("Amount", StringComparison.OrdinalIgnoreCase));
        var balance = header.FindIndex(h => h.Equals("Balance", StringComparison.OrdinalIgnoreCase));
        var descriptions = Enumerable.Range(0, header.Count).Where(i => header[i].StartsWith("Description", StringComparison.OrdinalIgnoreCase)).ToList();
        if (date < 0 || amount < 0) return null;

        var data = rows.Skip(headerIndex + 1)
            .Where(r => RecordType().IsMatch(Text(r, 0)))
            .Select(FnbCells)
            .Select(c => new List<object?>
            {
                CellAt(c, date), Join([.. descriptions.Select(i => CellAt(c, i))]), CellAt(c, amount), balance < 0 ? null : CellAt(c, balance)
            })
            .ToList();
        return new Table([ColDate, ColDescription, ColAmount, ColBalance], data);
    }

    /// <summary>A numbered row's values without the record type in front or the quotes around them, joined back up where a comma inside the quotes split one value in two.</summary>
    private static List<string> FnbCells(List<object?> row)
    {
        var cells = new List<string>();
        string? open = null;
        foreach (var cell in row.Skip(1).Select(c => Text(c)))
        {
            if (open != null)
            {
                open += ", " + cell;
                if (!cell.EndsWith('\'')) continue;
                cells.Add(Unquote(open));
                open = null;
            }
            else if (cell.StartsWith('\'') && (cell.Length == 1 || !cell.EndsWith('\'')))
                open = cell;
            else
                cells.Add(Unquote(cell));
        }
        if (open != null) cells.Add(Unquote(open));
        return cells;

        static string Unquote(string value) =>
            value.Length >= 2 && value[0] == '\'' && value[^1] == '\'' ? value[1..^1].Trim() : value.Trim('\'').Trim();
    }

    /// <summary>Capitec's downloads. The personal one splits money in, money out and the fee into columns of their own. The business one puts the kind of payment in Description, the other party in Reference and the fee in Fees, with rows of their own for charges such as the monthly service fee. Capitec takes a fee off the balance with its row.</summary>
    private static Table? Capitec(List<List<object?>> rows)
    {
        for (var i = 0; i < Math.Min(rows.Count, HeaderSearchRows); i++)
        {
            var names = rows[i].Select(c => Text(c).ToLowerInvariant()).ToList();
            var data = rows.Skip(i + 1).ToList();
            // Capitec's statements label money columns with the currency or a note mark, as in "Money In (R)" and "Fee*", so only the start of a name is matched.
            int Named(string start) => names.FindIndex(n => n.StartsWith(start, StringComparison.Ordinal));

            var posted = Named("posting date");
            var moneyIn = Named("money in");
            var moneyOut = Named("money out");
            if (posted >= 0 && moneyIn >= 0 && moneyOut >= 0)
            {
                var description = Named("description");
                var original = Named("original description");
                var fee = Named("fee");
                var balance = Named("balance");
                return new Table(
                    [ColDate, ColDescription, ColCredit, ColDebit, ColFee, ColBalance],
                    data.Select(r => new List<object?>
                    {
                        At(r, posted), Text(r, description) is { Length: > 0 } shown ? shown : Text(r, original),
                        At(r, moneyIn), At(r, moneyOut), At(r, fee), At(r, balance)
                    }).ToList(),
                    FeesCharged: true);
            }

            if (new[] { "account", "date", "description", "reference", "amount", "fees", "balance" }.All(names.Contains))
            {
                var date = names.IndexOf("date");
                var description = names.IndexOf("description");
                var reference = names.IndexOf("reference");
                var amount = names.IndexOf("amount");
                var fees = names.IndexOf("fees");
                var balance = names.IndexOf("balance");
                return new Table(
                    [ColDate, ColDescription, ColReference, ColAmount, ColFee, ColBalance],
                    data.Select(r => new List<object?>
                    {
                        At(r, date), Join(Text(r, description), Text(r, reference)), Text(r, reference), At(r, amount), At(r, fees), At(r, balance)
                    }).ToList(),
                    FeesCharged: true);
            }
        }

        return null;
    }

    /// <summary>Nedbank's Statement Enquiry download: account details, then rows with no column names of their own holding the date (01Mar2025), the description, the amount and the balance.</summary>
    private static Table? NedbankEnquiry(List<List<object?>> rows)
    {
        var enquiry = rows.Take(10).Any(r => Text(r, 0).StartsWith("Statement Enquiry", StringComparison.OrdinalIgnoreCase));
        bool IsDated(List<object?> r) => r.Count >= 3 && (NedbankDate().IsMatch(Text(r, 0)) || (enquiry && At(r, 0) is DateTime));

        var first = rows.FindIndex(IsDated);
        if (first < 0 || rows.Take(first).Any(r => IsHeaderRow(r.Select(c => Text(c)))))
            return null;

        var data = rows.Skip(first)
            .Where(r => IsDated(r) && !BalanceOnly(Text(r, 1)))
            .Select(r => new List<object?> { At(r, 0), Text(r, 1), At(r, 2), At(r, 3) })
            .ToList();
        return new Table([ColDate, ColDescription, ColAmount, ColBalance], data);
    }

    /// <summary>A row that only carries the balance from one statement to the next.</summary>
    private static bool BalanceOnly(string description) =>
        description.Trim().ToUpperInvariant() is "BROUGHT FORWARD" or "CARRIED FORWARD" or "OPENING BALANCE" or "CLOSING BALANCE"
            or "BALANCE BROUGHT FORWARD" or "BALANCE CARRIED FORWARD" or "PROVISIONAL STATEMENT";

    private static object? At(List<object?> row, int index) => index >= 0 && index < row.Count ? row[index] : null;

    private static string? CellAt(List<string> cells, int index) => index >= 0 && index < cells.Count ? cells[index] : null;

    private static string Text(List<object?> row, int index) => Text(At(row, index));

    private static string Text(object? cell) => cell switch
    {
        null => "",
        DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => cell.ToString()?.Trim() ?? ""
    };

    private static string Join(params string?[] parts) =>
        string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    [GeneratedRegex(@"^\d{8}$")]
    private static partial Regex EightDigitDate();

    [GeneratedRegex(@"^\d{1,2}$")]
    private static partial Regex RecordType();

    [GeneratedRegex(@"^\d{1,2}[A-Za-z]{3}\d{4}$")]
    private static partial Regex NedbankDate();
}
