using System.Text.Json;
using ArgoBooks.Core.EInvoicing.Routes;

namespace ArgoBooks.Core.EInvoicing.Romanian;

/// <summary>Fills a customer from its CUI with ANAF's free register of taxpayers (PlatitorTvaRest v9), which needs no certificate.</summary>
public static class AnafLookup
{
    /// <summary>The business ANAF holds for the CUI, or null when the code isn't one or ANAF has no such taxpayer.</summary>
    public static async Task<EInvoiceCustomerFound?> LookUpAsync(EInvoiceRouteContext context, string taxNumber, CancellationToken cancellationToken)
    {
        if (RomanianCui.Parse(taxNumber) is not { } cui)
            return null;
        var today = DateOnly.FromDateTime(context.Clock.GetUtcNow().UtcDateTime);
        using var json = await new AnafClient(context.Http).LookUpAsync(cui.Digits, today, cancellationToken);
        var root = json.RootElement;
        if (!root.TryGetProperty("found", out var found) || found.ValueKind != JsonValueKind.Array || found.GetArrayLength() == 0)
            return null;

        var item = found[0];
        var general = Section(item, "date_generale");
        var vat = Section(item, "inregistrare_scop_Tva");
        var seat = Section(item, "adresa_sediu_social");
        var name = AnafClient.Text(general, "denumire");
        if (name == null)
            return null;

        var payer = AnafClient.Text(vat, "scpTVA") == "true";
        var county = AnafClient.Text(seat, "scod_JudetAuto") is { } plate ? RomanianCodes.County(plate) : null;
        county ??= RomanianCodes.County(AnafClient.Text(seat, "sdenumire_Judet"));
        var city = AnafClient.Text(seat, "sdenumire_Localitate");
        if (county == "RO-B" && RomanianCodes.Sector(city) is { } sector)
            city = sector;
        var street = string.Join(" ", new[] { AnafClient.Text(seat, "sdenumire_Strada"), AnafClient.Text(seat, "snumar_Strada") }.OfType<string>());
        if (AnafClient.Text(seat, "sdetalii_Adresa") is { } details)
            street = street.Length == 0 ? details : street + ", " + details;

        return new EInvoiceCustomerFound
        {
            Name = name,
            TaxNumber = new RomanianCui(cui.Digits, payer).ToString(),
            VatNumber = payer ? "RO" + cui.Digits : null,
            Street = street.Length > 0 ? street : AnafClient.Text(general, "adresa"),
            City = city,
            PostalCode = AnafClient.Text(seat, "scod_Postal") ?? AnafClient.Text(general, "codPostal"),
            Subdivision = county,
            CountryCode = "RO",
            VatRegistered = payer
        };
    }

    private static JsonElement Section(JsonElement item, string name) =>
        item.TryGetProperty(name, out var section) && section.ValueKind == JsonValueKind.Object ? section : default;
}
