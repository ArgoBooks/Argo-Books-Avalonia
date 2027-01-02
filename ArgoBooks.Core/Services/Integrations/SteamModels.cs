namespace ArgoBooks.Core.Services.Integrations;

/// <summary>The days whose Steam sales changed since a watermark, and the watermark to send next time.</summary>
public record SteamChangedDates(IReadOnlyList<string> Dates, string Highwatermark);

/// <summary>One row of Steam's detailed sales report. Amounts are US dollars with four decimals; returns are negative.</summary>
public record SteamSalesRow(
    string Date,
    string LineItemType,
    string? PackageSaleType,
    long PackageId,
    long AppId,
    long PrimaryAppId,
    long GameItemId,
    string? CountryCode,
    int GrossUnitsSold,
    int GrossUnitsReturned,
    decimal GrossSalesUsd,
    decimal GrossReturnsUsd,
    decimal NetTaxUsd,
    int NetUnitsSold,
    decimal NetSalesUsd,
    int RevenueShareTier);

/// <summary>The name Steam gives an in-game item.</summary>
public record SteamGameItem(long AppId, long GameItemId, string Description);

/// <summary>Every row of one day's sales, with the names Steam sent for its packages, apps and items.</summary>
public record SteamDaySales(
    string RawDate,
    IReadOnlyList<SteamSalesRow> Rows,
    IReadOnlyDictionary<long, string> Packages,
    IReadOnlyDictionary<long, string> Apps,
    IReadOnlyList<SteamGameItem> GameItems,
    string? PartnerName);

/// <summary>Result of validating a pasted Steam key.</summary>
public record SteamValidationResult(bool Ok, string? AccountLabel, string? ErrorMessage, int? UnexpectedStatus = null);
