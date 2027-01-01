using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>Makes the receipt or letter a row of the Donation receipts page prints, in the form its country requires.</summary>
public static class NonprofitDocuments
{
    /// <summary>The receipt number the setup's prefix and running number give, such as 2026-0142.</summary>
    public static string NumberFor(NonprofitSetup? setup, int number) =>
        (setup?.ReceiptPrefix ?? string.Empty) + number.ToString("0000", CultureInfo.InvariantCulture);

    /// <summary>The receipt a row would be issued as, for a row not issued yet.</summary>
    public static DonationReceipt Draft(ReceiptRow row, string number, DateTime issuedOn) => new()
    {
        Number = number,
        DonorId = row.Donor.Id,
        Kind = row.Kind,
        GiftYear = row.Gifts.FirstOrDefault()?.Date.Year ?? issuedOn.Year,
        GiftDate = row.Kind == DonationReceiptKind.Annual ? null : row.Gifts.FirstOrDefault()?.Date,
        IssuedOn = issuedOn,
        GiftAmount = row.Amount,
        AdvantageAmount = row.Advantage,
        AdvantageDescription = row.Gifts.FirstOrDefault(g => g.Gift?.AdvantageAmount > 0)?.Gift?.AdvantageDescription,
        EligibleAmount = row.Eligible,
        PropertyDescription = row.Gifts.FirstOrDefault()?.Gift?.PropertyDescription,
        AppraiserName = row.Gifts.FirstOrDefault()?.Gift?.AppraiserName,
        AppraiserAddress = row.Gifts.FirstOrDefault()?.Gift?.AppraiserAddress,
        RevenueIds = row.Gifts.Select(g => g.Id).ToList(),
        Delivery = string.IsNullOrWhiteSpace(row.Donor.Email) ? ReceiptDelivery.Mail : ReceiptDelivery.Email
    };

    public static byte[] Receipt(CompanyData data, ReceiptRow row, int year, byte[]? signature)
    {
        var setup = data.Settings.Company.Nonprofit;
        var issuer = ReceiptIssuer.From(data.Settings, signature);
        var today = NonprofitPack.Today;
        if (NonprofitPack.CountryOf(data.Settings.Company.Country) == NonprofitCountry.UnitedStates)
            return UsAcknowledgmentPdf.Render(issuer, row.Donor, year, row.Gifts.Select(AcknowledgedGift.From).ToList(),
                row.Receipt?.IssuedOn ?? today, null);

        var receipt = row.Receipt ?? Draft(row, NumberFor(setup, setup?.NextReceiptNumber ?? 1), today);
        return CraReceiptPdf.Render(issuer, receipt, row.Donor, row.Gifts, ThankYou(issuer, year));
    }

    public static string ThankYou(ReceiptIssuer issuer, int year) =>
        $"Thank you for your support of {issuer.Name} in {year}. Please keep this receipt with your {year} income tax records.";
}
