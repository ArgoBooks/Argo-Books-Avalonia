using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Utilities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>A receipt numbered and printed, not yet added to the books.</summary>
public sealed record IssuedDocument(DonationReceipt Receipt, ReceiptRow Row, byte[] Pdf, string FileName);

/// <summary>Issues a nonprofit's donor documents: numbers them in one unbroken series, prints each in its country's form, keeps a copy with the books, and cancels one that has to be replaced.</summary>
public static partial class NonprofitIssuing
{
    /// <summary>The folder in the company file that keeps a copy of every document issued.</summary>
    public const string Folder = "donation_receipts";

    /// <summary>The name a receipt's kept copy is stored under.</summary>
    public static string StoredName(string number) => SafeFileName.Create(number, "receipt") + ".pdf";

    /// <summary>The first number from the setup's next number on that no receipt has used, so a number is never given twice.</summary>
    public static int NextFree(NonprofitSetup setup, NonprofitBooks books)
    {
        var used = books.Receipts.Select(r => r.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var next = Math.Max(1, setup.NextReceiptNumber);
        while (used.Contains(NonprofitDocuments.NumberFor(setup, next)))
            next++;
        return next;
    }

    /// <summary>Numbers and prints each row without recording anything, so a failure part way leaves the books as they were.</summary>
    public static List<IssuedDocument> Prepare(CompanyData data, IReadOnlyList<ReceiptRow> rows, int year, DateTime issuedOn, byte[]? signature,
        ITranslationProvider? t = null, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        t ??= DefaultTranslationProvider.Instance;
        var setup = data.Settings.Company.Nonprofit ?? new NonprofitSetup();
        var books = data.Nonprofit ?? new NonprofitBooks();
        var rules = NonprofitCountries.For(data);
        var issuer = ReceiptIssuer.From(data.Settings, signature);
        var language = rules.ReceiptLanguageOf(data.Settings.Company);
        var used = books.Receipts.Select(r => r.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var next = Math.Max(1, setup.NextReceiptNumber);

        var documents = new List<IssuedDocument>();
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string number;
            do
                number = NonprofitDocuments.NumberFor(setup, next++);
            while (!used.Add(number));

            var receipt = NonprofitDocuments.Draft(row, number, issuedOn);
            receipt.ReplacesNumber = Replaces(books, row);
            var issuedRow = row with { Receipt = receipt, State = ReceiptState.Issued };
            var print = new ReceiptPrint(data, issuedRow, year, issuer, receipt, language, t);
            documents.Add(new IssuedDocument(receipt, issuedRow, rules.Print(print), rules.FileName(print)));
            progress?.Report(documents.Count);
        }
        return documents;
    }

    /// <summary>Adds the prepared receipts to the books and moves the setup's next number past them.</summary>
    public static void Record(CompanyData data, IEnumerable<IssuedDocument> documents)
    {
        var setup = data.Settings.Company.Nonprofit ??= new NonprofitSetup();
        var books = data.Nonprofit ??= new NonprofitBooks();
        foreach (var document in documents)
            books.Receipts.Add(document.Receipt);
        setup.NextReceiptNumber = NextFree(setup, books);
    }

    /// <summary>The number of the cancelled receipt a row takes the place of: one for the same donor and gifts that nothing has replaced yet.</summary>
    public static string? Replaces(NonprofitBooks books, ReceiptRow row)
    {
        var gifts = row.Gifts.Select(g => g.Id).ToHashSet();
        var replaced = books.Receipts.Where(r => r.ReplacesNumber != null).Select(r => r.ReplacesNumber!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return books.Receipts
            .Where(r => r.CancelledOn != null && r.DonorId == row.Donor.Id && !replaced.Contains(r.Number) && r.RevenueIds.Any(gifts.Contains))
            .OrderByDescending(r => r.CancelledOn)
            .FirstOrDefault()?.Number;
    }

    /// <summary>Marks a receipt cancelled; it keeps its number, and its gifts are free for the replacement.</summary>
    public static void Cancel(DonationReceipt receipt, DateTime on) => receipt.CancelledOn = on;

    /// <summary>The receipts going by post in one PDF, one after another, to print in one go.</summary>
    public static byte[] PrintBatch(IReadOnlyList<byte[]> pdfs)
    {
        ArgumentNullException.ThrowIfNull(pdfs);
        if (pdfs.Count == 0)
            throw new ArgumentException("There are no receipts to print.", nameof(pdfs));
        if (pdfs.Count == 1)
            return pdfs[0];

        return WithTempFolder(folder =>
        {
            var paths = pdfs.Select((pdf, i) =>
            {
                var path = Path.Combine(folder, $"{i:00000}.pdf");
                File.WriteAllBytes(path, pdf);
                return path;
            }).ToList();
            var output = Path.Combine(folder, "batch.pdf");
            var operation = DocumentOperation.LoadFile(paths[0]);
            foreach (var path in paths.Skip(1))
                operation = operation.MergeFile(path);
            operation.Save(output);
            return File.ReadAllBytes(output);
        });
    }

    /// <summary>The kept copy of a receipt with a stamp across every page, as the copy of a cancelled receipt is kept.</summary>
    public static byte[] MarkCancelled(byte[] pdf, string stamp)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        QuestPdfSetup.Apply();
        return WithTempFolder(folder =>
        {
            var input = Path.Combine(folder, "receipt.pdf");
            var overlay = Path.Combine(folder, "stamp.pdf");
            var output = Path.Combine(folder, "cancelled.pdf");
            File.WriteAllBytes(input, pdf);
            var (width, height) = PageSizeOf(pdf);
            Document.Create(container => container.Page(page =>
            {
                page.Size(width, height, Unit.Point);
                page.PageColor(Colors.Transparent);
                page.Content().AlignCenter().AlignMiddle().Rotate(-30)
                    .Border(4).BorderColor("#B91C1C").PaddingHorizontal(24).PaddingVertical(8)
                    .Text(stamp.ToUpperInvariant()).FontSize(64).Bold().FontColor("#B91C1C");
            })).GeneratePdf(overlay);
            DocumentOperation.LoadFile(input)
                .OverlayFile(new DocumentOperation.LayerConfiguration { FilePath = overlay, SourcePages = "1", RepeatSourcePages = "1" })
                .Save(output);
            return File.ReadAllBytes(output);
        });
    }

    /// <summary>The size of a PDF's first page in points, read from its media box, or US Letter when none can be read.</summary>
    public static (float Width, float Height) PageSizeOf(byte[] pdf)
    {
        var box = MediaBox().Match(System.Text.Encoding.Latin1.GetString(pdf));
        if (box.Success
            && float.TryParse(box.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var left)
            && float.TryParse(box.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var bottom)
            && float.TryParse(box.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var right)
            && float.TryParse(box.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var top)
            && right - left > 0 && top - bottom > 0)
            return (right - left, top - bottom);
        return (PageSizes.Letter.Width, PageSizes.Letter.Height);
    }

    [GeneratedRegex(@"/MediaBox\s*\[\s*(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)\s*\]")]
    private static partial Regex MediaBox();

    private static byte[] WithTempFolder(Func<string, byte[]> work)
    {
        var folder = Path.Combine(Path.GetTempPath(), "ArgoBooks-Receipts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            return work(folder);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A temporary file another program still holds is left for Windows to clear.
            }
        }
    }
}
