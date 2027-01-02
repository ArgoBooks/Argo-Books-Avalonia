using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>An alphanumeric tax code for creditable withholding: WI codes when the payee is an individual, WC codes when it is a corporation.</summary>
public sealed record BirAtc(string Code, string Description, decimal Percent)
{
    public bool ForCorporations => Code.StartsWith("WC", StringComparison.Ordinal);

    public override string ToString() => $"{Code} · {Percent.ToString("0.##", CultureInfo.InvariantCulture)}% · {Description}";

    public string Label => ToString();
}

/// <summary>BIR's creditable withholding tax codes with their rates, which a customer's BIR Form 2307 quotes.</summary>
public static class BirAtcCodes
{
    private const string Small = "gross income P3M or less";
    private const string Large = "gross income over P3M or VAT-registered";
    private const string CorporateSmall = "gross income P720,000 or less";
    private const string CorporateLarge = "gross income over P720,000";

    // Schedule of Alphanumeric Tax Codes, BIR Form 1601-EQ (January 2019): https://bir-cdn.bir.gov.ph/local/pdf/1601-EQ%20January%202019%20ENCS%20final.pdf
    public static readonly IReadOnlyList<BirAtc> All =
    [
        new("WI010", $"Professional fees: lawyers, CPAs, engineers and other professionals, {Small}", 5m),
        new("WI011", $"Professional fees: lawyers, CPAs, engineers and other professionals, {Large}", 10m),
        new("WC010", $"Professional fees: lawyers, CPAs, engineers and other professionals, {CorporateSmall}", 10m),
        new("WC011", $"Professional fees: lawyers, CPAs, engineers and other professionals, {CorporateLarge}", 15m),
        new("WI020", $"Professional entertainers, {Small}", 5m),
        new("WI021", $"Professional entertainers, {Large}", 10m),
        new("WC020", $"Professional entertainers, {CorporateSmall}", 10m),
        new("WC021", $"Professional entertainers, {CorporateLarge}", 15m),
        new("WI030", $"Professional athletes, {Small}", 5m),
        new("WI031", $"Professional athletes, {Large}", 10m),
        new("WC030", $"Professional athletes, {CorporateSmall}", 10m),
        new("WC031", $"Professional athletes, {CorporateLarge}", 15m),
        new("WI040", $"Movie, stage, radio, television and musical directors and producers, {Small}", 5m),
        new("WI041", $"Movie, stage, radio, television and musical directors and producers, {Large}", 10m),
        new("WC040", $"Movie, stage, radio, television and musical directors and producers, {CorporateSmall}", 10m),
        new("WC041", $"Movie, stage, radio, television and musical directors and producers, {CorporateLarge}", 15m),
        new("WI050", $"Management and technical consultants, {Small}", 5m),
        new("WI051", $"Management and technical consultants, {Large}", 10m),
        new("WC050", $"Management and technical consultants, {CorporateSmall}", 10m),
        new("WC051", $"Management and technical consultants, {CorporateLarge}", 15m),
        new("WI060", $"Business and bookkeeping agents and agencies, {Small}", 5m),
        new("WI061", $"Business and bookkeeping agents and agencies, {Large}", 10m),
        new("WC060", $"Business and bookkeeping agents and agencies, {CorporateSmall}", 10m),
        new("WC061", $"Business and bookkeeping agents and agencies, {CorporateLarge}", 15m),
        new("WI070", $"Insurance agents and insurance adjusters, {Small}", 5m),
        new("WI071", $"Insurance agents and insurance adjusters, {Large}", 10m),
        new("WC070", $"Insurance agents and insurance adjusters, {CorporateSmall}", 10m),
        new("WC071", $"Insurance agents and insurance adjusters, {CorporateLarge}", 15m),
        new("WI080", $"Other recipients of talent fees, {Small}", 5m),
        new("WI081", $"Other recipients of talent fees, {Large}", 10m),
        new("WC080", $"Other recipients of talent fees, {CorporateSmall}", 10m),
        new("WC081", $"Other recipients of talent fees, {CorporateLarge}", 15m),
        new("WI090", $"Fees of directors who are not employees of the company, {Small}", 5m),
        new("WI091", $"Fees of directors who are not employees of the company, {Large}", 10m),
        new("WI100", "Rentals: real property used in business, personal property over P10,000 a year, poles, satellites, transmission facilities and billboards", 5m),
        new("WC100", "Rentals: real property used in business, personal property over P10,000 a year, poles, satellites, transmission facilities and billboards", 5m),
        new("WI110", "Cinematographic film rentals", 5m),
        new("WC110", "Cinematographic film rentals", 5m),
        new("WI120", "Income payments to certain contractors", 2m),
        new("WC120", "Income payments to certain contractors", 2m),
        new("WI130", "Income distribution to beneficiaries of estates and trusts", 15m),
        new("WI139", $"Commissions of customs, insurance, stock, immigration and commercial brokers, agents of professional entertainers and real estate service practitioners, {Small}", 5m),
        new("WI140", $"Commissions of customs, insurance, stock, immigration and commercial brokers, agents of professional entertainers and real estate service practitioners, {Large}", 10m),
        new("WC139", $"Commissions of customs, insurance, stock, immigration and commercial brokers, agents of professional entertainers and real estate service practitioners, {CorporateSmall}", 10m),
        new("WC140", $"Commissions of customs, insurance, stock, immigration and commercial brokers, agents of professional entertainers and real estate service practitioners, {CorporateLarge}", 15m),
        new("WI151", $"Professional fees paid to medical practitioners by hospitals, clinics and HMOs, {Small}", 5m),
        new("WI150", $"Professional fees paid to medical practitioners by hospitals, clinics and HMOs, {Large}", 10m),
        new("WC151", $"Professional fees paid to medical practitioners by hospitals, clinics and HMOs, {CorporateSmall}", 10m),
        new("WC150", $"Professional fees paid to medical practitioners by hospitals, clinics and HMOs, {CorporateLarge}", 15m),
        new("WI152", "Payments by general professional partnerships to their partners, P720,000 or less", 10m),
        new("WI153", "Payments by general professional partnerships to their partners, over P720,000", 15m),
        new("WI156", "Income payments made by credit card companies", 0.5m),
        new("WC156", "Income payments made by credit card companies", 0.5m),
        new("WI159", "Additional income payments to government personnel from importers, shipping and airline companies for overtime services", 15m),
        new("WI640", "Payments by government offices and GOCCs to local suppliers of goods", 1m),
        new("WC640", "Payments by government offices and GOCCs to local suppliers of goods", 1m),
        new("WI157", "Payments by government offices and GOCCs to local suppliers of services", 2m),
        new("WC157", "Payments by government offices and GOCCs to local suppliers of services", 2m),
        new("WI158", "Payments by top withholding agents to local suppliers of goods", 1m),
        new("WC158", "Payments by top withholding agents to local suppliers of goods", 1m),
        new("WI160", "Payments by top withholding agents to local suppliers of services", 2m),
        new("WC160", "Payments by top withholding agents to local suppliers of services", 2m),
        new("WI515", $"Commissions of independent and exclusive sales representatives and marketing agents, {Small}", 5m),
        new("WI516", $"Commissions of independent and exclusive sales representatives and marketing agents, {Large}", 10m),
        new("WC515", $"Commissions of independent and exclusive sales representatives and marketing agents, {CorporateSmall}", 10m),
        new("WC516", $"Commissions of independent and exclusive sales representatives and marketing agents, {CorporateLarge}", 15m),
        new("WI530", "Payments to embalmers by funeral parlors", 1m),
        new("WI535", "Payments by pre-need companies to funeral parlors", 1m),
        new("WC535", "Payments by pre-need companies to funeral parlors", 1m),
        new("WI540", "Tolling fees paid to refineries", 5m),
        new("WC540", "Tolling fees paid to refineries", 5m),
        new("WI610", "Payments to suppliers of agricultural products over P300,000 in the year", 1m),
        new("WC610", "Payments to suppliers of agricultural products over P300,000 in the year", 1m),
        new("WI630", "Purchases of minerals, mineral products and quarry resources", 5m),
        new("WC630", "Purchases of minerals, mineral products and quarry resources", 5m),
        new("WI632", "Purchases of gold by the Bangko Sentral ng Pilipinas from gold miners and suppliers", 1m),
        new("WC632", "Purchases of gold by the Bangko Sentral ng Pilipinas from gold miners and suppliers", 1m),
        new("WI650", "MERALCO refunds of meter deposits, active contracts", 15m),
        new("WC650", "MERALCO refunds of meter deposits, active contracts", 15m),
        new("WI651", "MERALCO refunds of meter deposits, terminated contracts", 15m),
        new("WC651", "MERALCO refunds of meter deposits, terminated contracts", 15m),
        new("WI660", "Interest on MERALCO meter deposit refunds, residential and general service over 200 kWh", 10m),
        new("WC660", "Interest on MERALCO meter deposit refunds, residential and general service over 200 kWh", 10m),
        new("WI661", "Interest on MERALCO meter deposit refunds, non-residential", 15m),
        new("WC661", "Interest on MERALCO meter deposit refunds, non-residential", 15m),
        new("WI662", "Interest on other distribution utilities' meter deposit refunds, residential and general service over 200 kWh", 10m),
        new("WC662", "Interest on other distribution utilities' meter deposit refunds, residential and general service over 200 kWh", 10m),
        new("WI663", "Interest on other distribution utilities' meter deposit refunds, non-residential", 15m),
        new("WC663", "Interest on other distribution utilities' meter deposit refunds, non-residential", 15m),
        new("WI680", "Purchases of goods and services by political parties and candidates for their campaigns", 5m),
        new("WC680", "Purchases of goods and services by political parties and candidates for their campaigns", 5m),
        new("WC690", "Income payments received by REITs", 1m),
        new("WI710", "Interest from debt instruments that are not deposit substitutes", 15m),
        new("WC710", "Interest from debt instruments that are not deposit substitutes", 15m),
        new("WI720", "Purchases of locally produced raw sugar", 1m),
        new("WC720", "Purchases of locally produced raw sugar", 1m),
    ];

    public static BirAtc? Find(string? code) => code == null ? null : All.FirstOrDefault(a => a.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The codes for the business as a payee: WI codes for a sole proprietor, WC codes for any other business, both when no business type is set.</summary>
    public static IReadOnlyList<BirAtc> For(CompanyData? data)
    {
        string? type = data?.Settings.Company.BusinessType;
        if (string.IsNullOrWhiteSpace(type))
            return All;
        bool individual = type == CompanyInfo.SoleProprietorship;
        return [.. All.Where(a => a.ForCorporations != individual)];
    }
}
