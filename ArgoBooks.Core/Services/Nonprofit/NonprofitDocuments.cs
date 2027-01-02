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
        DonorName = row.Donor.Name,
        Kind = row.Kind,
        GiftYear = row.Gifts.FirstOrDefault()?.Date.Year ?? issuedOn.Year,
        GiftDate = row.Kind == DonationReceiptKind.Annual ? null : row.Gifts.FirstOrDefault()?.Date,
        IssuedOn = issuedOn,
        GiftAmount = row.Amount,
        AdvantageAmount = row.Advantage,
        AdvantageDescription = row.Advantage > 0 ? row.Gifts.FirstOrDefault(g => g.Gift?.AdvantageAmount > 0)?.Gift?.AdvantageDescription : null,
        EligibleAmount = row.Eligible,
        PropertyDescription = row.Gifts.FirstOrDefault()?.Gift?.PropertyDescription,
        AppraiserName = row.Gifts.FirstOrDefault()?.Gift?.AppraiserName,
        AppraiserAddress = row.Gifts.FirstOrDefault()?.Gift?.AppraiserAddress,
        RevenueIds = row.Gifts.Select(g => g.Id).ToList(),
        Delivery = string.IsNullOrWhiteSpace(row.Donor.Email) ? ReceiptDelivery.Mail : ReceiptDelivery.Email
    };

    /// <summary>What a row prints from: the organization, the receipt as issued or as it would be issued next, and the language it prints in.</summary>
    public static ReceiptPrint Prepare(CompanyData data, ReceiptRow row, int year, byte[]? signature, ITranslationProvider? t = null)
    {
        var company = data.Settings.Company;
        var setup = company.Nonprofit;
        var receipt = row.Receipt ?? Draft(row, NumberFor(setup, NonprofitIssuing.NextFree(setup ?? new NonprofitSetup(), data.Nonprofit ?? new NonprofitBooks())),
            NonprofitPack.Today);
        return new ReceiptPrint(data, row, year, ReceiptIssuer.From(data.Settings, signature), receipt,
            NonprofitCountries.For(data).ReceiptLanguageOf(company), t ?? DefaultTranslationProvider.Instance);
    }

    public static byte[] Receipt(CompanyData data, ReceiptRow row, int year, byte[]? signature, ITranslationProvider? t = null) =>
        NonprofitCountries.For(data).Print(Prepare(data, row, year, signature, t));

    public static string FileName(CompanyData data, ReceiptRow row, int year) =>
        NonprofitCountries.For(data).FileName(Prepare(data, row, year, null));
}
