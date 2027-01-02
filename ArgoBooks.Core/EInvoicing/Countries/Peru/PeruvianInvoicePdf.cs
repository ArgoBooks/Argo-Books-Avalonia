using System.Globalization;
using ArgoBooks.Core.Services;
using QRCoder;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.EInvoicing.Peruvian;

/// <summary>Draws the representación impresa of a comprobante in Spanish: facturas and notes on A4, boletas as an 80 mm till ticket.</summary>
public static class PeruvianInvoicePdf
{
    private static readonly CultureInfo Peru = CultureInfo.GetCultureInfo("es-PE");

    public static byte[] Render(PeruvianPrintout printout, bool ticket, string? primaryHex = null, byte[]? logo = null)
    {
        QuestPdfSetup.Apply();
        var primary = ColorOf(primaryHex, Color.FromHex("#1F4E79"));
        var title = PeruDocuments.Name(printout.Type);
        var document = Document.Create(container =>
        {
            if (ticket)
                new Ticket(printout).Compose(container);
            else
                new Sheet(printout, primary, logo).Compose(container);
        }).WithMetadata(new DocumentMetadata
        {
            Title = $"{title} {printout.Number}",
            Author = printout.LegalName,
            Subject = $"{title} {printout.Number}",
            Creator = "Argo Books",
            Producer = "Argo Books"
        });
        return document.GeneratePdf();
    }

    /// <summary>An amount as Peruvian comprobantes print it, such as S/ 1,299.50.</summary>
    public static string Money(decimal amount, string currency = "PEN") =>
        (currency == "USD" ? "US$ " : "S/ ") + amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static string Plain(decimal amount) => amount.ToString("#,##0.00", CultureInfo.InvariantCulture);

    public static string Date(DateTime date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static string Quantity(decimal quantity) => quantity.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Rate(decimal rate) => rate.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    private static string CurrencyName(string currency) => currency == "USD" ? "DÓLARES AMERICANOS" : "SOLES";

    private static string IdLabel(string type) => type switch
    {
        PeruDocuments.Ruc => "RUC",
        PeruDocuments.Dni => "DNI",
        "4" => "C.E.",
        "7" => "Pasaporte",
        _ => "Doc."
    };

    // SUNAT asks for error correction level Q on the printed code (RS 117-2017 anexo B).
    private static byte[]? Qr(string? text) => string.IsNullOrWhiteSpace(text) ? null : QrCodes.Png(text, 8, QRCodeGenerator.ECCLevel.Q);

    private static Color ColorOf(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return fallback;
        try
        {
            return Color.FromHex(hex.Trim());
        }
        catch (ArgumentException)
        {
            return fallback;
        }
    }

    /// <summary>A factura or note on A4, with the RUC box top right and the QR code, hash and legend at the foot.</summary>
    private sealed class Sheet(PeruvianPrintout p, Color primary, byte[]? logo)
    {
        private static Color Ink => Colors.Grey.Darken4;
        private static Color Muted => Colors.Grey.Darken1;
        private static Color Rule => Colors.Grey.Lighten1;

        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(34);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(s => s.FontSize(9).FontColor(Ink).FontFamily("Lato"));
            page.Header().Element(Header);
            page.Content().PaddingTop(14).Column(column =>
            {
                column.Spacing(12);
                column.Item().Element(Buyer);
                if (p.IsNote)
                    column.Item().Element(Modifies);
                column.Item().Element(Lines);
                column.Item().Element(Totals);
                if (p.OnCredit && p.Instalments.Count > 0)
                    column.Item().Element(Credit);
                if (!string.IsNullOrWhiteSpace(p.Notes))
                    column.Item().Element(Notes);
            });
            page.Footer().Element(Footer);
        });

        private void Header(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                if (logo != null)
                    c.Item().Height(46).AlignLeft().Image(logo).FitHeight();
                else
                    c.Item().Text(p.TradeName).FontSize(17).Bold().FontColor(primary);
                c.Item().PaddingTop(4).Text(p.LegalName).SemiBold();
                foreach (var line in p.SellerLines)
                    c.Item().Text(line).FontColor(Muted);
            });
            row.ConstantItem(24);
            row.ConstantItem(200).Border(1.5f).BorderColor(primary).Column(box =>
            {
                box.Item().PaddingTop(10).AlignCenter().Text($"R.U.C. {p.Ruc}").FontSize(11).SemiBold();
                box.Item().PaddingVertical(6).Background(primary).AlignCenter()
                    .Text(PeruDocuments.Name(p.Type).ToUpper(Peru)).FontSize(10.5f).Bold().FontColor(Colors.White);
                box.Item().PaddingBottom(10).AlignCenter().Text(p.Number).FontSize(13).Bold();
            });
        });

        private void Buyer(IContainer container) => container.Border(0.75f).BorderColor(Rule).Padding(10).Row(row =>
        {
            row.RelativeItem(3).Column(c =>
            {
                Pair(c, "Señor(es)", p.BuyerName, strong: true);
                if (!string.IsNullOrWhiteSpace(p.BuyerId))
                    Pair(c, IdLabel(p.BuyerIdType), p.BuyerId!);
                if (!string.IsNullOrWhiteSpace(p.BuyerAddress))
                    Pair(c, "Dirección", p.BuyerAddress!);
            });
            row.ConstantItem(16);
            row.RelativeItem(2).Column(c =>
            {
                Pair(c, "Fecha de emisión", Date(p.IssuedAt));
                if (p.DueDate is { } due)
                    Pair(c, "Fecha de vencimiento", Date(due));
                Pair(c, "Moneda", CurrencyName(p.Currency));
                if (!p.IsNote)
                    Pair(c, "Forma de pago", p.OnCredit ? "Crédito" : "Contado");
            });
        });

        private void Modifies(IContainer container) => container.Background(Colors.Grey.Lighten4).Padding(10).Column(c =>
        {
            var modifies = p.ModifiesType is { } type ? PeruDocuments.Name(type) : "Comprobante";
            Pair(c, "Documento que modifica", p.ModifiesDate is { } on ? $"{modifies} {p.ModifiesNumber}, del {Date(on)}" : $"{modifies} {p.ModifiesNumber}");
            Pair(c, p.Type == PeruDocumentType.DebitNote ? "Tipo de nota de débito" : "Tipo de nota de crédito",
                string.IsNullOrWhiteSpace(p.ReasonName) ? p.ReasonCode ?? string.Empty : $"{p.ReasonCode} · {p.ReasonName}");
            if (!string.IsNullOrWhiteSpace(p.ReasonText))
                Pair(c, "Motivo o sustento", p.ReasonText!);
        });

        private static void Pair(ColumnDescriptor column, string label, string value, bool strong = false) =>
            column.Item().PaddingVertical(1.5f).Row(row =>
            {
                row.ConstantItem(122).Text(label + ":").FontColor(Muted);
                var text = row.RelativeItem().Text(value);
                if (strong)
                    text.SemiBold();
            });

        private void Lines(IContainer container) => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(42);
                columns.ConstantColumn(44);
                columns.RelativeColumn();
                columns.ConstantColumn(68);
                columns.ConstantColumn(68);
                columns.ConstantColumn(76);
            });
            table.Header(header =>
            {
                header.Cell().Element(Head).AlignRight().Text("CANT.");
                header.Cell().Element(Head).AlignCenter().Text("U.M.");
                header.Cell().Element(Head).Text("DESCRIPCIÓN");
                header.Cell().Element(Head).AlignRight().Text("V. UNITARIO");
                header.Cell().Element(Head).AlignRight().Text("P. UNITARIO");
                header.Cell().Element(Head).AlignRight().Text("VALOR VENTA");
            });
            foreach (var line in p.Lines)
            {
                table.Cell().Element(Cell).AlignRight().Text(Quantity(line.Quantity));
                table.Cell().Element(Cell).AlignCenter().Text(line.Unit);
                table.Cell().Element(Cell).Text(line.Description);
                table.Cell().Element(Cell).AlignRight().Text(Plain(line.UnitValue));
                table.Cell().Element(Cell).AlignRight().Text(Plain(line.UnitPrice));
                table.Cell().Element(Cell).AlignRight().Text(Plain(line.Value));
            }
        });

        private IContainer Head(IContainer container) => container.Background(primary).PaddingVertical(5).PaddingHorizontal(4)
            .DefaultTextStyle(s => s.FontColor(Colors.White).SemiBold().FontSize(8));

        private static IContainer Cell(IContainer container) => container.BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).PaddingHorizontal(4);

        private void Totals(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().PaddingTop(2).PaddingRight(20).Text(PeruWords.Amount(p.Total, p.Currency)).SemiBold();
            row.ConstantItem(230).Column(c =>
            {
                Total(c, "OP. GRAVADA", p.Gravada);
                if (p.Exonerada != 0)
                    Total(c, "OP. EXONERADA", p.Exonerada);
                if (p.Inafecta != 0)
                    Total(c, "OP. INAFECTA", p.Inafecta);
                Total(c, $"IGV ({Rate(p.IgvRate)})", p.Igv);
                c.Item().PaddingVertical(3).LineHorizontal(1).LineColor(primary);
                Total(c, "IMPORTE TOTAL", p.Total, strong: true);
            });
        });

        private void Total(ColumnDescriptor column, string label, decimal amount, bool strong = false) =>
            column.Item().PaddingVertical(1.5f).Row(row =>
            {
                var left = row.RelativeItem().Text(label);
                var right = row.ConstantItem(100).AlignRight().Text(Money(amount, p.Currency));
                if (strong)
                {
                    left.Bold().FontColor(primary);
                    right.Bold().FontColor(primary);
                }
            });

        private void Credit(IContainer container) => container.Border(0.75f).BorderColor(Rule).Padding(10).Column(c =>
        {
            c.Item().Text("INFORMACIÓN DEL CRÉDITO").FontSize(8).SemiBold().FontColor(primary);
            c.Item().PaddingTop(4).Text($"Monto neto pendiente de pago: {Money(p.Instalments.Sum(i => i.Amount), p.Currency)}");
            c.Item().Text($"Total de cuotas: {p.Instalments.Count}");
            c.Item().PaddingTop(6).Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(70);
                    columns.ConstantColumn(140);
                    columns.ConstantColumn(100);
                });
                table.Cell().Element(Small).Text("N° cuota").FontColor(Muted);
                table.Cell().Element(Small).Text("Fecha de vencimiento").FontColor(Muted);
                table.Cell().Element(Small).AlignRight().Text("Monto").FontColor(Muted);
                foreach (var instalment in p.Instalments)
                {
                    table.Cell().Element(Small).Text(instalment.Number.ToString("000", CultureInfo.InvariantCulture));
                    table.Cell().Element(Small).Text(Date(instalment.DueDate));
                    table.Cell().Element(Small).AlignRight().Text(Money(instalment.Amount, p.Currency));
                }
            });
        });

        private static IContainer Small(IContainer container) => container.PaddingVertical(2);

        private void Notes(IContainer container) => container.Column(c =>
        {
            c.Item().Text("OBSERVACIONES").FontSize(8).SemiBold().FontColor(primary);
            c.Item().Text(p.Notes!);
        });

        private void Footer(IContainer container) => container.Column(c =>
        {
            c.Item().LineHorizontal(0.75f).LineColor(Rule);
            c.Item().PaddingTop(8).Row(row =>
            {
                if (Qr(p.QrText) is { } qr)
                {
                    row.ConstantItem(82).Height(82).Image(qr).FitArea();
                    row.ConstantItem(14);
                }
                row.RelativeItem().AlignMiddle().Column(text =>
                {
                    text.Item().Text(PeruDocuments.Legend(p.Type)).SemiBold();
                    if (!string.IsNullOrWhiteSpace(p.Hash))
                        text.Item().PaddingTop(2).Text($"Resumen: {p.Hash}").FontColor(Muted);
                    if (!string.IsNullOrWhiteSpace(p.Link))
                        text.Item().PaddingTop(2).Text($"Consulte su documento en {p.Link}").FontColor(Muted);
                    text.Item().PaddingTop(2).Text("Emitido mediante Nubefact, operador de servicios electrónicos autorizado por la SUNAT.").FontSize(8).FontColor(Muted);
                });
            });
        });
    }

    /// <summary>A boleta as the till prints it: 80 mm wide, as long as its lines need.</summary>
    private sealed class Ticket(PeruvianPrintout p)
    {
        public void Compose(IDocumentContainer container) => container.Page(page =>
        {
            page.ContinuousSize(80, Unit.Millimetre);
            page.MarginHorizontal(12);
            page.MarginVertical(14);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(s => s.FontSize(8).FontColor(Colors.Black).FontFamily("Lato"));
            page.Content().Column(c =>
            {
                c.Spacing(2);
                c.Item().AlignCenter().Text(p.TradeName.ToUpper(Peru)).FontSize(10.5f).Bold();
                c.Item().AlignCenter().Text(p.LegalName);
                c.Item().AlignCenter().Text($"RUC {p.Ruc}");
                foreach (var line in p.SellerLines)
                    c.Item().AlignCenter().Text(line).FontSize(7.5f);
                Dashes(c);
                c.Item().AlignCenter().Text(PeruDocuments.Name(p.Type).ToUpper(Peru)).Bold();
                c.Item().AlignCenter().Text(p.Number).FontSize(10).Bold();
                Dashes(c);
                Pair(c, "Fecha", $"{Date(p.IssuedAt)} {p.IssuedAt.ToString("HH:mm", CultureInfo.InvariantCulture)}");
                if (!string.IsNullOrWhiteSpace(p.TableNote))
                    Pair(c, "Atención", p.TableNote!);
                Pair(c, "Cliente", p.BuyerName);
                if (!string.IsNullOrWhiteSpace(p.BuyerId))
                    Pair(c, IdLabel(p.BuyerIdType), p.BuyerId!);
                Dashes(c);
                c.Item().Row(row =>
                {
                    row.ConstantItem(30).Text("CANT.").SemiBold();
                    row.RelativeItem().Text("DESCRIPCIÓN").SemiBold();
                    row.ConstantItem(46).AlignRight().Text("IMPORTE").SemiBold();
                });
                foreach (var line in p.Lines)
                {
                    c.Item().Row(row =>
                    {
                        row.ConstantItem(30).Text(Quantity(line.Quantity));
                        row.RelativeItem().Column(d =>
                        {
                            d.Item().Text(line.Description);
                            if (line.Quantity != 1)
                                d.Item().Text($"{Quantity(line.Quantity)} x {Plain(line.UnitPrice)}").FontSize(7).FontColor(Colors.Grey.Darken2);
                        });
                        row.ConstantItem(46).AlignRight().Text(Plain(line.Amount));
                    });
                }
                Dashes(c);
                Total(c, "OP. GRAVADA", p.Gravada);
                if (p.Exonerada != 0)
                    Total(c, "OP. EXONERADA", p.Exonerada);
                if (p.Inafecta != 0)
                    Total(c, "OP. INAFECTA", p.Inafecta);
                Total(c, $"IGV ({Rate(p.IgvRate)})", p.Igv);
                Total(c, "IMPORTE TOTAL", p.Total, strong: true);
                c.Item().PaddingTop(4).Text(PeruWords.Amount(p.Total, p.Currency)).FontSize(7.5f);
                Dashes(c);
                Pair(c, "Forma de pago", "Contado");
                if (!string.IsNullOrWhiteSpace(p.PaidWith))
                    Pair(c, "Medio de pago", p.PaidWith!);
                if (Qr(p.QrText) is { } qr)
                    c.Item().PaddingTop(8).AlignCenter().Width(96).Height(96).Image(qr).FitArea();
                c.Item().PaddingTop(6).AlignCenter().Text(PeruDocuments.Legend(p.Type)).FontSize(7.5f).SemiBold();
                if (!string.IsNullOrWhiteSpace(p.Hash))
                    c.Item().AlignCenter().Text($"Resumen: {p.Hash}").FontSize(7);
                if (!string.IsNullOrWhiteSpace(p.Link))
                    c.Item().AlignCenter().Text($"Consulte su documento en {p.Link}").FontSize(7);
                c.Item().PaddingTop(6).AlignCenter().Text("¡Gracias por su visita!").SemiBold();
            });
        });

        private static void Dashes(ColumnDescriptor column) => column.Item().PaddingVertical(4).LineHorizontal(0.5f).LineColor(Colors.Grey.Darken1);

        private static void Pair(ColumnDescriptor column, string label, string value) => column.Item().Row(row =>
        {
            row.ConstantItem(62).Text(label + ":");
            row.RelativeItem().Text(value);
        });

        private void Total(ColumnDescriptor column, string label, decimal amount, bool strong = false) => column.Item().Row(row =>
        {
            var left = row.RelativeItem().AlignRight().Text(label);
            var right = row.ConstantItem(64).AlignRight().Text(Money(amount, p.Currency));
            if (strong)
            {
                left.Bold().FontSize(9);
                right.Bold().FontSize(9);
            }
        });
    }
}
