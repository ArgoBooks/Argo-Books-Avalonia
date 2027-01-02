using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Nonprofit;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Nonprofit;
using ArgoBooks.Localization;

namespace ArgoBooks.Services;

/// <summary>The kept copies of issued receipts, and emailing one to its donor.</summary>
public static class NonprofitReceiptFiles
{
    /// <summary>Makes the client receipts are emailed through, replaceable so the sample screens can show a batch going out without the email service.</summary>
    internal static Func<ArgoEmailClient> NewClient { get; set; } = () => new ArgoEmailClient(TimeSpan.FromSeconds(60));

    /// <summary>The copy kept when the receipt was issued, or null for one issued before copies were kept.</summary>
    public static byte[]? Stored(string number) =>
        App.CompanyManager?.CompanyFilePath(NonprofitIssuing.StoredName(number), NonprofitIssuing.Folder) is { } path ? File.ReadAllBytes(path) : null;

    /// <summary>The receipt as the donor got it: the kept copy, or the same receipt printed again when there is none.</summary>
    public static byte[] CopyOf(CompanyData data, ReceiptRow row, int year) =>
        (row.Receipt is { } receipt ? Stored(receipt.Number) : null)
        ?? NonprofitDocuments.Receipt(data, row, year, NonprofitSignature.Load(data), LanguageServiceTranslationProvider.Instance);

    /// <summary>The subject and message set up for the year's receipts, or the country's wording when none is set.</summary>
    public static EmailText EmailFor(CompanyData data, int year)
    {
        var setup = data.Settings.Company.Nonprofit;
        var rules = NonprofitCountries.For(data);
        var wording = rules.DefaultEmail(rules.ReceiptLanguageOf(data.Settings.Company), ReceiptIssuer.From(data.Settings, null).Name, year,
            LanguageServiceTranslationProvider.Instance);
        return new EmailText(setup?.EmailSubject ?? wording.Subject, setup?.EmailMessage ?? wording.Message);
    }

    /// <summary>Writes the company file at once, so a number given to a donor is kept even if the app closes before the next save; false when it could not be written.</summary>
    public static async Task<bool> SaveBooksAsync()
    {
        if (App.CompanyManager is not { } manager)
            return false;
        App.SuppressNextSavedFeedback();
        try
        {
            await manager.SaveCompanyAsync();
            return true;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.FileSystem, "Save after issuing donation receipts failed");
            App.AddNotification("Not saved yet".Translate(),
                "The receipts are issued but could not be written to the company file. Use Save to try again.".Translate(), ViewModels.NotificationType.Warning);
            return false;
        }
    }

    /// <summary>Emails one receipt, and returns the reason it did not go, or null when it did.</summary>
    public static async Task<(string? Error, bool StopsBatch)> EmailAsync(ArgoEmailClient client, CompanyData data, ReceiptRow row, DonationReceipt receipt,
        byte[] pdf, string fileName, EmailText email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(row.Donor.Email))
            return ("No email address".Translate(), false);
        var request = NonprofitEmail.Request(data, row.Donor, receipt.Number, email.Subject, email.Message, pdf, fileName);
        var response = await NonprofitEmail.SendAsync(client, request, cancellationToken);
        return response.Success ? (null, false) : (response.Message.Translate(), NonprofitEmail.StopsBatch(response));
    }
}
