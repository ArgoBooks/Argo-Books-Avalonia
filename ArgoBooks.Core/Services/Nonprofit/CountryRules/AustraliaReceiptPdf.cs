using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit.CountryRules;

/// <summary>Prints an Australian receipt for a gift or a fund-raising contribution with what ITAA 1997 s 30-228 requires, in the Act's English wording.</summary>
public static class AustraliaReceiptPdf
{
    public const string GiftTitle = "Receipt for a tax deductible gift";
    public const string ContributionTitle = "Receipt for a tax deductible contribution";

    // Only some gifts of property are deductible under item 1 of the table in section 30-15, so the heading doesn't say it is.
    public const string PropertyTitle = "Receipt for a gift of property";
    public const string GiftStatement = "This receipt is for a gift.";

    /// <summary>The statement for a ticket or entry to a fund-raising event, item 7 of the table in section 30-15.</summary>
    public static string EventStatement(string? what) =>
        $"This receipt is for a contribution made in return for a right to attend, or participate in, a fund-raising event{Of(what)}.";

    /// <summary>The statement for the winning bid at an auction at a fund-raising event, item 8 of the table in section 30-15.</summary>
    public static string AuctionStatement(string? what) =>
        "This receipt is for a contribution made by way of consideration for the supply of goods or services. The contribution was made because "
        + $"the contributor was the successful bidder at an auction that was, or was held at, a fund-raising event{Of(what)}.";

    private static string Of(string? what) => string.IsNullOrWhiteSpace(what) ? string.Empty : ": " + what.Trim().TrimEnd('.');

    public static byte[] Render(ReceiptPrint print)
    {
        ArgumentNullException.ThrowIfNull(print);
        var issuer = print.Issuer;
        var receipt = print.Receipt;
        var gifts = TaxYearGifts.OnReceipt(print);
        var legalName = print.Data.Settings.Company.Name;
        var abn = print.Data.Settings.Company.Nonprofit?.RegistrationNumber is { Length: > 0 } number ? AustraliaNonprofitRules.FormatAbn(number) : null;
        var contribution = receipt.Kind != DonationReceiptKind.NonCash && receipt.AdvantageAmount > 0;
        var auction = contribution && AustraliaNonprofitRules.IsAuction(receipt.AdvantageDescription);
        string Format(decimal value) => NonprofitPdf.Money(issuer, value);
        var first = gifts.FirstOrDefault()?.Date ?? receipt.GiftDate ?? receipt.IssuedOn;

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(48);
            page.DefaultTextStyle(s => s.FontSize(10).FontFamily("Helvetica").FontColor(Ink));

            page.Content().Column(col =>
            {
                col.Item().Text(issuer.Name).FontSize(16).SemiBold().FontColor(Accent);
                if (!string.IsNullOrWhiteSpace(legalName) && !string.Equals(legalName.Trim(), issuer.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    col.Item().Text(legalName).FontColor(Muted);
                foreach (var line in issuer.AddressLines)
                    col.Item().Text(line).FontColor(Muted);
                if (abn != null)
                    col.Item().Text($"ABN {abn}").FontColor(Muted);

                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);
                col.Item().Text(contribution ? ContributionTitle : receipt.Kind == DonationReceiptKind.NonCash ? PropertyTitle : GiftTitle).FontSize(15).SemiBold().FontColor(Accent);
                col.Item().PaddingTop(6).Text(contribution ? auction ? AuctionStatement(receipt.AdvantageDescription) : EventStatement(receipt.AdvantageDescription) : GiftStatement)
                    .SemiBold();

                col.Item().PaddingTop(14).Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        Field(c, "Receipt number", receipt.Number);
                        Field(c, "Date issued", DayMonthYear(receipt.IssuedOn));
                        if (receipt.ReplacesNumber != null)
                            Field(c, "Replaces receipt", receipt.ReplacesNumber);
                        Field(c, "Income year", AustraliaNonprofitRules.IncomeYearName(first));
                    });
                    row.ConstantItem(20);
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(contribution ? "Contributor" : "Donor").FontColor(Muted);
                        c.Item().PaddingTop(3).Text(print.Donor.Name).SemiBold();
                        foreach (var line in Address(print.Donor.Address))
                            c.Item().Text(line);
                    });
                });

                if (contribution)
                    Contribution(col, receipt, gifts, auction, Format);
                else if (receipt.Kind == DonationReceiptKind.NonCash)
                    Property(col, receipt, gifts);
                else
                    GiftsOfMoney(col, receipt, gifts, print.Ledger, Format);

                col.Item().PaddingTop(26).Text(IssuedBy(issuer)).FontColor(Muted);
                var contact = string.Join("  ·  ", new[] { issuer.Email, issuer.Phone }.Where(s => !string.IsNullOrWhiteSpace(s)));
                if (contact.Length > 0)
                    col.Item().Text(contact).FontColor(Muted);
                col.Item().PaddingTop(4).Text("Keep this receipt with your tax records.").FontSize(9).FontColor(Muted);
            });
        })).GeneratePdf(ms);
        return ms.ToArray();
    }

    // Australian addresses put the suburb, state and postcode on one line with no commas, such as Merewether NSW 2291.
    private static IEnumerable<string> Address(ArgoBooks.Core.Models.Common.Address address)
    {
        if (!string.IsNullOrWhiteSpace(address.Street))
            yield return address.Street;
        var line = string.Join(" ", new[] { address.City, address.State, address.ZipCode }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (line.Length > 0)
            yield return line;
    }

    private static string IssuedBy(ReceiptIssuer issuer)
    {
        var who = string.Join(", ", new[] { issuer.SignatoryName, issuer.SignatoryTitle }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return who.Length > 0 ? $"Issued by {who}" : $"Issued by {issuer.Name}";
    }

    private static void GiftsOfMoney(ColumnDescriptor col, DonationReceipt receipt, List<Revenue> gifts, NonprofitLedger ledger, Func<decimal, string> money)
    {
        if (gifts.Count > 1)
            col.Item().PaddingTop(20).Text($"Gifts received from {DayMonthYear(gifts[0].Date)} to {DayMonthYear(gifts[^1].Date)}").SemiBold();
        if (gifts.Count > ManyGifts.Limit)
        {
            ManyGifts.Grid(col, gifts, ledger.GiftAmount, money, "Total of gifts", receipt.GiftAmount);
            return;
        }
        col.Item().PaddingTop(gifts.Count > 1 ? 6 : 20).Table(table =>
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
                h.Cell().Element(HeaderCell).Text("Gift");
                h.Cell().Element(HeaderCell).AlignRight().Text("Amount");
            });
            foreach (var gift in gifts)
            {
                table.Cell().Element(BodyCell).Text(DayMonthYear(gift.Date));
                table.Cell().Element(BodyCell).Text(string.IsNullOrWhiteSpace(gift.Description) ? "Gift of money" : gift.Description);
                table.Cell().Element(BodyCell).AlignRight().Text(money(ledger.GiftAmount(gift)));
            }
            table.Cell().ColumnSpan(2).PaddingVertical(6).Text(gifts.Count > 1 ? "Total of gifts" : "Amount of gift").SemiBold();
            table.Cell().PaddingVertical(6).AlignRight().Text(money(receipt.GiftAmount)).SemiBold().FontSize(12);
        });
    }

    private static void Property(ColumnDescriptor col, DonationReceipt receipt, List<Revenue> gifts)
    {
        var day = gifts.FirstOrDefault()?.Date ?? receipt.GiftDate ?? receipt.IssuedOn;
        var what = (gifts.FirstOrDefault()?.Gift?.PropertyDescription ?? receipt.PropertyDescription ?? "property").Trim().TrimEnd('.');
        col.Item().PaddingTop(20).Text($"Gift of property, received {DayMonthYear(day)}: {what}.");
        col.Item().PaddingTop(8).Text("No value is stated. What the donor can deduct depends on how they acquired the property, and is for them to work out.")
            .FontColor(Muted);
    }

    private static void Contribution(ColumnDescriptor col, DonationReceipt receipt, List<Revenue> gifts, bool auction, Func<decimal, string> money)
    {
        var day = gifts.FirstOrDefault()?.Date ?? receipt.GiftDate ?? receipt.IssuedOn;
        col.Item().PaddingTop(20).Column(c =>
        {
            Field(c, "Date of contribution", DayMonthYear(day));
            c.Item().PaddingTop(8);
            AmountRow(c, "Amount of contribution", money(receipt.GiftAmount));
            AmountRow(c, auction
                ? "GST inclusive market value of the goods or services, on the day the contribution was made"
                : "GST inclusive market value of the right to attend or participate, on the day the contribution was made", money(receipt.AdvantageAmount));
            // Items 7 and 8 of the table in section 30-15 allow the deduction to an individual only.
            AmountRow(c, "Amount an individual contributor can claim as a deduction", money(receipt.EligibleAmount), strong: true);
        });
    }
}
