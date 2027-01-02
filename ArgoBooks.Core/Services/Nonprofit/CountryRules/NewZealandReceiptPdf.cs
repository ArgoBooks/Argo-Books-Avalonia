using System.Globalization;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>Prints a New Zealand donation receipt with the seven things IR255 asks for, or an acknowledgment for a gift of goods, in English.</summary>
public static class NewZealandReceiptPdf
{
    public const string ReceiptTitle = "Donation receipt";
    public const string GoodsTitle = "Acknowledgment of a gift of goods";
    public const string DonationStatement = "This receipt is for a donation. Nothing was given to the donor in return.";
    public const string GoodsStatement = "This is a gift of goods, not a cash donation. It does not qualify for a donation tax credit.";

    public static byte[] Render(ReceiptPrint print)
    {
        ArgumentNullException.ThrowIfNull(print);
        var issuer = print.Issuer;
        var receipt = print.Receipt;
        var setup = print.Data.Settings.Company.Nonprofit;
        var gifts = TaxYearGifts.OnReceipt(print);
        var goods = receipt.Kind == DonationReceiptKind.NonCash;
        var charities = setup?.RegistrationNumber is { Length: > 0 } cc ? cc.Trim().ToUpperInvariant() : null;
        var ird = setup?.Field(NewZealandNonprofitRules.IrdKey) is { Length: > 0 } number ? NewZealandNonprofitRules.FormatIrd(number) : null;
        // New Zealand documents write their own dollars as $, where the app's currency list writes NZ$.
        string Format(decimal value) => string.Equals(issuer.Currency, "NZD", StringComparison.OrdinalIgnoreCase)
            ? "$" + value.ToString("#,##0.00", CultureInfo.InvariantCulture)
            : NonprofitPdf.Money(issuer, value);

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
                    row.RelativeItem().Column(c => Letterhead(c, issuer, null));
                    if (receipt.ReplacesNumber != null)
                        row.ConstantItem(110).AlignRight().Border(1).BorderColor(Accent).Padding(4).AlignCenter().Text("REPLACEMENT").SemiBold().FontColor(Accent);
                });
                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);
                col.Item().Text(goods ? GoodsTitle : ReceiptTitle).FontSize(15).SemiBold().FontColor(Accent);

                col.Item().PaddingTop(14).Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        if (charities != null)
                            Field(c, "Charities Services registration number", charities, 210);
                        if (ird != null)
                            Field(c, "IRD number", ird, 210);
                        Field(c, goods ? "Acknowledgment number" : "Receipt number", receipt.Number, 210);
                        Field(c, "Date issued", DayMonthYear(receipt.IssuedOn), 210);
                        if (receipt.ReplacesNumber != null)
                            Field(c, "Replacement for receipt", receipt.ReplacesNumber, 210);
                    });
                });

                col.Item().PaddingTop(16).Text("Donor").FontColor(Muted);
                col.Item().Text(print.Donor.Name).SemiBold();
                foreach (var line in DonorAddress(print.Donor.Address))
                    col.Item().Text(line);

                if (goods)
                    Goods(col, receipt, gifts);
                else
                    Donations(col, receipt, gifts, print.Ledger, Format);

                col.Item().PaddingTop(28).Element(e => e.Column(c => Signature(c, issuer, "Authorised signatory")));
                if (!goods)
                    col.Item().PaddingTop(14).Text("You can claim a tax credit of one third of your donations in myIR, or with form IR526, within four years of the end of the tax year. Keep this receipt.")
                        .FontSize(9).FontColor(Muted);
                var contact = string.Join("  ·  ", new[] { issuer.Email, issuer.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (contact.Length > 0)
                    col.Item().PaddingTop(4).Text(contact).FontSize(9).FontColor(Muted);
            });
        })).GeneratePdf(ms);
        return ms.ToArray();
    }

    private static void Donations(ColumnDescriptor col, DonationReceipt receipt, List<Revenue> gifts, NonprofitLedger ledger, Func<decimal, string> money)
    {
        col.Item().PaddingTop(18).Text(DonationStatement).SemiBold();
        var yearly = gifts.Count > 1;
        if (yearly)
            col.Item().PaddingTop(10).Text("Donations received in " + NewZealandNonprofitRules.TaxYearName(gifts[0].Date)).SemiBold();
        var bought = receipt.AdvantageAmount;
        if (gifts.Count > ManyGifts.Limit && bought == 0)
        {
            ManyGifts.Grid(col, gifts, ledger.GiftAmount, money, "Total donations", receipt.EligibleAmount);
            return;
        }
        col.Item().PaddingTop(yearly ? 6 : 12).Table(table =>
        {
            table.ColumnsDefinition(cols =>
            {
                cols.ConstantColumn(120);
                cols.RelativeColumn();
                cols.ConstantColumn(100);
            });
            table.Header(h =>
            {
                h.Cell().Element(HeaderCell).Text("Date received");
                h.Cell().Element(HeaderCell).Text("Donation");
                h.Cell().Element(HeaderCell).AlignRight().Text("Amount");
            });
            foreach (var gift in gifts)
            {
                var amount = ledger.GiftAmount(gift) - (bought > 0 ? ledger.AdvantageOf(gift) : 0);
                table.Cell().Element(BodyCell).Text(gift.Date.ToString("d/MM/yyyy", CultureInfo.InvariantCulture));
                table.Cell().Element(BodyCell).Text(string.IsNullOrWhiteSpace(gift.Description) || bought > 0 ? "Donation" : gift.Description);
                table.Cell().Element(BodyCell).AlignRight().Text(money(amount));
            }
            table.Cell().ColumnSpan(2).PaddingVertical(6).Text(yearly ? "Total donations" : "Amount of donation").SemiBold();
            table.Cell().PaddingVertical(6).AlignRight().Text(money(receipt.EligibleAmount)).SemiBold().FontSize(12);
        });
        // IRD's operational statement OS 22/04 asks for what bought a ticket or goods to be shown apart from the donation.
        if (bought > 0)
        {
            var what = string.IsNullOrWhiteSpace(receipt.AdvantageDescription) ? "Ticket, goods or subscription" : receipt.AdvantageDescription.Trim().TrimEnd('.');
            col.Item().PaddingTop(6).Text($"{what} {money(bought)}: not a donation").FontColor(Muted);
        }
    }

    private static void Goods(ColumnDescriptor col, DonationReceipt receipt, List<Revenue> gifts)
    {
        var day = gifts.FirstOrDefault()?.Date ?? receipt.GiftDate ?? receipt.IssuedOn;
        var what = (gifts.FirstOrDefault()?.Gift?.PropertyDescription ?? receipt.PropertyDescription ?? "Goods").Trim().TrimEnd('.');
        col.Item().PaddingTop(18).Text($"{what}, received {DayMonthYear(day)}.");
        col.Item().PaddingTop(8).Text(GoodsStatement).SemiBold();
    }
}
