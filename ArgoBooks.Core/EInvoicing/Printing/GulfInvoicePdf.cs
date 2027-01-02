using System.Globalization;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.EInvoicing.Printing;

/// <summary>A labelled value on a Gulf invoice, with its Arabic label where the invoice is bilingual.</summary>
public sealed record GulfField(string English, string? Arabic, string Value);

/// <summary>A party on the invoice: its name in each language and the fields printed under it.</summary>
public sealed record GulfParty(string Heading, string? HeadingArabic, string Name, string? NameArabic, IReadOnlyList<GulfField> Fields);

/// <summary>A line of the invoice, with its amounts already worked out.</summary>
public sealed record GulfLine(string Description, string? DescriptionArabic, decimal Quantity, decimal UnitPrice, decimal Taxable, decimal Rate, decimal Vat)
{
    public decimal Total => Taxable + Vat;
}

/// <summary>A row of the totals box.</summary>
public sealed record GulfTotal(string English, string? Arabic, decimal Amount, bool Strong = false);

/// <summary>Everything a printed Saudi or UAE invoice shows, in the order it shows it.</summary>
public sealed record GulfPrintout
{
    public required string Title { get; init; }
    public string? TitleArabic { get; init; }
    public required GulfParty Seller { get; init; }
    public GulfParty? Buyer { get; init; }
    public required IReadOnlyList<GulfField> Details { get; init; }
    public required IReadOnlyList<GulfLine> Lines { get; init; }
    public required IReadOnlyList<GulfTotal> Totals { get; init; }
    public required string Currency { get; init; }
    public string? CurrencyArabic { get; init; }

    /// <summary>A simplified invoice shows each line's total with VAT only, as ZATCA allows for sales to consumers.</summary>
    public bool LinesWithVatOnly { get; init; }

    /// <summary>Prints every label in Arabic beside the English, as Saudi law asks of every invoice.</summary>
    public bool Bilingual { get; init; }

    public string? Qr { get; init; }
    public GulfField? QrCaption { get; init; }

    /// <summary>A reference printed above the lines, such as the invoice a credit note relates to.</summary>
    public GulfField? Reference { get; init; }

    public IReadOnlyList<GulfField> Footer { get; init; } = [];
}

/// <summary>Draws a Saudi invoice in Arabic and English, or a UAE tax invoice in English, as a PDF/A-3b.</summary>
public static class GulfInvoicePdf
{
    public static byte[] Render(GulfPrintout printout)
    {
        QuestPdfSetup.Apply();
        var drawing = new Drawing(printout);
        return Document.Create(drawing.Compose)
            .WithMetadata(new DocumentMetadata
            {
                Title = printout.Title,
                Author = printout.Seller.Name,
                Subject = printout.Title,
                Creator = "Argo Books",
                Producer = "Argo Books"
            })
            .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_3B })
            .GeneratePdf();
    }

    private sealed class Drawing(GulfPrintout p)
    {
        private static readonly Color Ink = Color.FromHex("#1F2933");
        private static readonly Color Muted = Color.FromHex("#5B6770");
        private static readonly Color Rule = Color.FromHex("#D5DBE0");
        private static readonly Color Band = Color.FromHex("#F3F5F7");
        private static readonly Color Accent = Color.FromHex("#1D4E89");

        // Segoe UI and Tahoma carry the Arabic letters on Windows; Noto Sans Arabic and DejaVu Sans do on macOS and Linux.
        private static readonly string[] Fonts = ["Segoe UI", "Tahoma", "Noto Sans Arabic", "Geeza Pro", "DejaVu Sans", "Lato"];

        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(32);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(s => s.FontSize(8.5f).FontColor(Ink).FontFamily(Fonts));
            page.Header().Element(Header);
            page.Content().PaddingTop(14).Column(column =>
            {
                column.Spacing(12);
                column.Item().Element(Parties);
                if (p.Buyer != null)
                    column.Item().Element(c => Details(c, 2));
                if (p.Reference != null)
                    column.Item().Element(c => Reference(c, p.Reference));
                column.Item().Element(Lines);
                column.Item().Element(TotalsAndQr);
            });
            page.Footer().Element(Footer);
        });

        private void Header(IContainer container) => container.BorderBottom(2).BorderColor(Accent).PaddingBottom(10).Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                c.Item().Text(p.Seller.Name).FontSize(13).SemiBold();
                if (p.Seller.NameArabic != null)
                    c.Item().AlignLeft().ContentFromRightToLeft().Text(p.Seller.NameArabic).FontSize(12).SemiBold();
            });
            row.RelativeItem().AlignRight().Column(c =>
            {
                if (p.Bilingual && p.TitleArabic != null)
                    c.Item().AlignRight().ContentFromRightToLeft().Text(p.TitleArabic).FontSize(18).Bold().FontColor(Accent);
                c.Item().AlignRight().Text(p.Title).FontSize(p.Bilingual ? 13 : 18).SemiBold().FontColor(Accent);
            });
        });

        private void Parties(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().Element(c => Party(c, p.Seller));
            row.ConstantItem(14);
            // A simplified invoice names no buyer, so its details take the buyer's place beside the seller.
            if (p.Buyer != null)
                row.RelativeItem().Element(c => Party(c, p.Buyer));
            else
                row.RelativeItem().AlignTop().Element(c => Details(c, 1));
        });

        private void Party(IContainer container, GulfParty party) => container.Border(0.75f).BorderColor(Rule).Column(c =>
        {
            c.Item().Background(Band).PaddingVertical(5).PaddingHorizontal(8).Row(r =>
            {
                r.RelativeItem().Text(party.Heading).SemiBold();
                if (p.Bilingual && party.HeadingArabic != null)
                    r.RelativeItem().AlignRight().ContentFromRightToLeft().Text(party.HeadingArabic).SemiBold();
            });
            c.Item().PaddingHorizontal(8).PaddingVertical(6).Column(inner =>
            {
                inner.Spacing(3);
                inner.Item().Element(x => Labelled(x, new GulfField("Name", "الاسم", party.Name), party.NameArabic));
                foreach (var field in party.Fields)
                    inner.Item().Element(x => Labelled(x, field, null));
            });
        });

        // English label on the left, the value in the middle and the Arabic label on the right, as bilingual Saudi invoices lay them out.
        private void Labelled(IContainer container, GulfField field, string? valueArabic) => container.Row(r =>
        {
            r.ConstantItem(p.Bilingual ? 74 : 96).Text(field.English).FontColor(Muted);
            r.RelativeItem().PaddingHorizontal(4).Column(v =>
            {
                v.Item().AlignCenter().Text(field.Value);
                if (valueArabic != null)
                    v.Item().AlignCenter().ContentFromRightToLeft().Text(valueArabic);
            });
            if (p.Bilingual)
                r.ConstantItem(84).AlignRight().ContentFromRightToLeft().Text(field.Arabic ?? string.Empty).FontColor(Muted);
        });

        private void Details(IContainer container, int perRow) => container.Border(0.75f).BorderColor(Rule).Padding(8).Column(c =>
        {
            c.Spacing(3);
            var pairs = p.Details.Chunk(perRow).ToList();
            foreach (var pair in pairs)
            {
                if (perRow == 1)
                {
                    c.Item().Element(x => Labelled(x, pair[0], null));
                    continue;
                }
                c.Item().Row(r =>
                {
                    r.RelativeItem().Element(x => Labelled(x, pair[0], null));
                    r.ConstantItem(18);
                    if (pair.Length > 1)
                        r.RelativeItem().Element(x => Labelled(x, pair[1], null));
                    else
                        r.RelativeItem();
                });
            }
        });

        private void Reference(IContainer container, GulfField reference) => container.Background(Band).Padding(8).Column(c =>
        {
            c.Item().Text(reference.English + " " + reference.Value).SemiBold();
            if (p.Bilingual && reference.Arabic != null)
                c.Item().AlignRight().ContentFromRightToLeft().Text(reference.Arabic).SemiBold();
        });

        private void Lines(IContainer container) => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(3.2f);
                columns.RelativeColumn(1.1f);
                columns.RelativeColumn(0.7f);
                if (!p.LinesWithVatOnly)
                {
                    columns.RelativeColumn(1.3f);
                    columns.RelativeColumn(0.8f);
                    columns.RelativeColumn(1.1f);
                }
                columns.RelativeColumn(1.3f);
            });

            table.Header(header =>
            {
                Head(header.Cell(), "Description", "الوصف", left: true);
                Head(header.Cell(), p.LinesWithVatOnly ? "Unit price incl. VAT" : "Unit price", p.LinesWithVatOnly ? "سعر الوحدة شامل الضريبة" : "سعر الوحدة");
                Head(header.Cell(), "Qty", "الكمية");
                if (!p.LinesWithVatOnly)
                {
                    Head(header.Cell(), "Taxable amount", "المبلغ الخاضع للضريبة");
                    Head(header.Cell(), "VAT rate", "نسبة الضريبة");
                    Head(header.Cell(), "VAT amount", "مبلغ الضريبة");
                }
                Head(header.Cell(), "Total incl. VAT", "المجموع شامل الضريبة");
            });

            foreach (var line in p.Lines)
            {
                table.Cell().Element(Cell).Column(c =>
                {
                    if (p.Bilingual && line.DescriptionArabic != null)
                        c.Item().AlignRight().ContentFromRightToLeft().Text(line.DescriptionArabic);
                    c.Item().Text(line.Description);
                });
                var unit = p.LinesWithVatOnly && line.Quantity != 0 ? Math.Round(line.Total / line.Quantity, 2) : line.UnitPrice;
                table.Cell().Element(Cell).AlignRight().Text(Money(unit));
                table.Cell().Element(Cell).AlignCenter().Text(line.Quantity.ToString("0.##", CultureInfo.InvariantCulture));
                if (!p.LinesWithVatOnly)
                {
                    table.Cell().Element(Cell).AlignRight().Text(Money(line.Taxable));
                    table.Cell().Element(Cell).AlignCenter().Text(line.Rate.ToString("0.##", CultureInfo.InvariantCulture) + "%");
                    table.Cell().Element(Cell).AlignRight().Text(Money(line.Vat));
                }
                table.Cell().Element(Cell).AlignRight().Text(Money(line.Total)).SemiBold();
            }
        });

        private void Head(IContainer container, string english, string arabic, bool left = false) =>
            container.Background(Accent).PaddingVertical(4).PaddingHorizontal(4).Column(c =>
            {
                if (p.Bilingual)
                    c.Item().Element(x => left ? x.AlignRight() : x.AlignCenter()).Text(arabic).FontSize(7.5f).FontColor(Colors.White);
                c.Item().Element(x => left ? x.AlignLeft() : x.AlignCenter()).Text(english).FontSize(7.5f).SemiBold().FontColor(Colors.White);
            });

        private static IContainer Cell(IContainer container) =>
            container.BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).PaddingHorizontal(4).AlignMiddle();

        private void TotalsAndQr(IContainer container) => container.Row(row =>
        {
            if (p.Qr != null)
            {
                row.ConstantItem(118).Column(c =>
                {
                    c.Item().Width(110).Height(110).Image(QrCodes.Png(p.Qr, 8));
                    if (p.QrCaption is { } caption)
                    {
                        c.Item().PaddingTop(2).Text(caption.English).FontSize(7).FontColor(Muted);
                        if (p.Bilingual && caption.Arabic != null)
                            c.Item().AlignRight().ContentFromRightToLeft().Text(caption.Arabic).FontSize(7).FontColor(Muted);
                    }
                });
                row.ConstantItem(10);
            }
            row.RelativeItem();
            row.ConstantItem(p.Bilingual ? 330 : 250).AlignTop().Border(0.75f).BorderColor(Rule).Column(c =>
            {
                foreach (var total in p.Totals)
                {
                    c.Item().Element(x => total.Strong ? x.Background(Band) : x).BorderBottom(0.5f).BorderColor(Rule)
                        .PaddingVertical(5).PaddingHorizontal(8).Row(r =>
                        {
                            r.RelativeItem(1.4f).Text(total.English).FontColor(total.Strong ? Ink : Muted).SemiBold();
                            r.RelativeItem().AlignRight().Text(Money(total.Amount) + " " + p.Currency).SemiBold();
                            if (p.Bilingual)
                                r.RelativeItem(1.6f).PaddingLeft(6).AlignRight().ContentFromRightToLeft().Text(total.Arabic ?? string.Empty).FontColor(total.Strong ? Ink : Muted).SemiBold();
                        });
                }
            });
        });

        private void Footer(IContainer container) => container.BorderTop(0.75f).BorderColor(Rule).PaddingTop(6).Column(c =>
        {
            foreach (var line in p.Footer)
            {
                c.Item().Row(r =>
                {
                    r.RelativeItem().Text(line.English + (line.Value.Length > 0 ? " " + line.Value : string.Empty)).FontSize(7).FontColor(Muted);
                    if (p.Bilingual && line.Arabic != null)
                        r.RelativeItem().AlignRight().ContentFromRightToLeft().Text(line.Arabic).FontSize(7).FontColor(Muted);
                });
            }
        });

        private static string Money(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);
    }
}
