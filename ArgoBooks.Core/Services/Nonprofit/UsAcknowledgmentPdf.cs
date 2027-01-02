using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>One contribution as a US acknowledgment lists it, with anything the donor received in return, or a gift of property described without a value.</summary>
public sealed record AcknowledgedGift(DateTime Date, string Description, decimal Amount, string? Benefit, decimal BenefitValue, string? Property = null)
{
    public bool IsProperty => Property != null;

    public decimal Deductible => Amount - BenefitValue;

    /// <summary>A benefit within the IRS's insubstantial limits is left off, as Publication 1771 allows, and a gift of property carries no amount, since valuing it is the donor's part.</summary>
    public static AcknowledgedGift From(Revenue gift, NonprofitLedger ledger)
    {
        if (gift.Gift is { IsNonCash: true } property)
            return new AcknowledgedGift(gift.Date, gift.Description, 0, null, 0, property.PropertyDescription ?? gift.Description);
        var amount = ledger.GiftAmount(gift);
        var given = ledger.AdvantageOf(gift);
        var benefit = given > 0 && !CountryRules.UnitedStatesNonprofitRules.Insubstantial(amount, given) ? given : 0;
        return new AcknowledgedGift(gift.Date, gift.Description, amount, benefit > 0 ? gift.Gift?.AdvantageDescription : null, benefit);
    }
}

/// <summary>Prints the written acknowledgment a US donor needs to deduct a gift of $250 or more, with the disclosure IRS Publication 1771 requires when the donor received something back.</summary>
public static class UsAcknowledgmentPdf
{
    public const string NoGoodsOrServices = "No goods or services were provided in exchange for these contributions.";
    public const string NoGoodsOrServicesOne = "No goods or services were provided in exchange for this contribution.";
    public const string NoGoodsOrServicesOthers = "No goods or services were provided in exchange for your other contributions listed above.";
    public const string PropertyFormat = "Gift of property: {0}";
    public const string ReplacesFormat = "This letter replaces letter {0}, which is cancelled.";
    public const string DisclosureFormat =
        "In return for your payment of {0} on {1}, you received {2}, with a good-faith estimated value of {3}. " +
        "The amount of your contribution that is deductible for federal income tax purposes is limited to the excess of the money you gave over the value of the goods and services we provided: {4}.";
    public const string ExemptFormat = "{0} is exempt from federal income tax under section 501(c)(3) of the Internal Revenue Code. Our federal tax ID (EIN) is {1}.";

    public static string FileName(string donorName, int year) =>
        $"Acknowledgment-{year}-{string.Concat(donorName.Where(char.IsLetterOrDigit))}.pdf";

    public static byte[] Render(ReceiptIssuer issuer, Customer donor, int year, IReadOnlyList<AcknowledgedGift> gifts, DateTime dated, string? thankYou,
        string? number = null, string? replaces = null)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(donor);

        QuestPdfSetup.Apply();
        using var ms = new MemoryStream();
        var withBenefits = gifts.Where(g => g.BenefitValue > 0).ToList();
        var money = gifts.Where(g => !g.IsProperty).ToList();

        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.Margin(54);
            page.DefaultTextStyle(t => t.FontSize(10.5f).FontFamily("Helvetica").FontColor(Ink).LineHeight(1.25f));

            page.Content().Column(col =>
            {
                col.Item().Column(c => Letterhead(c, issuer, issuer.Ein == null ? null : $"EIN {issuer.Ein}"));
                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                col.Item().Text(MonthDayYear(dated));
                if (number != null)
                    col.Item().Text($"Letter {number}").FontColor(Muted);
                col.Item().PaddingTop(14).Column(c =>
                {
                    c.Item().Text(donor.Name);
                    if (!string.IsNullOrWhiteSpace(donor.CompanyName) && donor.CompanyName != donor.Name)
                        c.Item().Text(donor.CompanyName);
                    foreach (var line in DonorAddress(donor.Address))
                        c.Item().Text(line);
                });

                if (replaces != null)
                    col.Item().PaddingTop(14).Text(string.Format(ReplacesFormat, replaces)).SemiBold();
                col.Item().PaddingTop(18).Text($"Dear {donor.Name},");
                col.Item().PaddingTop(8).Text(thankYou ??
                    $"Thank you for supporting {issuer.Name} in {year}. This letter acknowledges the contributions below for your tax records.");

                col.Item().PaddingTop(14).Table(table =>
                {
                    table.ColumnsDefinition(cols =>
                    {
                        cols.ConstantColumn(95);
                        cols.RelativeColumn();
                        cols.ConstantColumn(85);
                        if (withBenefits.Count > 0)
                        {
                            cols.ConstantColumn(95);
                            cols.ConstantColumn(85);
                        }
                    });
                    table.Header(h =>
                    {
                        h.Cell().Element(HeaderCell).Text("Date");
                        h.Cell().Element(HeaderCell).Text("Contribution");
                        h.Cell().Element(HeaderCell).AlignRight().Text(withBenefits.Count > 0 ? "Amount paid" : "Amount");
                        if (withBenefits.Count > 0)
                        {
                            h.Cell().Element(HeaderCell).AlignRight().Text("Value received");
                            h.Cell().Element(HeaderCell).AlignRight().Text("Deductible");
                        }
                    });
                    foreach (var gift in gifts.OrderBy(g => g.Date))
                    {
                        table.Cell().Element(BodyCell).Text(MonthDayYear(gift.Date));
                        table.Cell().Element(BodyCell).Text(gift.IsProperty ? string.Format(PropertyFormat, gift.Property) : gift.Description);
                        table.Cell().Element(BodyCell).AlignRight().Text(gift.IsProperty ? string.Empty : Money(issuer, gift.Amount));
                        if (withBenefits.Count > 0)
                        {
                            table.Cell().Element(BodyCell).AlignRight().Text(gift.IsProperty ? string.Empty : Money(issuer, gift.BenefitValue));
                            table.Cell().Element(BodyCell).AlignRight().Text(gift.IsProperty ? string.Empty : Money(issuer, gift.Deductible));
                        }
                    }
                    if (money.Count > 0)
                    {
                        table.Cell().ColumnSpan(2).PaddingVertical(5).Text(money.Count < gifts.Count ? "Total of the money given" : "Total").SemiBold();
                        table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, money.Sum(g => g.Amount))).SemiBold();
                        if (withBenefits.Count > 0)
                        {
                            table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, money.Sum(g => g.BenefitValue))).SemiBold();
                            table.Cell().PaddingVertical(5).AlignRight().Text(Money(issuer, money.Sum(g => g.Deductible))).SemiBold();
                        }
                    }
                });

                col.Item().PaddingTop(14).Column(c =>
                {
                    c.Spacing(8);
                    if (withBenefits.Count == 0)
                        c.Item().Text(gifts.Count == 1 ? NoGoodsOrServicesOne : NoGoodsOrServices).SemiBold();
                    foreach (var gift in withBenefits)
                        c.Item().Text(string.Format(DisclosureFormat, Money(issuer, gift.Amount), MonthDayYear(gift.Date),
                            gift.Benefit, Money(issuer, gift.BenefitValue), Money(issuer, gift.Deductible))).SemiBold();
                    if (withBenefits.Count > 0 && withBenefits.Count < gifts.Count)
                        c.Item().Text(NoGoodsOrServicesOthers).SemiBold();
                    if (issuer.Ein != null)
                        c.Item().Text(string.Format(ExemptFormat, issuer.Name, issuer.Ein));
                    c.Item().Text("Please keep this letter with your tax records.");
                });

                col.Item().PaddingTop(20).Text("With thanks,");
                col.Item().PaddingTop(2).Column(c => Signature(c, issuer, issuer.Name));
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }
}
