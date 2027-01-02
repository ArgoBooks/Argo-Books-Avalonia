using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Philippines;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>One item of the 1601-EQ, as the form numbers it and the amount or text that goes in it.</summary>
public sealed record BirReturnItem(string Number, string Label, string Value);

/// <summary>One of the 1601-EQ's ATC lines, items 13 to 18, numbered only while the form has boxes for it.</summary>
public sealed record BirReturnAtcLine(string Number, BirAtcQuarter Atc);

/// <summary>A quarter's BIR Form 1601-EQ: the numbered items and the ATC lines of Part II.</summary>
public sealed record BirReturn1601Eq(IReadOnlyList<BirReturnItem> Items, IReadOnlyList<BirReturnAtcLine> AtcLines)
{
    public string ValueOf(string number) => Items.First(i => i.Number == number).Value;
}

// BIR Form 2307 January 2018 (ENCS): https://bir-cdn.bir.gov.ph/local/pdf/2307%20Jan%202018%20ENCS%20v3.pdf and 1601-EQ January 2019 (ENCS): https://bir-cdn.bir.gov.ph/local/pdf/1601-EQ%20January%202019%20ENCS%20final.pdf
/// <summary>
/// The papers of the tax a Philippine company withholds from its suppliers, always in English: BIR Form 2307 for each payee, in the form's own layout,
/// and BIR Form 1601-EQ item by item for copying into eBIRForms.
/// </summary>
public static class BirWithholdingDocuments
{
    public const string Declaration2307 =
        "We declare under the penalties of perjury that this certificate has been made in good faith, verified by us, and to the best of our knowledge and belief, is true and correct, " +
        "pursuant to the provisions of the National Internal Revenue Code, as amended, and the regulations issued under authority thereof. Further, we give our consent to the processing " +
        "of our information as contemplated under the *Data Privacy Act of 2012 (R.A. No. 10173) for legitimate and lawful purposes.";

    private const int CertificateRows = 10;

    private const int MoneyPaymentRows = 5;

    private static string Money(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    private static string Day(DateTime date) => date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture);

    public static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string Ordinal(int quarter) => quarter switch { 1 => "1st", 2 => "2nd", 3 => "3rd", _ => "4th" };

    /// <summary>The 1601-EQ's items in the form's order, worked out from the quarter's withholding.</summary>
    public static BirReturn1601Eq Return1601Eq(CompanyData data, BirWithholdingQuarter quarter)
    {
        var company = data.Settings.Company;
        CompanyPhilippines ph = company.Philippines ?? new CompanyPhilippines();
        decimal total = quarter.Tax;
        decimal first = quarter.TaxIn(0);
        decimal second = quarter.TaxIn(1);
        decimal remitted = first + second;
        var items = new List<BirReturnItem>
        {
            new("1", "For the Year", quarter.From.Year.ToString(CultureInfo.InvariantCulture)),
            new("2", "Quarter", Ordinal((quarter.From.Month - 1) / 3 + 1)),
            new("3", "Amended Return?", "No"),
            new("4", "Any Taxes Withheld?", total > 0 ? "Yes" : "No"),
            new("5", "No. of Sheet/s Attached", "0"),
            new("6", "Taxpayer Identification Number (TIN)", BirBooks.FormatTin(ph.Tin, ph.BranchCode)),
            new("7", "RDO Code", BirDat.Rdo(data)),
            new("8", "Withholding Agent's Name", company.Name.ToUpperInvariant()),
            new("9", "Registered Address", string.Join(", ", new[] { company.Address, company.City }.Where(p => !string.IsNullOrWhiteSpace(p)))),
            new("9A", "ZIP Code", company.PostalCode ?? string.Empty),
            new("10", "Contact Number", company.Phone ?? string.Empty),
            new("11", "Category of Withholding Agent", "Private"),
            new("12", "Email Address", company.Email ?? string.Empty),
        };

        List<BirReturnAtcLine> atcs = [.. quarter.Atcs.Select((a, i) => new BirReturnAtcLine(i < 6 ? (13 + i).ToString(CultureInfo.InvariantCulture) : string.Empty, a))];

        items.AddRange(
        [
            new("19", "Total Taxes Withheld for the Quarter (Sum of Items 13 to 18)", Money(total)),
            new("20", "Less: Remittances Made: 1st Month of the Quarter", Money(first)),
            new("21", "2nd Month of the Quarter", Money(second)),
            new("22", "Tax Remitted in Return Previously Filed, if this is an amended return", Money(0m)),
            new("23", "Over-remittance from Previous Quarter of the same taxable year", Money(0m)),
            new("24", "Other Payments Made (please attach proof of payments - BIR Form No. 0605)", Money(0m)),
            new("25", "Total Remittances Made (Sum of Items 20 to 24)", Money(remitted)),
            new("26", "Tax Still Due/(Over-remittance) (Item 19 Less Item 25)", Money(total - remitted)),
            new("27", "Add: Penalties: Surcharge", Money(0m)),
            new("28", "Interest", Money(0m)),
            new("29", "Compromise", Money(0m)),
            new("30", "Total Penalties (Sum of Items 27 to 29)", Money(0m)),
            new("31", "TOTAL AMOUNT STILL DUE/(Over-remittance) (Sum of Items 26 and 30)", Money(total - remitted)),
        ]);
        return new BirReturn1601Eq(items, atcs);
    }

    /// <summary>The 1601-EQ laid out item by item for typing into eBIRForms, with the months' remittances and the due date.</summary>
    public static byte[] Return1601EqPdf(CompanyData data, BirWithholdingQuarter quarter, BirHeader header, DateTime due)
    {
        BirReturn1601Eq ret = Return1601Eq(data, quarter);
        IReadOnlyList<BirReturnItem> items = ret.Items;
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(8.5f).FontFamily("Helvetica"));
            page.Header().Element(c => FormTitle(c, "1601-EQ", "January 2019 (ENCS)", "Quarterly Remittance Return of Creditable Income Taxes Withheld (Expanded)"));
            page.Content().PaddingTop(8).Column(col =>
            {
                col.Spacing(8);
                col.Item().Text($"For copying into eBIRForms. Quarter {DueText(quarter.From)} to {DueText(quarter.To)}, due {due.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)}.")
                    .FontColor(Colors.Grey.Darken2);
                col.Item().Element(c => ItemBlock(c, null, items.Where(i => Number(i) is >= 1 and <= 5)));
                col.Item().Element(c => ItemBlock(c, "Part I - Background Information", items.Where(i => Number(i) is >= 6 and <= 12)));
                col.Item().Column(part =>
                {
                    part.Item().Element(PartHeading).Text("Part II - Computation of Tax").SemiBold();
                    part.Item().Table(table =>
                    {
                        table.ColumnsDefinition(c =>
                        {
                            c.ConstantColumn(28);
                            c.RelativeColumn(2);
                            c.RelativeColumn(3);
                            c.RelativeColumn(1.4f);
                            c.RelativeColumn(3);
                        });
                        foreach (string heading in new[] { "", "ATC", "Tax Base (Consolidated for the Quarter)", "Tax Rate", "Tax Withheld (Consolidated for the Quarter)" })
                            table.Cell().Element(HeadCell).AlignCenter().Text(heading).FontSize(7.5f).SemiBold();
                        foreach (BirReturnAtcLine line in ret.AtcLines)
                        {
                            table.Cell().Element(BodyCell).Text(line.Number).SemiBold();
                            table.Cell().Element(BodyCell).Text(line.Atc.Atc);
                            table.Cell().Element(BodyCell).AlignRight().Text(Money(line.Atc.Base));
                            table.Cell().Element(BodyCell).AlignRight().Text(Rate(line.Atc.Rate));
                            table.Cell().Element(BodyCell).AlignRight().Text(Money(line.Atc.Tax));
                        }
                        if (ret.AtcLines.Count == 0)
                        {
                            table.Cell().ColumnSpan(5).Element(BodyCell).AlignCenter().Text("No tax withheld this quarter.").FontColor(Colors.Grey.Darken2);
                        }
                    });
                    part.Item().PaddingTop(4).Element(c => AmountBlock(c, items.Where(i => Number(i) is >= 19 and <= 31)));
                });
                col.Item().PaddingTop(4).Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontColor(Colors.Grey.Darken2).LineHeight(1.3f));
                    t.Line("Items 20 and 21 are the tax withheld in the first two months, which each month's BIR Form 0619-E paid. If you paid a different amount, enter what you paid.");
                    t.Line("Penalties, items 27 to 29, apply only when the return is filed or paid after its due date.");
                    t.Line("Attach the Quarterly Alphalist of Payees: email the .dat files to esubmission@bir.gov.ph with the subject ALPHALIST ATTACHMENT(S), or attach them in eFPS.");
                    t.Span("Give each payee its BIR Form 2307 for the quarter within 20 days after the quarter ends.");
                });
            });
            page.Footer().Element(c => Foot(c, header));
        })).GeneratePdf(ms);
        return ms.ToArray();
    }

    /// <summary>One BIR Form 2307 for each payee, each on its own page in the form's layout.</summary>
    public static byte[] Certificates2307(CompanyData data, BirWithholdingQuarter quarter, IReadOnlyList<BirPayeeQuarter> payees, BirHeader header)
    {
        var company = data.Settings.Company;
        CompanyPhilippines ph = company.Philippines ?? new CompanyPhilippines();
        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container =>
        {
            foreach (BirPayeeQuarter payee in payees)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(26);
                    page.DefaultTextStyle(t => t.FontSize(7.5f).FontFamily("Helvetica"));
                    page.Header().Element(c => FormTitle(c, "2307", "January 2018 (ENCS)", "Certificate of Creditable Tax Withheld at Source"));
                    // One certificate is one sheet, so a long address or many ATC lines shrink the page rather than spill onto a second.
                    page.Content().PaddingTop(4).ScaleToFit().Column(col =>
                    {
                        col.Spacing(4);
                        col.Item().Text("Fill in all applicable spaces. Mark all appropriate boxes with an \"X\".").FontSize(6.5f).Italic().FontColor(Colors.Grey.Darken2);
                        col.Item().Element(c => Boxes(c, [("1", "For the Period From (MM/DD/YYYY)", Day(quarter.From), 1f), ("", "To (MM/DD/YYYY)", Day(quarter.To), 1f)], compact: true));

                        col.Item().Element(PartHeading).Text("Part I - Payee Information").SemiBold();
                        col.Item().Element(c => Boxes(c, [("2", "Taxpayer Identification Number (TIN)", payee.Payee.TinText, 1f)], compact: true));
                        col.Item().Element(c => Boxes(c, [("3", "Payee's Name (Last Name, First Name, Middle Name for Individual OR Registered Name for Non-Individual)", payee.Payee.Name.ToUpperInvariant(), 1f)], compact: true));
                        col.Item().Element(c => Boxes(c, [("4", "Registered Address", payee.Payee.Address, 4f), ("4A", "ZIP Code", payee.Payee.Zip, 1f)], compact: true));
                        col.Item().Element(c => Boxes(c, [("5", "Foreign Address, if applicable", string.Empty, 1f)], compact: true));

                        col.Item().Element(PartHeading).Text("Part II - Payor Information").SemiBold();
                        col.Item().Element(c => Boxes(c, [("6", "Taxpayer Identification Number (TIN)", BirBooks.FormatTin(ph.Tin, ph.BranchCode), 1f)], compact: true));
                        col.Item().Element(c => Boxes(c, [("7", "Payor's Name (Last Name, First Name, Middle Name for Individual OR Registered Name for Non-Individual)", company.Name.ToUpperInvariant(), 1f)], compact: true));
                        col.Item().Element(c => Boxes(c,
                            [("8", "Registered Address", string.Join(", ", new[] { company.Address, company.City }.Where(p => !string.IsNullOrWhiteSpace(p))), 4f), ("8A", "ZIP Code", company.PostalCode ?? string.Empty, 1f)], compact: true));

                        col.Item().Element(PartHeading).Text("Part III - Details of Monthly Income Payments and Taxes Withheld").SemiBold();
                        col.Item().Element(c => IncomeTable(c, "Income Payments Subject to Expanded Withholding Tax", payee.Lines, Math.Max(CertificateRows, payee.Lines.Count)));
                        col.Item().Element(c => IncomeTable(c, "Money Payments Subject to Withholding of Business Tax (Government & Private)", [], MoneyPaymentRows));

                        col.Item().PaddingTop(2).Text(Declaration2307).FontSize(7f).LineHeight(1.2f);
                        col.Item().Element(c => Signature(c, null, Signatory(ph),
                            "Signature over Printed Name of Payor/Payor's Authorized Representative/Tax Agent (Indicate Title/Designation and TIN)"));
                        col.Item().Element(c => Signature(c, "CONFORME:", string.Empty,
                            "Signature over Printed Name of Payee/Payee's Authorized Representative/Tax Agent (Indicate Title/Designation and TIN)"));
                    });
                    page.Footer().Element(c => Foot(c, header));
                });
            }
        }).GeneratePdf(ms);
        return ms.ToArray();
    }

    private static string Signatory(CompanyPhilippines ph) =>
        string.Join(", ", new[] { ph.Cas?.Signatory, ph.Cas?.SignatoryPosition }.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static string DueText(DateTime date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    private static int Number(BirReturnItem item) => int.TryParse(item.Number.TrimEnd('A'), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;

    private static IContainer PartHeading(IContainer container) =>
        container.Background(Colors.Grey.Lighten3).BorderBottom(0.8f).BorderColor(Colors.Grey.Medium).PaddingVertical(3).PaddingHorizontal(4);

    private static IContainer HeadCell(IContainer container) =>
        container.Background(Colors.Grey.Lighten4).Border(0.5f).BorderColor(Colors.Grey.Medium).PaddingVertical(3).PaddingHorizontal(3).AlignMiddle();

    private static IContainer BodyCell(IContainer container) =>
        container.Border(0.5f).BorderColor(Colors.Grey.Medium).PaddingVertical(2.5f).PaddingHorizontal(3).MinHeight(14).AlignMiddle();

    private static void FormTitle(IContainer container, string form, string version, string title) => container.Column(col =>
    {
        col.Item().Border(0.8f).BorderColor(Colors.Grey.Darken1).Row(row =>
        {
            row.ConstantItem(110).BorderRight(0.8f).BorderColor(Colors.Grey.Darken1).Padding(5).Column(left =>
            {
                left.Item().Text("BIR Form No.").FontSize(7);
                left.Item().Text(form).FontSize(16).Bold();
                left.Item().Text(version).FontSize(7);
            });
            row.RelativeItem().Padding(5).AlignMiddle().Column(mid =>
            {
                mid.Item().AlignCenter().Text("Republic of the Philippines").FontSize(7);
                mid.Item().AlignCenter().Text("Department of Finance").FontSize(7);
                mid.Item().AlignCenter().Text("Bureau of Internal Revenue").FontSize(7.5f).SemiBold();
                mid.Item().PaddingTop(3).AlignCenter().Text(title).FontSize(11.5f).SemiBold().FontColor(Colors.Blue.Darken3);
            });
        });
    });

    /// <summary>A row of numbered boxes, each with its label above the value, as BIR's forms print them.</summary>
    private static void Boxes(IContainer container, IReadOnlyList<(string Number, string Label, string Value, float Width)> boxes, bool compact = false) => container.Row(row =>
    {
        row.Spacing(4);
        float labelSize = compact ? 6.5f : 7f;
        foreach ((string number, string label, string value, float width) in boxes)
        {
            row.RelativeItem(width).Border(0.5f).BorderColor(Colors.Grey.Medium).PaddingVertical(compact ? 1.5f : 2.5f).PaddingHorizontal(4).Column(box =>
            {
                box.Item().Text(t =>
                {
                    if (number.Length > 0)
                        t.Span(number + "  ").FontSize(labelSize).SemiBold();
                    t.Span(label).FontSize(labelSize).FontColor(Colors.Grey.Darken2);
                });
                box.Item().MinHeight(compact ? 10 : 11).Text(value).FontSize(compact ? 8.5f : 9).SemiBold();
            });
        }
    });

    private static void ItemBlock(IContainer container, string? heading, IEnumerable<BirReturnItem> items) => container.Column(col =>
    {
        if (heading != null)
            col.Item().Element(PartHeading).Text(heading).SemiBold();
        foreach (var pair in items.Chunk(2))
        {
            col.Item().PaddingTop(4).Element(c => Boxes(c, [.. pair.Select(i => (i.Number, i.Label, i.Value, 1f))]));
        }
    });

    private static void AmountBlock(IContainer container, IEnumerable<BirReturnItem> items) => container.Table(table =>
    {
        table.ColumnsDefinition(c =>
        {
            c.ConstantColumn(28);
            c.RelativeColumn(6);
            c.RelativeColumn(2);
        });
        foreach (BirReturnItem item in items)
        {
            bool total = item.Number is "19" or "26" or "31";
            table.Cell().Element(BodyCell).Text(item.Number).SemiBold();
            var label = table.Cell().Element(BodyCell).Text(item.Label);
            if (total)
                label.SemiBold();
            var value = table.Cell().Element(BodyCell).AlignRight().Text(item.Value);
            if (total)
                value.SemiBold();
        }
    });

    private static IContainer FormCell(IContainer container) =>
        container.Border(0.5f).BorderColor(Colors.Grey.Medium).PaddingVertical(1.5f).PaddingHorizontal(3).MinHeight(12).AlignMiddle();

    /// <summary>Part III's table: the month columns under one heading, the rows with amounts, blank rows to the form's count, and the totals.</summary>
    private static void IncomeTable(IContainer container, string firstHeading, IReadOnlyList<BirPayeeIncome> lines, int rows) => container.Table(table =>
    {
        table.ColumnsDefinition(c =>
        {
            c.RelativeColumn(3.2f);
            c.RelativeColumn(0.9f);
            c.RelativeColumn(1.3f);
            c.RelativeColumn(1.3f);
            c.RelativeColumn(1.3f);
            c.RelativeColumn(1.4f);
            c.RelativeColumn(1.5f);
        });
        table.Header(head =>
        {
            head.Cell().RowSpan(2).Element(HeadCell).AlignCenter().Text(firstHeading).FontSize(6.5f).SemiBold();
            head.Cell().RowSpan(2).Element(HeadCell).AlignCenter().Text("ATC").FontSize(6.5f).SemiBold();
            head.Cell().ColumnSpan(4).Element(HeadCell).AlignCenter().Text("AMOUNT OF INCOME PAYMENTS").FontSize(6.5f).SemiBold();
            head.Cell().RowSpan(2).Element(HeadCell).AlignCenter().Text("Tax Withheld for the Quarter").FontSize(6.5f).SemiBold();
            foreach (string month in new[] { "1st Month of the Quarter", "2nd Month of the Quarter", "3rd Month of the Quarter", "Total" })
                head.Cell().Element(HeadCell).AlignCenter().Text(month).FontSize(6).SemiBold();
        });

        for (int i = 0; i < rows; i++)
        {
            BirPayeeIncome? line = i < lines.Count ? lines[i] : null;
            table.Cell().Element(FormCell).Text(line?.Nature ?? string.Empty).FontSize(6.5f);
            table.Cell().Element(FormCell).AlignCenter().Text(line?.Atc ?? string.Empty);
            for (int m = 0; m < 3; m++)
                table.Cell().Element(FormCell).AlignRight().Text(line is { } l && l.InMonth(m) != 0 ? Money(l.InMonth(m)) : string.Empty);
            table.Cell().Element(FormCell).AlignRight().Text(line != null ? Money(line.Total) : string.Empty);
            table.Cell().Element(FormCell).AlignRight().Text(line != null ? Money(line.Tax) : string.Empty);
        }

        table.Cell().Element(FormCell).Text("Total").SemiBold();
        table.Cell().Element(FormCell).Text(string.Empty);
        for (int m = 0; m < 3; m++)
        {
            int month = m;
            table.Cell().Element(FormCell).AlignRight().Text(lines.Count > 0 ? Money(lines.Sum(l => l.InMonth(month))) : string.Empty).SemiBold();
        }
        table.Cell().Element(FormCell).AlignRight().Text(lines.Count > 0 ? Money(lines.Sum(l => l.Total)) : string.Empty).SemiBold();
        table.Cell().Element(FormCell).AlignRight().Text(lines.Count > 0 ? Money(lines.Sum(l => l.Tax)) : string.Empty).SemiBold();
    });

    private static void Signature(IContainer container, string? lead, string name, string caption) => container.Column(col =>
    {
        if (lead != null)
            col.Item().Text(lead).SemiBold();
        col.Item().PaddingTop(lead == null ? 12 : 6).AlignCenter().Width(400).Column(sig =>
        {
            sig.Item().AlignCenter().MinHeight(10).Text(name.ToUpperInvariant()).SemiBold();
            sig.Item().LineHorizontal(0.8f);
            sig.Item().AlignCenter().Text(caption).FontSize(6).FontColor(Colors.Grey.Darken2);
        });
        col.Item().PaddingTop(3).Row(row =>
        {
            row.Spacing(4);
            foreach (string box in new[] { "Tax Agent Accreditation No./Attorney's Roll No. (if applicable)", "Date of Issue (MM/DD/YYYY)", "Date of Expiry (MM/DD/YYYY)" })
            {
                row.RelativeItem(box.StartsWith("Tax", StringComparison.Ordinal) ? 2 : 1).Border(0.5f).BorderColor(Colors.Grey.Medium).PaddingVertical(1.5f).PaddingHorizontal(4)
                    .MinHeight(17).Text(box).FontSize(6).FontColor(Colors.Grey.Darken2);
            }
        });
    });

    private static void Foot(IContainer container, BirHeader header) => container.Column(col =>
    {
        col.Item().LineHorizontal(0.5f).LineColor(Colors.Grey.Lighten1);
        col.Item().PaddingTop(3).Row(row =>
        {
            row.RelativeItem().Column(left =>
            {
                left.Item().Text($"{header.RegisteredName}   {header.TinLine}").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                left.Item().Text($"{header.SoftwareLine}   {header.GeneratedLine}").FontSize(6.5f).FontColor(Colors.Grey.Darken2);
                if (header.AcLine != null)
                    left.Item().Text(header.AcLine).FontSize(6.5f).FontColor(Colors.Grey.Darken2);
            });
            row.ConstantItem(80).AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(6.5f).FontColor(Colors.Grey.Darken2));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });
    });
}
