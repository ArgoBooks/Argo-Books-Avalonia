using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>Prints the Tier 4 Statement of Cash Received and Cash Paid with its notes, then the Form 4B boxes in whole dollars.</summary>
public static class NewZealandAnnualReturnPdf
{
    // Table 1's results and closing balance print even when nothing moved, since they carry the balance through.
    private static readonly HashSet<string> AlwaysShown = ["operating", "other", "increase", AnnualReturnForm.Bank];

    public static byte[] Render(NewZealandReturnFigures figures)
    {
        ArgumentNullException.ThrowIfNull(figures);
        var yearEnded = "For the year ended " + DayMonthYear(figures.To);
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            container.Page(page =>
            {
                Setup(page);
                page.Content().Column(col =>
                {
                    Heading(col, figures, "Statement of Cash Received and Cash Paid", yearEnded);
                    col.Item().PaddingTop(10).Table(table => Statement(table, figures));
                    Notes(col, figures);
                });
            });
            container.Page(page =>
            {
                Setup(page);
                page.Content().Column(col =>
                {
                    Heading(col, figures, "Annual return figures", "Form 4B, Annual return for a Tier 4 charitable entity, for the year ended " + DayMonthYear(figures.To));
                    ReturnFacts(col, figures);
                    col.Item().PaddingTop(10).Table(table => Boxes(table, figures));
                    col.Item().PaddingTop(10).Text("The significant assets and liabilities questions that follow on the form come from your own records.")
                        .FontSize(8.5f).FontColor(Muted);
                });
            });
        }).GeneratePdf(ms);
        return ms.ToArray();
    }

    private static void Setup(PageDescriptor page)
    {
        page.Size(PageSizes.A4);
        page.Margin(40);
        page.DefaultTextStyle(s => s.FontSize(9.5f).FontFamily("Helvetica").FontColor(Ink));
    }

    private static void Heading(ColumnDescriptor col, NewZealandReturnFigures figures, string title, string subtitle)
    {
        col.Item().Text(figures.Organization).FontSize(11).SemiBold();
        if (figures.CharitiesNumber != null)
            col.Item().Text("Charities Services registration number " + figures.CharitiesNumber).FontColor(Muted);
        col.Item().PaddingTop(8).Text(title).FontSize(16).SemiBold().FontColor(Accent);
        col.Item().Text(subtitle).FontColor(Muted);
        col.Item().PaddingVertical(8).LineHorizontal(1.5f).LineColor(Accent);
    }

    private static void Statement(TableDescriptor table, NewZealandReturnFigures figures)
    {
        // A first year in the books has nothing to compare, and a column of zeros would read as a year with no cash at all.
        var comparatives = figures.Form.Sections.SelectMany(s => s.Lines).Any(l => l.Key != AnnualReturnForm.Bank && figures[l.Key].Previous != 0);
        var columns = comparatives ? 3u : 2u;
        table.ColumnsDefinition(cols =>
        {
            cols.RelativeColumn();
            cols.ConstantColumn(90);
            if (comparatives)
                cols.ConstantColumn(90);
        });
        table.Header(h =>
        {
            h.Cell().Element(HeaderCell).Text(string.Empty);
            h.Cell().Element(HeaderCell).AlignRight().Text($"Current year\n{figures.To.Year} $");
            if (comparatives)
                h.Cell().Element(HeaderCell).AlignRight().Text($"Previous year\n{figures.To.Year - 1} $");
        });
        Row(table, "Opening balance in bank account(s) and any cash on hand", figures.Opening, comparatives ? figures.PreviousOpening : null, strong: false);
        foreach (var section in figures.Form.Sections)
        {
            var shown = section.Lines.Select(l => figures[l.Key]).Where(a => AlwaysShown.Contains(a.Line.Key) || a.Current != 0 || a.Previous != 0).ToList();
            if (shown.Count == 0)
                continue;
            if (section.Lines.All(l => l.Key != AnnualReturnForm.Bank))
                table.Cell().ColumnSpan(columns).PaddingTop(8).PaddingBottom(2).Text(section.StatementHeading).SemiBold().FontColor(Accent);
            foreach (var answer in shown)
                Row(table, answer.Line.StatementLabel, answer.Current, comparatives ? answer.Previous : null, answer.Line.IsTotal || answer.Line.Key == AnnualReturnForm.Bank);
        }
    }

    private static void Row(TableDescriptor table, string label, decimal current, decimal? previous, bool strong)
    {
        var name = table.Cell().Element(BodyCell).Text(label);
        var now = table.Cell().Element(BodyCell).AlignRight().Text(Amount(current));
        if (strong)
        {
            name.SemiBold();
            now.SemiBold();
        }
        if (previous is not { } before)
            return;
        var then = table.Cell().Element(BodyCell).AlignRight().Text(Amount(before)).FontColor(Muted);
        if (strong)
            then.SemiBold();
    }

    private static void Notes(ColumnDescriptor col, NewZealandReturnFigures figures)
    {
        col.Item().PaddingTop(16).Text("Notes").FontSize(11).SemiBold();
        col.Item().PaddingTop(4).Text("Basis of preparation").SemiBold();
        col.Item().Text($"Prepared on a cash basis under the Tier 4 (NFP) Standard, for {figures.Organization}. Amounts are before GST.").FontColor(Muted);
        col.Item().PaddingTop(6).Text("Grants and donations received with expectations over use").SemiBold();
        if (figures.Restricted.Count == 0)
            col.Item().Text($"None were unspent at {DayMonthYear(figures.To)}.").FontColor(Muted);
        foreach (var fund in figures.Restricted)
        {
            var purpose = string.IsNullOrWhiteSpace(fund.Purpose) ? string.Empty : $", for {fund.Purpose.Trim().TrimEnd('.')}";
            col.Item().Text($"{fund.Fund}{purpose}: ${Amount(fund.Received)} received and ${Amount(fund.Spent)} spent in the year, ${Amount(fund.Unspent)} unspent at {DayMonthYear(figures.To)}.")
                .FontColor(Muted);
        }
        col.Item().PaddingTop(22).Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                c.Item().Height(26);
                c.Item().LineHorizontal(0.75f).LineColor(Ink);
                c.Item().PaddingTop(3).Text("Approved by, with their role").FontSize(8).FontColor(Muted);
            });
            row.ConstantItem(30);
            row.ConstantItem(150).Column(c =>
            {
                c.Item().Height(26);
                c.Item().LineHorizontal(0.75f).LineColor(Ink);
                c.Item().PaddingTop(3).Text("Date approved").FontSize(8).FontColor(Muted);
            });
        });
    }

    private static void ReturnFacts(ColumnDescriptor col, NewZealandReturnFigures figures)
    {
        var paid = figures["totalPaid"].Current;
        var received = figures["totalReceived"].Current;
        var money = (decimal value) => "$" + value.ToString("#,##0.00", CultureInfo.InvariantCulture);
        Field(col, "Balance date", DayMonthYear(figures.To), 110);
        Field(col, "Due", DayMonthYear(figures.DueDate), 110);
        Field(col, "Reporting tier", figures.Tier4
            ? $"Tier 4: operating payments of {money(paid)} are under {money(figures.Figures.Tier4PaymentsUnder)}"
            : $"Tier 3: operating payments of {money(paid)} are {money(figures.Figures.Tier4PaymentsUnder)} or more, so the performance report follows the Tier 3 (NFP) Standard", 110);
        Field(col, "Annual return fee", figures.FeeDue
            ? $"{money(figures.Figures.ReturnFee)}: operating receipts of {money(received)} are {money(figures.Figures.FeeFreeIncomeUnder)} or more"
            : $"None: operating receipts of {money(received)} are under {money(figures.Figures.FeeFreeIncomeUnder)}", 110);
        col.Item().PaddingTop(10).Text("Enter each amount in whole dollars by dropping off any cents, with no dollar signs or decimal points, and a number in every box: 0 where there is nothing.")
            .FontColor(Muted);
    }

    private static void Boxes(TableDescriptor table, NewZealandReturnFigures figures)
    {
        table.ColumnsDefinition(cols =>
        {
            cols.RelativeColumn(5);
            cols.ConstantColumn(70);
            cols.RelativeColumn(3);
        });
        table.Header(h =>
        {
            h.Cell().Element(HeaderCell).Text("Box");
            h.Cell().Element(HeaderCell).AlignRight().Text("Enter");
            h.Cell().Element(HeaderCell).PaddingLeft(10).Text("Taken from");
        });
        foreach (var section in figures.Form.Sections)
        {
            table.Cell().ColumnSpan(3).PaddingTop(8).PaddingBottom(2).Text(section.FormHeading).SemiBold().FontColor(Accent);
            foreach (var line in section.Lines)
            {
                var answer = figures[line.Key];
                var total = line.IsTotal || line.Key == AnnualReturnForm.Bank;
                var label = table.Cell().Element(BodyCell).Text(line.FormLabel);
                if (total)
                    label.SemiBold();
                table.Cell().Element(BodyCell).AlignRight().Text(answer.Dollars.ToString(CultureInfo.InvariantCulture)).SemiBold();
                table.Cell().Element(BodyCell).PaddingLeft(10).Text(Source(answer)).FontSize(8.5f).FontColor(Muted);
            }
        }
    }

    private static string Source(CashAnswer answer) => answer.Line.Key switch
    {
        AnnualReturnForm.Bank => "Opening balance and the increase or decrease",
        "gst" => "Amounts are before GST",
        _ when answer.Line.IsTotal => "The boxes above, added up",
        _ => string.Join(", ", answer.From)
    };

    private static string Amount(decimal value) =>
        value < 0 ? "(" + (-value).ToString("#,##0.00", CultureInfo.InvariantCulture) + ")" : value.ToString("#,##0.00", CultureInfo.InvariantCulture);
}
