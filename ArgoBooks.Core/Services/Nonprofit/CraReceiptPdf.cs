using System.Globalization;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Models.Transactions;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using static ArgoBooks.Core.Services.Nonprofit.NonprofitPdf;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>The words a Canadian official donation receipt prints, in one official language, taken from the CRA's pages in that language.</summary>
public sealed record CraWording
{
    public required string Title { get; init; }
    public required string RegistrationFormat { get; init; }
    public required string ReceiptNumber { get; init; }
    public required string DateIssued { get; init; }
    public required string LocationIssued { get; init; }
    public required string DateReceived { get; init; }
    public required string YearReceived { get; init; }
    public required string Donor { get; init; }
    public required string PropertyDescription { get; init; }

    /// <summary>The line with the appraiser's name and address together.</summary>
    public required string Appraiser { get; init; }

    public required string AppraiserName { get; init; }
    public required string AppraiserAddress { get; init; }

    /// <summary>True to print the appraiser's name and address on lines of their own, as the French samples do.</summary>
    public bool SplitsAppraiser { get; init; }

    public required string FairMarketValue { get; init; }
    public required string TotalAmount { get; init; }
    public required string Advantage { get; init; }

    /// <summary>The advantage line with its description in brackets.</summary>
    public required string AdvantageWithFormat { get; init; }

    public required string AdvantageDescription { get; init; }

    /// <summary>True to print the advantage's description on a line of its own, as the French samples do.</summary>
    public bool SplitsAdvantage { get; init; }
    public required string Eligible { get; init; }
    public required string Signature { get; init; }
    public required string CraLine { get; init; }
    public required string ReplacesFormat { get; init; }
    public required string GiftsIncluded { get; init; }
    public required string DateHeader { get; init; }
    public required string GiftHeader { get; init; }
    public required string AmountHeader { get; init; }

    /// <summary>The closing line, with {0} for the organization and {1} for the year.</summary>
    public required string ThankYouFormat { get; init; }

    public required CultureInfo Culture { get; init; }

    public required Func<DateTime, string> Date { get; init; }

    /// <summary>How amounts are written, or null for the company's currency as the app writes it.</summary>
    public Func<decimal, string>? Money { get; init; }

    public string FilePrefix { get; init; } = "Receipt";

    /// <summary>The wording of the CRA's English pages.</summary>
    public static readonly CraWording English = new()
    {
        Title = "Official donation receipt for income tax purposes",
        RegistrationFormat = "Charitable registration number {0}",
        ReceiptNumber = "Receipt number",
        DateIssued = "Date issued",
        LocationIssued = "Location issued",
        DateReceived = "Date gift received",
        YearReceived = "Year gifts received",
        Donor = "Donor",
        PropertyDescription = "Description of gift",
        Appraiser = "Appraised by",
        AppraiserName = "Name of appraiser",
        AppraiserAddress = "Address of appraiser",
        FairMarketValue = "Fair market value of gift",
        TotalAmount = "Total amount of gift",
        Advantage = "Value of advantage",
        AdvantageWithFormat = "Value of advantage ({0})",
        AdvantageDescription = "Description of advantage",
        Eligible = "Eligible amount of gift for tax purposes",
        Signature = "Authorized signature",
        CraLine = "Canada Revenue Agency: canada.ca/charities-giving",
        ReplacesFormat = "This receipt replaces receipt No. {0}, which is cancelled.",
        GiftsIncluded = "Gifts included on this receipt",
        DateHeader = "Date",
        GiftHeader = "Gift",
        AmountHeader = "Amount",
        ThankYouFormat = "Thank you for your support of {0} in {1}. Please keep this receipt with your {1} income tax records.",
        Culture = CultureInfo.InvariantCulture,
        Date = MonthDayYear
    };

    /// <summary>The wording of the CRA's French pages and sample receipts, with amounts and dates written the French Canadian way.</summary>
    public static readonly CraWording French = new()
    {
        Title = "Reçu officiel de don aux fins de l’impôt sur le revenu",
        RegistrationFormat = "Nº d’enregistrement de bienfaisance\u00A0: {0}",
        ReceiptNumber = "Nº de reçu",
        DateIssued = "Date de remise du reçu",
        LocationIssued = "Lieu de remise du reçu",
        DateReceived = "Date de réception du don",
        YearReceived = "Année de réception des dons",
        Donor = "Donateur",
        PropertyDescription = "Description du bien reçu",
        Appraiser = "Évaluateur",
        AppraiserName = "Nom de l’évaluateur",
        AppraiserAddress = "Adresse de l’évaluateur",
        SplitsAppraiser = true,
        FairMarketValue = "Montant du don (juste valeur marchande du bien)",
        TotalAmount = "Montant du don",
        Advantage = "Montant de l’avantage",
        AdvantageWithFormat = "Montant de l’avantage ({0})",
        AdvantageDescription = "Description de l’avantage",
        SplitsAdvantage = true,
        Eligible = "Montant admissible du don",
        Signature = "Signature autorisée",
        CraLine = "Agence du revenu du Canada\u00A0:\ncanada.ca/organismes-bienfaisance-dons",
        ReplacesFormat = "Remplace le reçu nº {0}, qui est annulé.",
        GiftsIncluded = "Dons inclus dans ce reçu",
        DateHeader = "Date",
        GiftHeader = "Don",
        AmountHeader = "Montant",
        ThankYouFormat = "Merci de votre appui en {1}. Veuillez conserver ce reçu pour votre déclaration de revenus de {1}.",
        Culture = CultureInfo.GetCultureInfo("fr-CA"),
        Date = FrenchDate,
        Money = FrenchMoney,
        FilePrefix = "Recu"
    };

    /// <summary>15 janvier 2027, with 1er for the first of the month.</summary>
    public static string FrenchDate(DateTime date) =>
        (date.Day == 1 ? "1er" : date.Day.ToString(CultureInfo.InvariantCulture)) + " " + date.ToString("MMMM yyyy", CultureInfo.GetCultureInfo("fr-CA"));

    /// <summary>1 350,00 $, with non-breaking spaces the PDF font has, in place of the narrow ones .NET uses.</summary>
    public static string FrenchMoney(decimal amount)
    {
        var format = new NumberFormatInfo { NumberGroupSeparator = "\u00A0", NumberDecimalSeparator = ",", NegativeSign = "-" };
        return amount.ToString("#,##0.00", format) + "\u00A0$";
    }
}

/// <summary>Prints a Canadian official donation receipt with everything the CRA requires on one, in the order its sample receipts use, in English, French, or both with French first.</summary>
public static class CraReceiptPdf
{
    public static string FileName(DonationReceipt receipt, string language) =>
        $"{(language == ReceiptLanguage.English ? CraWording.English : CraWording.French).FilePrefix}-{receipt.Number}.pdf";

    /// <summary>The receipt, listing each gift of an annual receipt at <paramref name="amountOf"/>, its amount in the company's currency.</summary>
    public static byte[] Render(ReceiptIssuer issuer, DonationReceipt receipt, Customer donor, IReadOnlyList<Revenue> gifts, Func<Revenue, decimal> amountOf, int year,
        string language)
    {
        ArgumentNullException.ThrowIfNull(issuer);
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(donor);

        var w = language == ReceiptLanguage.English ? CraWording.English : CraWording.French;
        var also = language == ReceiptLanguage.FrenchAndEnglish ? CraWording.English : null;
        string Amount(decimal value) => w.Money?.Invoke(value) ?? NonprofitPdf.Money(issuer, value);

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
                    row.RelativeItem().Column(c =>
                    {
                        Letterhead(c, issuer, issuer.RegistrationNumber == null ? null : string.Format(w.RegistrationFormat, issuer.RegistrationNumber));
                        if (also != null && issuer.RegistrationNumber != null)
                            c.Item().Text(string.Format(also.RegistrationFormat, issuer.RegistrationNumber)).FontSize(8.5f).FontColor(Muted);
                    });
                    if (also == null)
                        row.ConstantItem(190).AlignRight().AlignMiddle().Text(w.Title.ToUpper(w.Culture)).FontSize(11).SemiBold().FontColor(Accent);
                    else
                        row.ConstantItem(236).AlignRight().AlignMiddle().Column(c =>
                        {
                            c.Item().AlignRight().Text(w.Title.ToUpper(w.Culture)).FontSize(11).SemiBold().FontColor(Accent);
                            c.Item().PaddingTop(4).AlignRight().Text(also.Title.ToUpperInvariant()).FontSize(8).SemiBold().FontColor(Muted);
                        });
                });

                col.Item().PaddingVertical(12).LineHorizontal(1.5f).LineColor(Accent);

                if (receipt.ReplacesNumber != null)
                {
                    col.Item().PaddingBottom(also == null ? 8 : 2).Text(string.Format(w.ReplacesFormat, receipt.ReplacesNumber)).SemiBold();
                    if (also != null)
                        col.Item().PaddingBottom(8).Text(string.Format(also.ReplacesFormat, receipt.ReplacesNumber)).FontSize(8.5f).FontColor(Muted);
                }

                col.Item().Row(row =>
                {
                    var labelWidth = w == CraWording.English ? 130f : 150f;
                    row.RelativeItem().Column(c =>
                    {
                        Line(c, w.ReceiptNumber, also?.ReceiptNumber, receipt.Number, labelWidth);
                        Line(c, w.DateIssued, also?.DateIssued, w.Date(receipt.IssuedOn), labelWidth);
                        Line(c, w.LocationIssued, also?.LocationIssued, issuer.Locality ?? string.Empty, labelWidth);
                        Line(c, receipt.GiftDate.HasValue ? w.DateReceived : w.YearReceived,
                            also == null ? null : receipt.GiftDate.HasValue ? also.DateReceived : also.YearReceived,
                            receipt.GiftDate is { } d ? w.Date(d) : receipt.GiftYear.ToString(CultureInfo.InvariantCulture), labelWidth);
                    });
                    row.ConstantItem(20);
                    row.RelativeItem().Column(c =>
                    {
                        c.Item().Text(also == null ? w.Donor : $"{w.Donor} / {also.Donor}").FontColor(Muted);
                        c.Item().PaddingTop(3).Text(donor.Name).SemiBold();
                        foreach (var line in DonorAddress(donor.Address))
                            c.Item().Text(line);
                    });
                });

                col.Item().PaddingTop(16).Column(c =>
                {
                    var separateAdvantage = w.SplitsAdvantage && receipt.AdvantageDescription != null && receipt.AdvantageAmount > 0;
                    if (receipt.Kind == DonationReceiptKind.NonCash)
                    {
                        Line(c, w.PropertyDescription, also?.PropertyDescription, receipt.PropertyDescription ?? string.Empty, 150);
                        if (receipt.AppraiserName != null && w.SplitsAppraiser)
                        {
                            Line(c, w.AppraiserName, also?.AppraiserName, receipt.AppraiserName, 150);
                            Line(c, w.AppraiserAddress, also?.AppraiserAddress, receipt.AppraiserAddress ?? string.Empty, 150);
                        }
                        else if (receipt.AppraiserName != null)
                            Field(c, w.Appraiser, $"{receipt.AppraiserName}, {receipt.AppraiserAddress}", 150);
                    }
                    if (separateAdvantage)
                        Line(c, w.AdvantageDescription, also?.AdvantageDescription, receipt.AdvantageDescription!, 150);
                    if (receipt.Kind == DonationReceiptKind.NonCash || separateAdvantage)
                        c.Item().PaddingBottom(6);

                    AmountLine(c, receipt.Kind == DonationReceiptKind.NonCash ? w.FairMarketValue : w.TotalAmount,
                        also == null ? null : receipt.Kind == DonationReceiptKind.NonCash ? also.FairMarketValue : also.TotalAmount, Amount(receipt.GiftAmount));
                    AmountLine(c, receipt.AdvantageDescription is { } what && !w.SplitsAdvantage ? string.Format(w.AdvantageWithFormat, what) : w.Advantage,
                        also?.Advantage, Amount(receipt.AdvantageAmount));
                    AmountLine(c, w.Eligible, also?.Eligible, Amount(receipt.EligibleAmount), strong: true);
                });

                col.Item().PaddingTop(18).Row(row =>
                {
                    row.RelativeItem().Column(c => Signature(c, issuer, also == null ? w.Signature : $"{w.Signature} / {also.Signature}"));
                    row.RelativeItem().AlignBottom().AlignRight().Column(c =>
                    {
                        c.Item().AlignRight().Text(w.CraLine).FontSize(9).FontColor(Muted);
                        if (also != null)
                            c.Item().AlignRight().Text(also.CraLine).FontSize(9).FontColor(Muted);
                    });
                });

                col.Item().PaddingVertical(18).LineHorizontal(0.75f).LineColor(Rule);

                if (gifts.Count > 1)
                {
                    col.Item().PaddingBottom(6).Text(also == null ? w.GiftsIncluded : $"{w.GiftsIncluded} / {also.GiftsIncluded}").SemiBold();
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
                            h.Cell().Element(HeaderCell).Text(w.DateHeader);
                            h.Cell().Element(HeaderCell).Text(also == null ? w.GiftHeader : $"{w.GiftHeader} / {also.GiftHeader}");
                            h.Cell().Element(HeaderCell).AlignRight().Text(also == null ? w.AmountHeader : $"{w.AmountHeader} / {also.AmountHeader}");
                        });
                        foreach (var gift in gifts.OrderBy(g => g.Date))
                        {
                            table.Cell().Element(BodyCell).Text(w.Date(gift.Date));
                            table.Cell().Element(BodyCell).Text(gift.Description);
                            table.Cell().Element(BodyCell).AlignRight().Text(Amount(amountOf(gift)));
                        }
                    });
                }

                col.Item().PaddingTop(14).Text(string.Format(w.ThankYouFormat, issuer.Name, year)).FontColor(Muted);
                if (also != null)
                    col.Item().PaddingTop(4).Text(string.Format(also.ThankYouFormat, issuer.Name, year)).FontColor(Muted);
            });
        })).GeneratePdf(ms);

        return ms.ToArray();
    }

    /// <summary>A labelled line, with the label's English under it on a receipt in both languages.</summary>
    private static void Line(ColumnDescriptor col, string label, string? english, string value, float labelWidth)
    {
        if (english == null)
        {
            Field(col, label, value, labelWidth);
            return;
        }
        col.Item().PaddingTop(3).Row(r =>
        {
            r.ConstantItem(labelWidth).Column(c =>
            {
                c.Item().Text(label).FontColor(Muted);
                c.Item().Text(english).FontSize(7.5f).FontColor(Muted);
            });
            r.RelativeItem().Text(value);
        });
    }

    private static void AmountLine(ColumnDescriptor col, string label, string? english, string value, bool strong = false)
    {
        if (english == null)
        {
            AmountRow(col, label, value, strong);
            return;
        }
        col.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).Row(r =>
        {
            r.RelativeItem().Column(c =>
            {
                var main = c.Item().Text(label);
                if (strong)
                    main.SemiBold();
                c.Item().Text(english).FontSize(7.5f).FontColor(Muted);
            });
            var right = r.ConstantItem(120).AlignRight().AlignMiddle().Text(value);
            if (strong)
                right.SemiBold().FontSize(12);
        });
    }
}
