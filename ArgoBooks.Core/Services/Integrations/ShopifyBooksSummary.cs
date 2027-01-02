using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Services.SalesTax;

namespace ArgoBooks.Core.Services.Integrations;

/// <summary>One registration's current return as the store's Overview shows it, in minor units of the registration's currency.</summary>
public record ShopifySummaryRegistration(
    [property: JsonPropertyName("agency_id")] string AgencyId,
    [property: JsonPropertyName("agency_name")] string AgencyName,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("period_start"), JsonConverter(typeof(ShopifyDayConverter))] DateTime PeriodStart,
    [property: JsonPropertyName("period_end"), JsonConverter(typeof(ShopifyDayConverter))] DateTime PeriodEnd,
    [property: JsonPropertyName("due_date"), JsonConverter(typeof(ShopifyOptionalDayConverter))] DateTime? DueDate,
    [property: JsonPropertyName("collected")] long Collected,
    [property: JsonPropertyName("claim_back")] long ClaimBack);

/// <summary>A place the business sells to without a registration, in minor units of its threshold's currency.</summary>
public record ShopifySummaryPlace(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("total")] long Total,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("threshold")] long? Threshold,
    [property: JsonPropertyName("threshold_text")] string? ThresholdText);

/// <summary>The books summary the desktop sends for the store's Overview.</summary>
public record ShopifySummaryPayload(
    [property: JsonPropertyName("generated_at")] DateTime GeneratedAt,
    [property: JsonPropertyName("currency")] string Currency,
    [property: JsonPropertyName("registrations")] IReadOnlyList<ShopifySummaryRegistration> Registrations,
    [property: JsonPropertyName("unregistered")] IReadOnlyList<ShopifySummaryPlace> Unregistered,
    [property: JsonPropertyName("matched_payout_ids")] IReadOnlyList<string> MatchedPayoutIds);

/// <summary>Builds the books summary from the company's sales tax registrations, unregistered places and bank lines.</summary>
public static class ShopifyBooksSummary
{
    // The website refuses a summary past these sizes, so the lists stop there.
    private const int MaxRegistrations = 100;
    private const int MaxPlaces = 300;
    private const int MaxPayoutIds = 5000;
    private const int MaxText = 255;
    private const int MaxPayoutIdLength = 100;

    public static ShopifySummaryPayload Build(CompanyData data, DateTime today, SalesTaxRulesService rules)
    {
        var businessType = data.Settings.Company.BusinessType;
        var registrations = SalesTaxRegistrations.Of(data)
            .Take(MaxRegistrations)
            .Select(reg =>
            {
                int yearStartMonth = reg.YearStartMonth is >= 1 and <= 12 ? reg.YearStartMonth : 1;
                SalesTaxPeriods.Period period = SalesTaxPeriods.Containing(today.Date, reg.Frequency, yearStartMonth);
                RegistrationAmounts amounts = SalesTaxReturns.For(data, reg, period, rules: rules);
                string currency = CurrencyCode(amounts.Currency);
                return new ShopifySummaryRegistration(
                    reg.AgencyId,
                    Text(SalesTaxRegistrations.AgencyName(data, reg.AgencyId, rules)) ?? reg.AgencyId,
                    currency,
                    period.Start,
                    period.End,
                    SalesTaxDueDates.For(reg, period.End, rules, businessType, SalesTaxPeriods.HomeRegionOf(data, reg)),
                    ArgoMoney.ToMinorUnits(amounts.Parts.Sum(p => p.Collected - p.Refunded), currency),
                    ArgoMoney.ToMinorUnits(amounts.Parts.Sum(p => p.ClaimedBack - p.Reversed), currency));
            })
            .ToList();

        // The Overview warns about every place sent, so only those halfway to their threshold go, as the website's own estimate does.
        var unregistered = UnregisteredSales.ByPlace(data, today.Year, rules, today.Date)
            .Where(place => place.Threshold is { } threshold && place.Total > 0 && place.Total * 2 >= threshold)
            .Take(MaxPlaces)
            .Select(place =>
            {
                string currency = CurrencyCode(place.Currency);
                return new ShopifySummaryPlace(
                    Text(place.Name) ?? place.Country,
                    ArgoMoney.ToMinorUnits(place.Total, currency),
                    currency,
                    place.Threshold is { } threshold ? ArgoMoney.ToMinorUnits(threshold, currency) : null,
                    Text(place.ThresholdText));
            })
            .ToList();

        var matched = data.BankImportSessions
            .SelectMany(s => s.Lines)
            .Where(l => l.MatchStatus == BankLineMatchStatus.Ignored && !string.IsNullOrWhiteSpace(l.ShopifyPayoutId)
                        && l.ShopifyPayoutId.Length <= MaxPayoutIdLength)
            .Select(l => l.ShopifyPayoutId!)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxPayoutIds)
            .ToList();

        return new ShopifySummaryPayload(DateTime.UtcNow, CurrencyCode(data.Settings.Localization.Currency), registrations, unregistered, matched);
    }

    private static string CurrencyCode(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();

    internal static string? Text(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length <= MaxText)
        {
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        int cut = char.IsHighSurrogate(text[MaxText - 2]) ? MaxText - 2 : MaxText - 1;
        return text[..cut] + "\u2026";
    }
}

/// <summary>Writes a date as YYYY-MM-DD, the form the website reads.</summary>
public sealed class ShopifyDayConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DateTime.ParseExact(reader.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}

/// <summary>Writes an optional date as YYYY-MM-DD or null.</summary>
public sealed class ShopifyOptionalDayConverter : JsonConverter<DateTime?>
{
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Null ? null : DateTime.ParseExact(reader.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is { } day)
            writer.WriteStringValue(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        else
            writer.WriteNullValue();
    }
}
