using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Prints a Canadian official donation receipt with everything the CRA requires on one, in the order its sample receipts use.</summary>
public static class CraReceiptPdf
{
    public const string Title = "Official donation receipt for income tax purposes";
    public const string RegistrationFormat = "Charitable registration number {0}";
    public const string CraLine = "Canada Revenue Agency: canada.ca/charities-giving";
    public const string ReplacesFormat = "This receipt replaces receipt No. {0}, which is cancelled.";

    public static string FileName(DonationReceipt receipt) => $"Receipt-{receipt.Number}.pdf";

    public static byte[] Render(ReceiptIssuer issuer, DonationReceipt receipt, Customer donor, IReadOnlyList<Revenue> gifts, string? thankYou)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(donor);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(44);
            page.DefaultTextStyle(t => t.FontSize(10).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c => Letterhead(c, issuer,
                        issuer.RegistrationNumber == null ? null : string.Format(RegistrationFormat, issuer.RegistrationNumber)));
                    row.ConstantItem(190).AlignRight().AlignMiddle().Text(Title.ToUpperInvariant())
                        .FontSize(11).SemiBold().FontColor(Accent);
                });

                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                if (receipt.ReplacesNumber != null)
                    col.Item().PaddingBottom(8).Text(string.Format(ReplacesFormat, receipt.ReplacesNumber)).SemiBold();

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        Field(c, "Receipt number", receipt.Number);
                        Field(c, "Date issued", MonthDayYear(receipt.IssuedOn));
                        Field(c, "Location issued", issuer.Locality ?? string.Empty);
                        Field(c, receipt.GiftDate.HasValue ? "Date gift received" : "Year gifts received",
                            receipt.GiftDate is { } d ? MonthDayYear(d) : receipt.GiftYear.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    });
                    row.ConstantItem(20);
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text("Donor").FontColor(Muted);
                        c.Item().PaddingTop(3).Text(donor.Name).SemiBold();
                        foreach (var line in DonorAddress(donor.Address))
                            c.Item().Text(line);
                    });
                });

                col.Item().PaddingTop(16).Column(c =>
                {
                    if (receipt.Kind == DonationReceiptKind.NonCash)
                    {
                        Field(c, "Description of gift", receipt.PropertyDescription ?? string.Empty, 150);
                        if (receipt.AppraiserName != null)
                            Field(c, "Appraised by", $"{receipt.AppraiserName}, {receipt.AppraiserAddress}", 150);
                        c.Item().PaddingBottom(6);
                    }

                    AmountRow(c, receipt.Kind == DonationReceiptKind.NonCash ? "Fair market value of gift" : "Total amount of gift",
                        Money(issuer, receipt.GiftAmount));
                    AmountRow(c, receipt.AdvantageDescription is { } what ? $"Value of advantage ({what})" : "Value of advantage",
                        Money(issuer, receipt.AdvantageAmount));
                    AmountRow(c, "Eligible amount of gift for tax purposes", Money(issuer, receipt.EligibleAmount), strong: true);
                });

                col.Item().PaddingTop(18).Row(row =>
                {
                    row.RelativeItem().Column(c => Signature(c, issuer, "Authorized signature"));
                    row.RelativeItem().AlignBottom().AlignRight().Text(CraLine).FontSize(9).FontColor(Muted);
                });

                col.Item().PaddingVertical(18).LineHorizontal(0.75f).LineColor(Rule);

                if (gifts.Count > 1)
                {
                    col.Item().PaddingBottom(6).Text("Gifts included on this receipt").SemiBold();
                    col.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.ConstantColumn(120);
                            cols.RelativeColumn();
                            cols.ConstantColumn(90);
                        });
                        table.Header(h =>
                        {
                            h.Cell().Element(HeaderCell).Text("Date");
                            h.Cell().Element(HeaderCell).Text("Gift");
                            h.Cell().Element(HeaderCell).AlignRight().Text("Amount");
                        });
                        foreach (var gift in gifts.OrderBy(g => g.Date))
                        {
                            table.Cell().Element(BodyCell).Text(MonthDayYear(gift.Date));
                            table.Cell().Element(BodyCell).Text(gift.Description);
                            table.Cell().Element(BodyCell).AlignRight().Text(Money(issuer, NonprofitLedger.AmountOf(gift)));
                        }
                    });
                }

                if (!string.IsNullOrWhiteSpace(thankYou))
                    col.Item().PaddingTop(14).Text(thankYou).FontColor(Muted);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }
}
