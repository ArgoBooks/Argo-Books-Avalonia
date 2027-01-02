using ArgoBooks.Core.Data;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Prints a donation receipt with no tax wording, for a country whose law fixes none: the organization, the donor, each gift and the total, in the app's language.</summary>
public static class PlainReceiptPdf
{
    public static byte[] Render(ReceiptPrint print)
    {
        ArgumentNullException.ThrowIfNull(print);
        var t = print.T;
        var issuer = print.Issuer;
        var receipt = print.Receipt;
        // Month names would print in English whatever the app's language, so dates follow the company's own date setting.
        string Day(DateTime date) => DateFormats.Format(date, print.Data.Settings.Localization.DateFormat);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(48);
            page.DefaultTextStyle(s => s.FontSize(10).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c => Letterhead(c, issuer,
                        issuer.RegistrationNumber == null ? null : string.Format(t.Translate("Registration number {0}"), issuer.RegistrationNumber)));
                    row.ConstantItem(170).AlignRight().AlignMiddle().Text(t.Translate("Donation receipt").ToUpperInvariant())
                        .FontSize(13).SemiBold().FontColor(Accent);
                });

                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        Field(c, t.Translate("Receipt number"), receipt.Number);
                        Field(c, t.Translate("Date issued"), Day(receipt.IssuedOn));
                        Field(c, t.Translate("Gifts received in"), print.Year.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (receipt.ReplacesNumber != null)
                            Field(c, t.Translate("Replaces receipt"), receipt.ReplacesNumber);
                    });
                    row.ConstantItem(20);
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(t.Translate("Donor")).FontColor(Muted);
                        c.Item().PaddingTop(3).Text(print.Donor.Name).SemiBold();
                        foreach (var line in DonorAddress(print.Donor.Address))
                            c.Item().Text(line);
                    });
                });

                col.Item().PaddingTop(22).Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(120);
                        cols.RelativeColumn();
                        cols.ConstantColumn(100);
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeaderCell).Text(t.Translate("Date"));
                        h.Cell().Element(HeaderCell).Text(t.Translate("Gift"));
                        h.Cell().Element(HeaderCell).AlignRight().Text(t.Translate("Amount"));
                    });
                    foreach (var gift in print.Gifts.OrderBy(g => g.Date))
                    {
                        table.Cell().Element(BodyCell).Text(Day(gift.Date));
                        table.Cell().Element(BodyCell).Text(gift.Gift?.IsNonCash == true && gift.Gift.PropertyDescription != null
                            ? gift.Gift.PropertyDescription : gift.Description);
                        table.Cell().Element(BodyCell).AlignRight().Text(Money(issuer, NonprofitLedger.AmountOf(gift)));
                    }
                    table.Cell().ColumnSpan(2).PaddingVertical(6).Text(t.Translate("Total")).SemiBold();
                    table.Cell().PaddingVertical(6).AlignRight().Text(Money(issuer, receipt.GiftAmount)).SemiBold().FontSize(12);
                });

                col.Item().PaddingTop(18).Text(string.Format(t.Translate("Thank you for your support of {0} in {1}."), issuer.Name, print.Year))
                    .FontColor(Muted);

                if (!string.IsNullOrWhiteSpace(issuer.SignatoryName))
                    col.Item().PaddingTop(22).Column(c => Signature(c, issuer, issuer.Name));
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }
}
