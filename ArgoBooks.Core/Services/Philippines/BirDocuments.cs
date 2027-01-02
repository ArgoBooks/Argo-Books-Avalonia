using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Philippines;

public enum BirBook
{
    GeneralJournal,
    GeneralLedger,
    SalesJournal,
    PurchaseJournal,
    CashReceiptsJournal,
    CashDisbursementsJournal
}

/// <summary>The books, audit trail and registration papers a Philippine CAS prints, always in English as BIR keeps them.</summary>
public static class BirDocuments
{
    public static readonly IReadOnlyList<BirBook> Books =
        [BirBook.GeneralJournal, BirBook.GeneralLedger, BirBook.SalesJournal, BirBook.PurchaseJournal, BirBook.CashReceiptsJournal, BirBook.CashDisbursementsJournal];

    public static string TitleOf(BirBook book) => book switch
    {
        BirBook.GeneralJournal => "General Journal",
        BirBook.GeneralLedger => "General Ledger",
        BirBook.SalesJournal => "Sales Journal",
        BirBook.PurchaseJournal => "Purchase Journal",
        BirBook.CashReceiptsJournal => "Cash Receipts Journal",
        _ => "Cash Disbursements Journal",
    };

    public static string Money(decimal amount) => amount == 0 ? "-" : amount.ToString("#,##0.00;(#,##0.00)", CultureInfo.InvariantCulture);

    private static string Day(DateTime date) => date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);

    /// <summary>"For the period January 1 to December 31, 2026", as the books head each page.</summary>
    public static string PeriodText(DateTime from, DateTime to) =>
        from.Year == to.Year
            ? $"For the period {from.ToString("MMMM d", CultureInfo.InvariantCulture)} to {to.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}"
            : $"For the period {from.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)} to {to.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}";

    /// <summary>How many lines a book has in the period, for the Books tab.</summary>
    public static int CountOf(BirBooks books, BirBook book) => book switch
    {
        BirBook.GeneralJournal => books.Entries.Count,
        BirBook.GeneralLedger => books.Ledger().Count,
        BirBook.SalesJournal => books.Sales.Count,
        BirBook.PurchaseJournal => books.Purchases.Count,
        BirBook.CashReceiptsJournal => books.Receipts.Count,
        _ => books.Disbursements.Count,
    };

    public static BirSheet Sheet(BirBooks books, BirBook book)
    {
        string title = TitleOf(book);
        string period = PeriodText(books.From, books.To);
        string file = $"{title} {books.From:yyyy-MM}" + (books.To.Month != books.From.Month || books.To.Year != books.From.Year ? $" to {books.To:yyyy-MM}" : string.Empty);
        switch (book)
        {
            case BirBook.GeneralJournal:
            {
                var sheet = new BirSheet
                {
                    Title = title, Period = period, FileName = file,
                    Columns = [new("Date", 62), new("Reference", 74), new("Brief Description/Explanation", 250), new("Account Code", 56), new("Account Title", 150), new("Debit", 80, true), new("Credit", 80, true)],
                    Empty = "No entries in this period.",
                };
                foreach (BirEntry entry in books.Entries)
                {
                    bool first = true;
                    foreach (BirPosting p in entry.Postings)
                    {
                        sheet.Rows.Add(new BirRow(BirRowKind.Line, [first ? Day(entry.Date) : string.Empty, first ? entry.Reference : string.Empty, first ? entry.Description : string.Empty,
                            p.Account.Code, p.Debit != 0 ? p.Account.Title : "      " + p.Account.Title, p.Debit != 0 ? Money(p.Debit) : string.Empty, p.Credit != 0 ? Money(p.Credit) : string.Empty]));
                        first = false;
                    }
                }

                decimal debits = books.Entries.SelectMany(e => e.Postings).Sum(p => p.Debit);
                decimal credits = books.Entries.SelectMany(e => e.Postings).Sum(p => p.Credit);
                sheet.Rows.Add(new BirRow(BirRowKind.Total, ["", "", "Totals", "", "", Money(debits), Money(credits)]));
                return sheet;
            }
            case BirBook.GeneralLedger:
            {
                var sheet = new BirSheet
                {
                    Title = title, Period = period, FileName = file,
                    Columns = [new("Date", 62), new("Reference", 74), new("Brief Description/Explanation", 300), new("Debit", 84, true), new("Credit", 84, true), new("Balance", 90, true)],
                    Empty = "No entries in this period.",
                };
                foreach (BirLedgerAccount account in books.Ledger())
                {
                    sheet.Rows.Add(new BirRow(BirRowKind.Group, [$"{account.Account.Code}  {account.Account.Title}", "", "", "", "", ""]));
                    sheet.Rows.Add(new BirRow(BirRowKind.Line, [Day(books.From), "", "Balance forward", "", "", Money(account.Opening)]));
                    foreach (BirLedgerRow row in account.Rows)
                        sheet.Rows.Add(new BirRow(BirRowKind.Line, [Day(row.Date), row.Reference, row.Description, row.Debit != 0 ? Money(row.Debit) : "", row.Credit != 0 ? Money(row.Credit) : "", Money(row.Balance)]));
                    sheet.Rows.Add(new BirRow(BirRowKind.Total, ["", "", $"Total {account.Account.Title}", Money(account.Rows.Sum(r => r.Debit)), Money(account.Rows.Sum(r => r.Credit)), Money(account.Closing)]));
                }

                return sheet;
            }
            case BirBook.SalesJournal or BirBook.PurchaseJournal:
            {
                bool sales = book == BirBook.SalesJournal;
                List<BirTradeRow> rows = sales ? books.Sales : books.Purchases;
                var sheet = new BirSheet
                {
                    Title = title, Period = period, FileName = file,
                    Columns = sales
                        ? [new("Date", 56), new("Customer's TIN", 88), new("Customer's Name", 130), new("Address", 120), new("Description", 120), new("Sales Invoice No.", 64), new("Amount", 70, true), new("Discount", 50, true), new("VAT Amount (Output Tax)", 70, true), new("Net Sales", 72, true)]
                        : [new("Date", 56), new("Supplier's TIN", 88), new("Supplier's Name", 130), new("Address", 120), new("Description", 120), new("Reference/Document No.", 64), new("Amount", 70, true), new("Discount", 50, true), new("VAT Amount (Input Tax)", 70, true), new("Net Purchases", 72, true)],
                    Empty = "No entries in this period.",
                };
                foreach (BirTradeRow r in rows)
                    sheet.Rows.Add(new BirRow(BirRowKind.Line, [Day(r.Date), r.Tin, r.Name, r.Address, r.Description, r.Reference, Money(r.Amount), Money(r.Discount), Money(r.Vat), Money(r.Net)]));
                sheet.Rows.Add(new BirRow(BirRowKind.Total, ["", "", "Totals", "", "", "", Money(rows.Sum(r => r.Amount)), Money(rows.Sum(r => r.Discount)), Money(rows.Sum(r => r.Vat)), Money(rows.Sum(r => r.Net))]));
                return sheet;
            }
            case BirBook.CashReceiptsJournal:
            {
                var sheet = new BirSheet
                {
                    Title = title, Period = period, FileName = file,
                    Columns = [new("Date", 62), new("Reference", 80), new("Received From", 170), new("Brief Description/Explanation", 190), new("Cash in Bank (Dr)", 86, true), new("Creditable Withholding Tax (Dr)", 96, true), new("Accounts Receivable (Cr)", 90, true)],
                    Empty = "No entries in this period.",
                };
                foreach (BirReceiptRow r in books.Receipts)
                    sheet.Rows.Add(new BirRow(BirRowKind.Line, [Day(r.Date), r.Reference, r.Customer, r.Description, Money(r.Cash), Money(r.Withheld), Money(r.Receivable)]));
                sheet.Rows.Add(new BirRow(BirRowKind.Total, ["", "", "Totals", "", Money(books.Receipts.Sum(r => r.Cash)), Money(books.Receipts.Sum(r => r.Withheld)), Money(books.Receipts.Sum(r => r.Receivable))]));
                return sheet;
            }
            default:
            {
                var sheet = new BirSheet
                {
                    Title = title, Period = period, FileName = file,
                    Columns = [new("Date", 62), new("Reference", 70), new("Paid To", 124), new("Brief Description/Explanation", 140), new("Account Debited", 112), new("Amount (Dr)", 76, true), new("Input Tax (Dr)", 70, true), new("Withholding Tax Payable (Cr)", 80, true), new("Cash in Bank (Cr)", 80, true)],
                    Empty = "No entries in this period.",
                };
                foreach (BirDisbursementRow r in books.Disbursements)
                    sheet.Rows.Add(new BirRow(BirRowKind.Line, [Day(r.Date), r.Reference, r.Payee, r.Description, $"{r.Account.Code} {r.Account.Title}", Money(r.Expense), Money(r.InputTax), Money(r.Withheld), Money(r.Cash)]));
                sheet.Rows.Add(new BirRow(BirRowKind.Total, ["", "", "Totals", "", "", Money(books.Disbursements.Sum(r => r.Expense)), Money(books.Disbursements.Sum(r => r.InputTax)), Money(books.Disbursements.Sum(r => r.Withheld)), Money(books.Disbursements.Sum(r => r.Cash))]));
                return sheet;
            }
        }
    }

    /// <summary>Every change made to the books in the period, oldest first: when, who, what and the values before and after.</summary>
    public static IReadOnlyList<AuditEvent> AuditEvents(CompanyData data, DateTime from, DateTime to) =>
        [.. data.EventLog.Where(e => e.Timestamp.ToLocalTime().Date >= from.Date && e.Timestamp.ToLocalTime().Date <= to.Date).OrderBy(e => e.Timestamp)];

    /// <summary>What the event did as the audit trail prints it: a void of a posted invoice or purchase is Voided, any other removal Deleted.</summary>
    public static string ActionText(AuditEvent e) => e.Action switch
    {
        AuditAction.Added => "Added",
        AuditAction.Modified => "Changed",
        AuditAction.Deleted => e.Description.StartsWith("Void ", StringComparison.Ordinal) ? "Voided" : "Deleted",
        AuditAction.Undone => "Undone",
        _ => "Redone",
    };

    /// <summary>The field changes of an event on one line, such as "Amount: 45,000.00 to 44,800.00".</summary>
    public static string ChangesText(AuditEvent e) =>
        e.Changes is { Count: > 0 } changes
            ? string.Join("; ", changes.Select(c => $"{c.Key}: {(string.IsNullOrEmpty(c.Value.OldValue) ? "blank" : c.Value.OldValue)} to {(string.IsNullOrEmpty(c.Value.NewValue) ? "blank" : c.Value.NewValue)}"))
            : e.Note ?? string.Empty;

    public static BirSheet AuditTrail(CompanyData data, DateTime from, DateTime to, string userOnThisComputer)
    {
        var sheet = new BirSheet
        {
            Title = "Audit Trail",
            Period = PeriodText(from, to),
            FileName = $"Audit Trail {from:yyyy-MM}" + (to.Month != from.Month ? $" to {to:yyyy-MM}" : string.Empty),
            Columns = [new("Date and Time", 96), new("User", 96), new("Action", 56), new("Record", 76), new("Description", 200), new("Before and After", 228)],
            Empty = "Nothing was added or changed in this period.",
        };
        foreach (AuditEvent e in AuditEvents(data, from, to))
        {
            sheet.Rows.Add(new BirRow(BirRowKind.Line,
            [
                e.Timestamp.ToLocalTime().ToString("MM/dd/yyyy h:mm tt", CultureInfo.InvariantCulture), e.By ?? userOnThisComputer, ActionText(e),
                e.EntityType, e.Description, ChangesText(e),
            ]));
        }

        return sheet;
    }

    public static byte[] Pdf(BirSheet sheet, BirHeader header) => Pdf([sheet], header);

    /// <summary>Several books in one file, each starting on a new page under its own title.</summary>
    public static byte[] Pdf(IReadOnlyList<BirSheet> sheets, BirHeader header)
    {
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            foreach (BirSheet sheet in sheets)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(28);
                    page.DefaultTextStyle(t => t.FontSize(8).FontFamily("Helvetica"));
                    page.Header().Column(head =>
                    {
                        head.Item().Element(c => Head(c, header, sheet.Title, sheet.Period));
                        head.Item().PaddingTop(6).Element(c => ColumnHeads(c, sheet));
                    });
                    page.Content().Element(c => Table(c, sheet));
                    page.Footer().Element(c => Foot(c, header));
                });
            }
        }).GeneratePdf(ms);
        return ms.ToArray();
    }

    private static void Head(IContainer container, BirHeader header, string title, string period) => container.Column(col =>
    {
        col.Item().Row(row =>
        {
            row.RelativeItem().Column(left =>
            {
                left.Item().Text(header.RegisteredName).FontSize(12).SemiBold();
                left.Item().Text(header.Address).FontSize(8.5f);
                left.Item().Text(header.TinLine).FontSize(8.5f).SemiBold();
            });
            row.ConstantItem(300).AlignRight().Column(right =>
            {
                right.Item().AlignRight().Text(title.ToUpperInvariant()).FontSize(13).SemiBold().FontColor(Colors.Blue.Darken3);
                right.Item().AlignRight().Text(period).FontSize(8.5f);
            });
        });
        col.Item().PaddingTop(6).LineHorizontal(0.8f).LineColor(Colors.Grey.Medium);
    });

    private static void Foot(IContainer container, BirHeader header) => container.Column(col =>
    {
        col.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
        col.Item().PaddingTop(3).Row(row =>
        {
            row.RelativeItem().Column(left =>
            {
                left.Item().Text($"{header.SoftwareLine}   {header.GeneratedLine}").FontSize(7).FontColor(Colors.Grey.Darken2);
                if (header.AcLine != null)
                    left.Item().Text(header.AcLine).FontSize(7).FontColor(Colors.Grey.Darken2);
            });
            row.ConstantItem(90).AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor(Colors.Grey.Darken2));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });
    });

    private static void Columns(TableDescriptor table, BirSheet sheet) => table.ColumnsDefinition(columns =>
    {
        foreach (BirColumn column in sheet.Columns)
            columns.RelativeColumn(column.Width);
    });

    /// <summary>The column headings, in the page header so they repeat at the top of every page.</summary>
    private static void ColumnHeads(IContainer container, BirSheet sheet) => container.Table(table =>
    {
        Columns(table, sheet);
        foreach (BirColumn column in sheet.Columns)
        {
            IContainer cell = table.Cell().Background(Colors.Grey.Lighten3).BorderBottom(0.8f).BorderColor(Colors.Grey.Medium).PaddingVertical(4).PaddingHorizontal(3);
            (column.Right ? cell.AlignRight() : cell).Text(column.Heading).FontSize(7.5f).SemiBold();
        }
    });

    /// <summary>The rows, split where each ledger account starts.</summary>
    private static List<List<BirRow>> Blocks(IReadOnlyList<BirRow> rows)
    {
        var blocks = new List<List<BirRow>> { new() };
        foreach (BirRow row in rows)
        {
            if (row.Kind == BirRowKind.Group && blocks[^1].Count > 0)
                blocks.Add([]);
            blocks[^1].Add(row);
        }
        return blocks;
    }

    private static void Table(IContainer container, BirSheet sheet) => container.Column(col =>
    {
        foreach (List<BirRow> block in Blocks(sheet.Rows).Where(b => b.Count > 0))
        {
            // A ledger account moves whole to the next page rather than leave its heading alone at the foot of one.
            IContainer item = block[0].Kind == BirRowKind.Group ? col.Item().PreventPageBreak() : col.Item();
            item.Table(table =>
            {
                Columns(table, sheet);
                foreach (BirRow row in block)
                    Row(table, sheet, row);
            });
        }

        if (sheet.Rows.All(r => r.Kind == BirRowKind.Total) && sheet.Empty != null)
            col.Item().PaddingTop(10).Text(sheet.Empty).FontColor(Colors.Grey.Darken1);
    });

    private static void Row(TableDescriptor table, BirSheet sheet, BirRow row)
    {
        if (row.Kind == BirRowKind.Group)
        {
            table.Cell().ColumnSpan((uint)sheet.Columns.Count).PaddingTop(8).PaddingBottom(2).PaddingHorizontal(3).Text(row.Cells[0]).FontSize(8.5f).SemiBold();
            return;
        }

        for (int i = 0; i < sheet.Columns.Count; i++)
        {
            IContainer cell = table.Cell();
            cell = row.Kind == BirRowKind.Total
                ? cell.BorderTop(0.8f).BorderColor(Colors.Grey.Darken1).PaddingVertical(3).PaddingHorizontal(3)
                : cell.BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(1.5f).PaddingHorizontal(3);
            string text = i < row.Cells.Count ? row.Cells[i] : string.Empty;
            TextBlockDescriptor span = (sheet.Columns[i].Right ? cell.AlignRight() : cell).Text(text);
            if (row.Kind == BirRowKind.Total)
                span.SemiBold();
        }
    }

    /// <summary>A portrait document of headed sections, for the system description and the notice of a change.</summary>
    public sealed record Section(string Heading, IReadOnlyList<(string Label, string Value)> Lines, string? Text = null);

    public static byte[] Letter(BirHeader header, string title, string? intro, IReadOnlyList<Section> sections, string? signature = null, string? signatory = null)
    {
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(44);
            page.DefaultTextStyle(t => t.FontSize(9.5f).FontFamily("Helvetica"));
            page.Header().Element(c => Head(c, header, title, string.Empty));
            page.Content().PaddingTop(12).Column(col =>
            {
                col.Spacing(12);
                if (intro != null)
                    col.Item().Text(intro).LineHeight(1.3f);
                foreach (Section section in sections)
                {
                    col.Item().Column(s =>
                    {
                        s.Item().PaddingBottom(4).Text(section.Heading).FontSize(10.5f).SemiBold().FontColor(Colors.Blue.Darken3);
                        if (section.Text != null)
                            s.Item().PaddingBottom(4).Text(section.Text).LineHeight(1.3f);
                        foreach ((string label, string value) in section.Lines)
                        {
                            s.Item().BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3).Row(r =>
                            {
                                if (label.Length > 0)
                                    r.ConstantItem(170).Text(label).FontColor(Colors.Grey.Darken2);
                                r.RelativeItem().Text(value);
                            });
                        }
                    });
                }

                if (signatory != null)
                {
                    col.Item().PaddingTop(30).Row(r =>
                    {
                        r.ConstantItem(230).Column(sig =>
                        {
                            sig.Item().LineHorizontal(0.8f);
                            sig.Item().PaddingTop(3).Text(signatory).SemiBold();
                            if (signature != null)
                                sig.Item().Text(signature).FontColor(Colors.Grey.Darken2);
                        });
                    });
                }
            });
            page.Footer().Element(c => Foot(c, header));
        })).GeneratePdf(ms);
        return ms.ToArray();
    }
}
