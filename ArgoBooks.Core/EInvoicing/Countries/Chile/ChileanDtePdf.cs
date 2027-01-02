using System.Globalization;
using ArgoBooks.Core.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ArgoBooks.Core.EInvoicing.Chilean;

/// <summary>Draws a DTE's printed copy in Spanish as the SII's Manual de Muestras Impresas lays it out, with the cedible copy after a factura's original.</summary>
public static class ChileanDtePdf
{
    /// <summary>Ley 19.983's legend above the acuse de recibo box of the cedible copy.</summary>
    public const string AcuseLegend =
        "El acuse de recibo que se declara en este acto, de acuerdo a lo dispuesto en la letra b) del Art. 4°, y la letra c) del Art. 5° de la Ley 19.983, acredita que la entrega de mercaderías o servicio(s) prestado(s) ha(n) sido recibido(s).";

    private static readonly CultureInfo Chile = CultureInfo.GetCultureInfo("es-CL");
    private static readonly Color Red = Color.FromHex("#D0021B");

    public static byte[] Render(ChileanPrintout printout, bool withCedible = true, byte[]? logo = null)
    {
        QuestPdfSetup.Apply();
        var title = $"{DteTypes.Name(printout.DteType)} N° {printout.Folio}";
        return Document.Create(container =>
            {
                var sheet = new Sheet(printout, logo);
                sheet.Compose(container, cedible: false);
                if (withCedible && DteTypes.HasCedibleCopy(printout.DteType))
                    sheet.Compose(container, cedible: true);
            })
            .WithMetadata(new DocumentMetadata
            {
                Title = title, Author = printout.SellerName, Subject = title, Creator = "Argo Books", Producer = "Argo Books"
            })
            .GeneratePdf();
    }

    public static string Date(DateTime date) => date.ToString("d 'de' MMMM 'de' yyyy", Chile);

    private static string PaymentForm(int form) => form switch
    {
        2 => "Crédito",
        3 => "Sin costo",
        _ => "Contado"
    };

    private sealed class Sheet(ChileanPrintout p, byte[]? logo)
    {
        private static Color Ink => Colors.Grey.Darken4;
        private static Color Muted => Colors.Grey.Darken1;
        private static Color Rule => Colors.Grey.Lighten1;

        public void Compose(IDocumentContainer container, bool cedible) => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(40);
            page.PageColor(Colors.White);
            page.DefaultTextStyle(s => s.FontSize(9).FontColor(Ink).FontFamily("Lato"));
            page.Header().Element(Header);
            page.Content().PaddingTop(14).Column(column =>
            {
                column.Spacing(12);
                column.Item().Element(Buyer);
                if (p.References.Count > 0)
                    column.Item().Element(References);
                column.Item().Element(Lines);
                column.Item().Element(Totals);
                if (!string.IsNullOrWhiteSpace(p.Notes))
                    column.Item().Column(c =>
                    {
                        c.Item().Text("Observaciones").SemiBold();
                        c.Item().Text(p.Notes!);
                    });
            });
            page.Footer().Element(c => Footer(c, cedible));
        });

        private void Header(IContainer container) => container.Row(row =>
        {
            row.RelativeItem().Column(c =>
            {
                if (logo != null)
                    c.Item().Height(42).AlignLeft().Image(logo).FitHeight();
                c.Item().Text(p.SellerName).FontSize(13).Bold();
                if (!string.IsNullOrWhiteSpace(p.SellerGiro))
                    c.Item().PaddingTop(2).Text($"Giro: {p.SellerGiro}");
                foreach (var line in p.SellerLines)
                    c.Item().Text(line).FontColor(Muted);
            });
            row.ConstantItem(24);
            row.ConstantItem(210).Column(c =>
            {
                c.Item().Border(2).BorderColor(Red).PaddingVertical(10).PaddingHorizontal(8).Column(box =>
                {
                    box.Spacing(5);
                    box.Item().AlignCenter().Text($"R.U.T.: {p.SellerRut}").FontSize(12).Bold().FontColor(Red);
                    box.Item().AlignCenter().Text(DteTypes.BoxName(p.DteType)).FontSize(11.5f).Bold().FontColor(Red);
                    box.Item().AlignCenter().Text($"N° {p.Folio.ToString(CultureInfo.InvariantCulture)}").FontSize(12).Bold().FontColor(Red);
                });
                if (!string.IsNullOrWhiteSpace(p.SiiUnit))
                    c.Item().PaddingTop(4).AlignCenter().Text($"S.I.I. - {p.SiiUnit.ToUpper(Chile)}").FontSize(9.5f).Bold().FontColor(Red);
            });
        });

        private void Buyer(IContainer container) => container.Border(0.75f).BorderColor(Rule).Padding(10).Row(row =>
        {
            row.RelativeItem(3).Column(c =>
            {
                if (!string.IsNullOrWhiteSpace(p.BuyerName))
                    Pair(c, "Señor(es)", p.BuyerName, strong: true);
                if (!string.IsNullOrWhiteSpace(p.BuyerRut))
                    Pair(c, "R.U.T.", ChileRut.Format(p.BuyerRut));
                if (!p.IsBoleta && !string.IsNullOrWhiteSpace(p.BuyerGiro))
                    Pair(c, "Giro", p.BuyerGiro!);
                if (!string.IsNullOrWhiteSpace(p.BuyerAddress))
                    Pair(c, "Dirección", p.BuyerAddress!);
                if (!string.IsNullOrWhiteSpace(p.BuyerComuna))
                    Pair(c, "Comuna", p.BuyerComuna!);
                if (!string.IsNullOrWhiteSpace(p.BuyerCity))
                    Pair(c, "Ciudad", p.BuyerCity!);
                if (p.IsBoleta && string.IsNullOrWhiteSpace(p.BuyerName))
                    Pair(c, "Cliente", "Consumidor final");
            });
            row.ConstantItem(16);
            row.RelativeItem(2).Column(c =>
            {
                Pair(c, "Fecha de emisión", Date(p.IssueDate));
                if (!p.IsBoleta && p.DteType is not (DteTypes.CreditNote or DteTypes.DebitNote))
                    Pair(c, "Forma de pago", PaymentForm(p.PaymentForm));
                if (p.DueDate is { } due)
                    Pair(c, "Vencimiento", Date(due));
            });
        });

        private static void Pair(ColumnDescriptor column, string label, string value, bool strong = false) =>
            column.Item().PaddingVertical(1.5f).Row(row =>
            {
                row.ConstantItem(90).Text(label + ":").FontColor(Muted);
                var text = row.RelativeItem().Text(value);
                if (strong)
                    text.SemiBold();
            });

        private void References(IContainer container) => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(150);
                columns.ConstantColumn(80);
                columns.ConstantColumn(110);
                columns.RelativeColumn();
            });
            table.Header(header =>
            {
                header.Cell().Element(Head).Text("Documento de referencia");
                header.Cell().Element(Head).Text("Folio");
                header.Cell().Element(Head).Text("Fecha");
                header.Cell().Element(Head).Text("Razón");
            });
            foreach (var reference in p.References)
            {
                table.Cell().Element(Cell).Text(reference.TypeName);
                table.Cell().Element(Cell).Text(reference.Folio);
                table.Cell().Element(Cell).Text(reference.Date is { } on ? on.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : string.Empty);
                table.Cell().Element(Cell).Text(reference.Reason ?? string.Empty);
            }
        });

        private void Lines(IContainer container) => container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn();
                columns.ConstantColumn(52);
                columns.ConstantColumn(52);
                columns.ConstantColumn(84);
                columns.ConstantColumn(84);
            });
            table.Header(header =>
            {
                header.Cell().Element(Head).Text("Descripción");
                header.Cell().Element(Head).AlignRight().Text("Cantidad");
                header.Cell().Element(Head).Text("Unidad");
                header.Cell().Element(Head).AlignRight().Text("Precio unitario");
                header.Cell().Element(Head).AlignRight().Text("Valor");
            });
            foreach (var line in p.Lines)
            {
                table.Cell().Element(Cell).Text(line.Description);
                table.Cell().Element(Cell).AlignRight().Text(line.Quantity.ToString("0.##", Chile));
                table.Cell().Element(Cell).Text(line.Unit ?? string.Empty);
                table.Cell().Element(Cell).AlignRight().Text(ChileMoney.Format(line.UnitPrice));
                table.Cell().Element(Cell).AlignRight().Text(ChileMoney.Format(line.Amount));
            }
        });

        private static IContainer Head(IContainer container) => container.BorderBottom(1).BorderColor(Ink).PaddingVertical(4).PaddingHorizontal(4)
            .DefaultTextStyle(s => s.SemiBold().FontSize(8.5f));

        private static IContainer Cell(IContainer container) => container.BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).PaddingHorizontal(4);

        private void Totals(IContainer container) => container.Row(row =>
        {
            row.RelativeItem();
            row.ConstantItem(220).Border(0.75f).BorderColor(Rule).Padding(8).Column(c =>
            {
                if (p.Exento != 0 || DteTypes.IsExempt(p.DteType))
                    Total(c, "Monto exento", p.Exento);
                if (!DteTypes.IsExempt(p.DteType))
                {
                    Total(c, "Monto neto", p.Neto);
                    Total(c, "I.V.A. 19%", p.Iva);
                }
                c.Item().PaddingVertical(3).LineHorizontal(1).LineColor(Ink);
                Total(c, "Total", p.Total, strong: true);
            });
        });

        private static void Total(ColumnDescriptor column, string label, decimal amount, bool strong = false) =>
            column.Item().PaddingVertical(1.5f).Row(row =>
            {
                var left = row.RelativeItem().Text(label);
                var right = row.ConstantItem(100).AlignRight().Text(ChileMoney.Format(amount));
                if (strong)
                {
                    left.Bold().FontSize(10.5f);
                    right.Bold().FontSize(10.5f);
                }
            });

        private void Footer(IContainer container, bool cedible) => container.Row(row =>
        {
            // The timbre sits at least 2 cm from the page's left edge (Manual de Muestras Impresas).
            row.ConstantItem(18);
            row.ConstantItem(230).Column(c =>
            {
                if (p.Timbre is { Length: > 0 } timbre)
                    c.Item().Width(230).Image(timbre).FitWidth();
                c.Item().PaddingTop(3).AlignCenter().Text("Timbre Electrónico SII").FontSize(8.5f).SemiBold();
                c.Item().AlignCenter().Text($"Res. {p.ResolutionNumber.ToString(CultureInfo.InvariantCulture)} de {p.ResolutionYear.ToString(CultureInfo.InvariantCulture)} - Verifique documento: www.sii.cl")
                    .FontSize(8);
            });
            row.ConstantItem(20);
            row.RelativeItem().AlignBottom().Column(c =>
            {
                if (!cedible)
                    return;
                c.Item().Border(0.75f).BorderColor(Ink).Padding(8).Column(box =>
                {
                    box.Spacing(7);
                    box.Item().Text("Nombre: ____________________________");
                    box.Item().Row(r =>
                    {
                        r.RelativeItem().Text("R.U.T.: ______________");
                        r.RelativeItem().Text("Fecha: ____________");
                    });
                    box.Item().Row(r =>
                    {
                        r.RelativeItem().Text("Recinto: ____________");
                        r.RelativeItem().Text("Firma: ____________");
                    });
                    box.Item().Text(AcuseLegend).FontSize(6.5f).FontColor(Muted);
                });
                c.Item().PaddingTop(6).AlignRight().Text("CEDIBLE").FontSize(14).Bold();
            });
        });
    }
}
