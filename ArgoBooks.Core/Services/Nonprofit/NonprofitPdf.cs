using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace ArgoBooks.Core.Services.Nonprofit;

/// <summary>The organization as its receipts, letters and reports print it: the name and address on file, its registration details and who signs.</summary>
public sealed record ReceiptIssuer(
    string Name,
    IReadOnlyList<string> AddressLines,
    string? RegistrationNumber,
    string? Ein,
    string? Locality,
    string? SignatoryName,
    string? SignatoryTitle,
    byte[]? Signature,
    string Currency,
    string? Email = null,
    string? Phone = null,
    IReadOnlyDictionary<string, string>? Registration = null)
{
    public static ReceiptIssuer From(CompanySettings settings, byte[]? signature)
    {
        var company = settings.Company;
        var setup = company.Nonprofit;
        IReadOnlyList<string> address = !string.IsNullOrWhiteSpace(setup?.AddressOnFile)
            ? setup.AddressOnFile.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : CompanyAddress(company);
        return new ReceiptIssuer(
            string.IsNullOrWhiteSpace(setup?.NameOnFile) ? company.Name : setup.NameOnFile,
            address, setup?.RegistrationNumber, setup?.Ein, setup?.ReceiptLocality,
            setup?.SignatoryName, setup?.SignatoryTitle, signature, settings.Localization.Currency,
            company.Email, company.Phone, setup?.Registration);
    }

    private static List<string> CompanyAddress(CompanyInfo company)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(company.Address))
            lines.Add(company.Address);
        var cityLine = NonprofitPdf.CityLine(company.Country, company.City, company.ProvinceState, company.PostalCode);
        if (cityLine.Length > 0)
            lines.Add(cityLine);
        return lines;
    }
}

/// <summary>Layout shared by the donation receipts, acknowledgment letters and grant reports.</summary>
internal static class NonprofitPdf
{
    public const string Ink = "#1F2937";
    public const string Muted = "#6B7280";
    public const string Rule = "#D1D5DB";
    public const string Accent = "#1E4E8C";

    public static string Money(ReceiptIssuer issuer, decimal value) => CurrencyInfo.FormatAmount(value, issuer.Currency);

    public static string MonthDayYear(DateTime date) => date.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    public static string DayMonthYear(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    public static IEnumerable<string> DonorAddress(Address address)
    {
        if (!string.IsNullOrWhiteSpace(address.Street))
            yield return address.Street;
        var cityLine = CityLine(address.Country, address.City, address.State, address.ZipCode);
        if (cityLine.Length > 0)
            yield return cityLine;
    }

    // Countries whose addresses put the postal code before the town, such as 1073 VN Amsterdam.
    private static readonly HashSet<string> PostcodeFirst =
        ["AR", "AT", "BE", "CH", "CZ", "DE", "DK", "ES", "FI", "FR", "GR", "HR", "HU", "IS", "IT", "LI", "LU", "MC", "MX", "NL", "NO", "PL", "PT", "SE", "SI", "SK"];

    public static string CityLine(string? country, string? city, string? region, string? postalCode)
    {
        var town = string.Join(", ", new[] { city, region }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = Countries.Find(country)?.Code is { } code && PostcodeFirst.Contains(code) ? new[] { postalCode, town } : [town, postalCode];
        return string.Join(" ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
    }

    public static void Letterhead(ColumnDescriptor col, ReceiptIssuer issuer, string? registrationLine)
    {
        col.Item().Text(issuer.Name).FontSize(16).SemiBold().FontColor(Accent);
        foreach (var line in issuer.AddressLines)
            col.Item().Text(line).FontColor(Muted);
        if (registrationLine != null)
            col.Item().Text(registrationLine).FontColor(Muted);
    }

    /// <summary>The signature picture over a line, with the signer's name and title underneath.</summary>
    public static void Signature(ColumnDescriptor col, ReceiptIssuer issuer, string caption)
    {
        col.Item().Width(220).Column(c =>
        {
            if (issuer.Signature is { Length: > 0 } picture)
                c.Item().Height(38).AlignLeft().AlignBottom().Image(picture).FitArea();
            else
                c.Item().Height(38);
            c.Item().LineHorizontal(0.75f).LineColor(Ink);
            var who = string.Join(", ", new[] { issuer.SignatoryName, issuer.SignatoryTitle }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (who.Length > 0)
                c.Item().PaddingTop(3).Text(who);
            c.Item().Text(caption).FontSize(8).FontColor(Muted);
        });
    }

    public static void Field(ColumnDescriptor col, string label, string value, float labelWidth = 130) =>
        col.Item().PaddingTop(3).Row(r =>
        {
            r.ConstantItem(labelWidth).Text(label).FontColor(Muted);
            r.RelativeItem().Text(value);
        });

    public static void AmountRow(ColumnDescriptor col, string label, string value, bool strong = false) =>
        col.Item().BorderBottom(0.5f).BorderColor(Rule).PaddingVertical(5).Row(r =>
        {
            var left = r.RelativeItem().Text(label);
            var right = r.ConstantItem(120).AlignRight().Text(value);
            if (strong)
            {
                left.SemiBold();
                right.SemiBold().FontSize(12);
            }
        });

    public static QuestPDF.Infrastructure.IContainer HeaderCell(QuestPDF.Infrastructure.IContainer c) =>
        c.BorderBottom(1).BorderColor(Rule).PaddingVertical(4).DefaultTextStyle(t => t.FontSize(9).SemiBold().FontColor(Muted));

    public static QuestPDF.Infrastructure.IContainer BodyCell(QuestPDF.Infrastructure.IContainer c) =>
        c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).PaddingVertical(4);
}
