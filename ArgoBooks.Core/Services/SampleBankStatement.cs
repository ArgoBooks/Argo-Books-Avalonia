using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.BankMatching;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// A bank statement for the sample company, made from its own records so the lines match them.
/// Someone exploring the sample has no statement of their own to try Bank Matching with, and the
/// sample's dates move every day, so a fixed file would match nothing.
/// </summary>
public static class SampleBankStatement
{
    /// <summary>The statement's lines, and the record each line was made from where that record has a twin.</summary>
    public sealed record Statement(List<BankStatementLine> Lines, IReadOnlyDictionary<string, BookRecordRef> SourcesOfTwins);

    /// <summary>
    /// Covers the whole sample rather than a month, because Bank Matching lists every unmatched
    /// record in the books as possibly missing from the statement.
    /// </summary>
    public static Statement Build(CompanyData data, DateTime today)
    {
        var end = today.Date;
        var options = new BankMatchingOptions();

        // Money that hasn't moved yet can't be on a bank statement.
        var unpaid = data.Revenues.Where(r => !RevenueAggregator.IsCollected(r)).Select(r => r.Id)
            .Concat(data.Expenses.Where(e => !e.IsPaid).Select(e => e.Id))
            .ToHashSet(StringComparer.Ordinal);

        var records = new BankMatchingService()
            .GetBookRecordsWithStatus(data, options)
            .Where(r => !r.IsMatched && r.Record.Amount != 0m && !unpaid.Contains(r.Record.Id) && r.Record.Date.Date <= end)
            .Select(r => r.Record)
            .OrderBy(r => r.Date)
            .ToList();

        // The newest record hasn't reached the bank yet, so one record is left waiting on the statement.
        var cleared = records.Take(Math.Max(0, records.Count - 1)).ToList();

        var twins = cleared
            .Where(r => cleared.Any(o => !ReferenceEquals(o, r) && o.Type == r.Type && o.Amount == r.Amount
                                         && Math.Abs((o.Date.Date - r.Date.Date).TotalDays) <= options.DateWindowDays))
            .ToHashSet();

        // One purchase shows as the bank's own code and posts late, so it is offered as a match to confirm.
        var wages = data.PayRuns.SelectMany(r => r.Lines.Select(l => l.ExpenseId).Append(r.CraRemittanceExpenseId).Append(r.QuebecRemittanceExpenseId))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var coded = cleared.LastOrDefault(r => r.Amount < 0 && !twins.Contains(r) && !wages.Contains(r.Id));

        var lines = new List<BankStatementLine>();
        var sources = new Dictionary<string, BookRecordRef>(StringComparer.Ordinal);
        foreach (var record in cleared)
        {
            var isCoded = ReferenceEquals(record, coded);
            var delay = record.Amount > 0 ? 0 : isCoded ? 2 : 1;
            var posted = record.Date.Date.AddDays(delay);
            var line = Line(
                posted > end ? end : posted,
                isCoded ? "POS PURCHASE 4471" : BankText(record.Description),
                record.Amount);
            lines.Add(line);
            if (twins.Contains(record))
                sources[line.Id] = record;
        }

        // Charges missing from the books, which is what Bank Matching finds.
        lines.Add(Line(end.AddDays(-12), "STAPLES STORE 1243", -46.80m));
        lines.Add(Line(end, "MONTHLY ACCOUNT FEE", -14.95m));

        return new Statement([.. lines.OrderBy(l => l.Date)], sources);
    }

    /// <summary>
    /// Pairs each line made from a record with a twin, such as two sales of one product on one day,
    /// with the record it was made from. Bank Matching rightly asks rather than choose between
    /// records that fit a line equally, and the sample is meant to show it matching.
    /// </summary>
    public static void PairTwins(IEnumerable<BankStatementLine> lines, Statement statement, CompanyData data)
    {
        var matcher = new BankMatchingService();
        foreach (var line in lines)
        {
            if (!statement.SourcesOfTwins.TryGetValue(line.Id, out var record)) continue;
            matcher.ConfirmMatch(line, new BankMatchCandidate
            {
                LineId = line.Id,
                RecordType = record.Type,
                RecordId = record.Id,
                RecordDescription = record.Description,
                RecordDate = record.Date,
                RecordAmount = record.Amount,
                Confidence = 1.0
            }, data);
        }
    }

    /// <summary>
    /// A few purchases and sales the sample's books don't have yet, for the Expenses and Revenue
    /// import, which turns statement lines into new records. Each line names one of the sample's own
    /// suppliers or customers and one of its products, so the import fills in every line from those
    /// names and the AI is never asked.
    /// </summary>
    public static List<BankStatementLine> BuildUnrecorded(CompanyData data, DateTime today)
    {
        var end = today.Date;
        var lines = new List<BankStatementLine>();
        var expenseProducts = data.Products.Where(p => p.Type == CategoryType.Expense).ToList();
        var revenueProducts = data.Products.Where(p => p.Type == CategoryType.Revenue).ToList();
        var supplierNames = data.Suppliers.Select(s => s.Name).ToList();
        var customerNames = data.Customers.Select(c => c.Name).ToList();

        var purchases = 0;
        var suppliersUsed = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < expenseProducts.Count && purchases < 4 && data.Suppliers.Count > 0; i++)
        {
            var product = expenseProducts[i];
            var supplier = data.Suppliers.FirstOrDefault(s => s.Id == product.SupplierId) ?? data.Suppliers[i % data.Suppliers.Count];
            if (suppliersUsed.Contains(supplier.Id))
                continue;
            var description = $"{supplier.Name} {product.Name}".ToUpperInvariant();
            var amount = LastPrice(data.Expenses, product.Id);
            if (amount <= 0 || !NamesOnly(description, product.Name, expenseProducts.Select(p => p.Name))
                            || !NamesOnly(description, supplier.Name, supplierNames))
                continue;
            purchases++;
            suppliersUsed.Add(supplier.Id);
            lines.Add(Line(end.AddDays(-2 * purchases + 1), description, -amount));
        }

        var sales = 0;
        for (var i = 0; i < revenueProducts.Count && sales < 2 && data.Customers.Count > 0; i++)
        {
            var product = revenueProducts[i];
            var customer = data.Customers[(i + sales) % data.Customers.Count];
            var description = $"{customer.Name} {product.Name}".ToUpperInvariant();
            var amount = LastPrice(data.Revenues, product.Id);
            if (amount <= 0 || !NamesOnly(description, product.Name, revenueProducts.Select(p => p.Name))
                            || !NamesOnly(description, customer.Name, customerNames))
                continue;
            sales++;
            lines.Add(Line(end.AddDays(-2 * sales), description, amount));
        }

        return [.. lines.OrderBy(l => l.Date)];
    }

    /// <summary>The price a product was last bought or sold at, since the sample's products carry no price of their own.</summary>
    private static decimal LastPrice(IEnumerable<Transaction> records, string productId) =>
        records.OrderByDescending(r => r.Date)
            .SelectMany(r => r.LineItems)
            .FirstOrDefault(li => li.ProductId == productId && li.UnitPrice > 0)?.UnitPrice ?? 0m;

    /// <summary>True when <paramref name="name"/> is the only one of <paramref name="names"/> the import would find in the line, as it matches them.</summary>
    private static bool NamesOnly(string description, string name, IEnumerable<string> names)
    {
        var text = MerchantNormalizer.Normalize(description);
        var wanted = MerchantNormalizer.Normalize(name);
        return wanted.Length >= 3 && text.Contains(wanted, StringComparison.Ordinal)
            && names.Select(MerchantNormalizer.Normalize)
                .Count(n => n.Length >= 3 && text.Contains(n, StringComparison.Ordinal)) == 1;
    }

    private static BankStatementLine Line(DateTime date, string description, decimal amount) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Date = date,
        Description = description,
        Amount = amount,
        Debit = amount < 0 ? -amount : null,
        Credit = amount > 0 ? amount : null
    };

    private static string BankText(string description)
    {
        var text = description.Trim().ToUpperInvariant();
        return text.Length <= 40 ? text : text[..40].TrimEnd();
    }
}
