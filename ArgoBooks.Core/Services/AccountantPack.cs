using System.Globalization;
using System.IO.Compression;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Models.Transactions;

namespace ArgoBooks.Core.Services;

/// <summary>
/// What goes into the year-end pack a business sends its accountant: the accounting statements as
/// PDFs, every transaction in a spreadsheet, and the receipts behind them. The files themselves come
/// from the existing report and spreadsheet exports; this decides what is included and bundles it.
/// </summary>
public static class AccountantPack
{
    /// <summary>
    /// The most the emailed attachments may add up to, before base64. The website takes about 10 MB
    /// per request and base64 grows the payload by a third.
    /// </summary>
    public const long MaxEmailBytes = 7 * 1024 * 1024;

    public const string AccountantPageUrl = "https://argorobots.com/affiliates/accountants/?source=loop-accountant-pack";

    public const string DownloadUrl = "https://argorobots.com/downloads/?source=accountant-pack";

    public const string TransactionsFileName = "Transactions.xlsx";

    /// <summary>The email takes only PDF, Excel and zip files, so the company file is emailed inside this zip.</summary>
    public const string CompanyFileZipName = "Company file.zip";

    /// <summary>A copy of the company file written for the pack, and whether it needs a password to open.</summary>
    public sealed record CompanyFileCopy(string EntryName, string FilePath, bool IsProtected);

    public static readonly IReadOnlyList<(string TemplateName, string FileName)> Reports =
    [
        (ReportTemplateFactory.TemplateNames.IncomeStatement, "Income Statement.pdf"),
        (ReportTemplateFactory.TemplateNames.BalanceSheet, "Balance Sheet.pdf"),
        (ReportTemplateFactory.TemplateNames.CashFlowStatement, "Cash Flow Statement.pdf"),
        (ReportTemplateFactory.TemplateNames.GeneralLedger, "General Ledger.pdf"),
        (ReportTemplateFactory.TemplateNames.TaxSummary, "Sales Tax Summary.pdf")
    ];

    public static readonly IReadOnlyList<string> TransactionSheets =
        ["Revenue", "Expenses", "Invoices", "Invoice Line Items", "Payments"];

    /// <summary>
    /// The receipts on expenses and revenue dated in the range, each with its name in the pack.
    /// Chosen by the transaction's date, which is the date the accountant books it on, and each
    /// receipt listed once even when two transactions share it.
    /// </summary>
    public static List<(string EntryName, Receipt Receipt)> ReceiptsInRange(CompanyData data, DateTime start, DateTime end)
    {
        var seen = new HashSet<string>();
        var result = new List<(string EntryName, Receipt Receipt)>();

        var transactions = data.Expenses.Cast<Transaction>().Select(t => (Txn: t, Kind: "Expense"))
            .Concat(data.Revenues.Select(t => (Txn: (Transaction)t, Kind: "Revenue")))
            .Where(x => x.Txn.Date.Date >= start.Date && x.Txn.Date.Date <= end.Date)
            .OrderBy(x => x.Txn.Date);

        foreach (var (t, kind) in transactions)
        {
            var receipts = data.ReceiptsFor(t, kind).Where(r => r.FileData is { Length: > 0 }).ToList();

            for (var i = 0; i < receipts.Count; i++)
            {
                if (!seen.Add(receipts[i].Id))
                    continue;

                // A record with several documents would otherwise write them all to one entry name.
                var suffix = receipts.Count > 1 ? $" ({i + 1})" : string.Empty;
                result.Add(($"Receipts/{t.Date:yyyy-MM-dd} {t.Id}{suffix}{Path.GetExtension(receipts[i].FileName)}", receipts[i]));
            }
        }

        return result;
    }

    /// <summary>
    /// Whether anything at all falls in the range, so an empty year is caught before it is sent
    /// as a set of blank statements.
    /// </summary>
    public static bool HasDataInRange(CompanyData data, DateTime start, DateTime end)
    {
        bool InRange(DateTime date) => date.Date >= start.Date && date.Date <= end.Date;

        return data.Expenses.Any(e => InRange(e.Date))
               || data.Revenues.Any(r => InRange(r.Date))
               || data.Invoices.Any(i => InRange(i.IssueDate))
               || data.Payments.Any(p => InRange(p.Date));
    }

    /// <summary>The number of bytes a base64 string decodes to, without decoding it.</summary>
    public static long DecodedSize(string base64)
    {
        var padding = base64.EndsWith("==", StringComparison.Ordinal) ? 2 : base64.EndsWith('=') ? 1 : 0;
        return base64.Length / 4L * 3 - padding;
    }

    /// <summary>"2025" for a calendar year, otherwise the two dates.</summary>
    public static string PeriodLabel(DateTime start, DateTime end) =>
        start.Year == end.Year && start is { Month: 1, Day: 1 } && end is { Month: 12, Day: 31 }
            ? start.Year.ToString(CultureInfo.InvariantCulture)
            : $"{start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} to {end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    public static string Readme(string companyName, string period, bool hasReports, bool hasTransactions, int receiptCount,
        CompanyFileCopy? companyFile = null)
    {
        var lines = new List<string> { $"{companyName}: books for {period}", "", "In this pack:" };
        if (hasReports)
            lines.Add("- Reports: Income Statement, Balance Sheet, Cash Flow Statement, General Ledger and Sales Tax Summary, as PDFs.");
        if (hasTransactions)
            lines.Add($"- {TransactionsFileName}: every revenue, expense, invoice and payment in the period, one sheet each.");
        if (receiptCount > 0)
            lines.Add($"- Receipts: {receiptCount} files, each named by its date and the transaction it belongs to.");
        if (companyFile != null)
            lines.AddRange(CompanyFileLines(companyName, companyFile));

        lines.Add("");
        lines.Add("Prepared in Argo Books, free accounting software for small businesses:");
        lines.Add(AccountantPageUrl);
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The note inside the emailed company file zip, since an email carries no pack README.</summary>
    public static string CompanyFileReadme(string companyName, CompanyFileCopy companyFile) =>
        string.Join(Environment.NewLine, [$"{companyName}: company file", "", .. CompanyFileLines(companyName, companyFile)]);

    private static IEnumerable<string> CompanyFileLines(string companyName, CompanyFileCopy companyFile)
    {
        yield return $"- {companyFile.EntryName}: the company file, with everything in the books. It opens in Argo Books, which is free from {DownloadUrl}";
        if (companyFile.IsProtected)
            yield return $"  It is password-protected. Ask {companyName} for the password.";
    }

    /// <summary>
    /// Writes a copy of the open company, named after it, through the backup export: the copy holds unsaved
    /// changes and keeps the password, and the open file, its saved state and its undo history stay as they are.
    /// </summary>
    public static async Task<CompanyFileCopy> WriteCompanyFileAsync(CompanyManager manager, string folder,
        CancellationToken cancellationToken = default)
    {
        var entryName = CompanyManager.ToCompanyFileNameWithExtension(manager.CurrentCompanyName ?? string.Empty);
        var path = Path.Combine(folder, entryName);
        await manager.ExportBackupAsync(path, cancellationToken);
        return new CompanyFileCopy(entryName, path, manager.IsEncrypted);
    }

    /// <summary>
    /// Writes the pack as a zip. Files already on disk are added from their paths, and receipts from
    /// the bytes stored in the company file.
    /// </summary>
    public static void WriteZip(Stream destination, IEnumerable<(string EntryName, string FilePath)> files,
        IEnumerable<(string EntryName, Receipt Receipt)> receipts, string? readme, CompanyFileCopy? companyFile = null)
    {
        using var archive = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);

        foreach (var (entryName, filePath) in files)
            archive.CreateEntryFromFile(filePath, entryName, CompressionLevel.Optimal);

        // The company file is compressed already, so compressing it again only costs time.
        if (companyFile != null)
            archive.CreateEntryFromFile(companyFile.FilePath, companyFile.EntryName, CompressionLevel.NoCompression);

        foreach (var (entryName, receipt) in receipts)
        {
            var bytes = Convert.FromBase64String(receipt.FileData!);
            using var stream = archive.CreateEntry(entryName, CompressionLevel.Optimal).Open();
            stream.Write(bytes, 0, bytes.Length);
        }

        if (readme != null)
        {
            using var writer = new StreamWriter(archive.CreateEntry("README.txt", CompressionLevel.Optimal).Open());
            writer.Write(readme);
        }
    }
}
