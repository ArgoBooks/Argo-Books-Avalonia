using System.Globalization;
using ArgoBooks.Core.Services.Philippines;
using ArgoBooks.Localization;
using Avalonia.Data.Converters;

namespace ArgoBooks.Converters;

/// <summary>The ATC descriptions in the app's language for the screen, while BIR forms print BIR's English.</summary>
public static class BirAtcText
{
    public static string Nature(BirAtc atc) => atc.Nature switch
    {
        "Professional fees (lawyers, CPAs, engineers, etc.)" => "Professional fees (lawyers, CPAs, engineers, etc.)".Translate(),
        "Professional entertainers (actors, singers, lyricists, composers, emcees)" => "Professional entertainers (actors, singers, lyricists, composers, emcees)".Translate(),
        "Professional athletes" => "Professional athletes".Translate(),
        "Directors and producers of movies, stage, radio, television and musical productions" => "Directors and producers of movies, stage, radio, television and musical productions".Translate(),
        "Management and technical consultants" => "Management and technical consultants".Translate(),
        "Business and bookkeeping agents and agencies" => "Business and bookkeeping agents and agencies".Translate(),
        "Insurance agents and insurance adjusters" => "Insurance agents and insurance adjusters".Translate(),
        "Other recipients of talent fees" => "Other recipients of talent fees".Translate(),
        "Fees of directors who are not employees of the company" => "Fees of directors who are not employees of the company".Translate(),
        "Rentals of real and personal property used in business" => "Rentals of real and personal property used in business".Translate(),
        "Cinematographic film rentals" => "Cinematographic film rentals".Translate(),
        "Income payments to certain contractors" => "Income payments to certain contractors".Translate(),
        "Income distribution to beneficiaries of estates and trusts" => "Income distribution to beneficiaries of estates and trusts".Translate(),
        "Commissions of customs, insurance, stock, immigration and commercial brokers, agents of entertainers and real estate service practitioners" => "Commissions of customs, insurance, stock, immigration and commercial brokers, agents of entertainers and real estate service practitioners".Translate(),
        "Income payments made by credit card companies" => "Income payments made by credit card companies".Translate(),
        "Additional income payments to government personnel from importers, shipping and airline companies for overtime services" => "Additional income payments to government personnel from importers, shipping and airline companies for overtime services".Translate(),
        "Payments by government offices and GOCCs to local suppliers of goods" => "Payments by government offices and GOCCs to local suppliers of goods".Translate(),
        "Payments by government offices and GOCCs to local suppliers of services" => "Payments by government offices and GOCCs to local suppliers of services".Translate(),
        "Purchases of goods by top withholding agents" => "Purchases of goods by top withholding agents".Translate(),
        "Purchases of services by top withholding agents" => "Purchases of services by top withholding agents".Translate(),
        "Commissions and rebates of independent sales representatives and marketing agents" => "Commissions and rebates of independent sales representatives and marketing agents".Translate(),
        "Payments to embalmers by funeral parlors" => "Payments to embalmers by funeral parlors".Translate(),
        "Payments by pre-need companies to funeral parlors" => "Payments by pre-need companies to funeral parlors".Translate(),
        "Tolling fees paid to refineries" => "Tolling fees paid to refineries".Translate(),
        "Purchases of agricultural products" => "Purchases of agricultural products".Translate(),
        "Purchases of minerals, mineral products and quarry resources" => "Purchases of minerals, mineral products and quarry resources".Translate(),
        "Purchases of gold by the Bangko Sentral ng Pilipinas from gold miners and suppliers" => "Purchases of gold by the Bangko Sentral ng Pilipinas from gold miners and suppliers".Translate(),
        "MERALCO refunds of meter deposits, active contracts" => "MERALCO refunds of meter deposits, active contracts".Translate(),
        "MERALCO refunds of meter deposits, terminated contracts" => "MERALCO refunds of meter deposits, terminated contracts".Translate(),
        "Interest on MERALCO meter deposit refunds, residential and general service over 200 kWh" => "Interest on MERALCO meter deposit refunds, residential and general service over 200 kWh".Translate(),
        "Interest on MERALCO meter deposit refunds, non-residential" => "Interest on MERALCO meter deposit refunds, non-residential".Translate(),
        "Interest on other distribution utilities' meter deposit refunds, residential and general service over 200 kWh" => "Interest on other distribution utilities' meter deposit refunds, residential and general service over 200 kWh".Translate(),
        "Interest on other distribution utilities' meter deposit refunds, non-residential" => "Interest on other distribution utilities' meter deposit refunds, non-residential".Translate(),
        "Purchases of goods and services by political parties and candidates for their campaigns" => "Purchases of goods and services by political parties and candidates for their campaigns".Translate(),
        "Interest from debt instruments that are not deposit substitutes" => "Interest from debt instruments that are not deposit substitutes".Translate(),
        "Purchases of locally produced raw sugar" => "Purchases of locally produced raw sugar".Translate(),
        "Remittances by e-marketplace operators and digital financial services providers to online sellers" => "Remittances by e-marketplace operators and digital financial services providers to online sellers".Translate(),
        "Professional fees of medical practitioners paid by hospitals, clinics and HMOs" => "Professional fees of medical practitioners paid by hospitals, clinics and HMOs".Translate(),
        "Payments by general professional partnerships to their partners" => "Payments by general professional partnerships to their partners".Translate(),
        "Income payments received by REITs" => "Income payments received by REITs".Translate(),
        _ => atc.Nature,
    };

    public static string Condition(BirAtc atc) => atc.Condition switch
    {
        "Gross income for the year of ₱3M or less" => "Gross income for the year of ₱3M or less".Translate(),
        "Gross income over ₱3M, or VAT-registered" => "Gross income over ₱3M, or VAT-registered".Translate(),
        "Gross income for the year of ₱720,000 or less" => "Gross income for the year of ₱720,000 or less".Translate(),
        "Gross income over ₱720,000" => "Gross income over ₱720,000".Translate(),
        "Personal property only when over ₱10,000 a year" => "Personal property only when over ₱10,000 a year".Translate(),
        "Over ₱300,000 from the supplier in the year" => "Over ₱300,000 from the supplier in the year".Translate(),
        "On one half of the gross remittance" => "On one half of the gross remittance".Translate(),
        "₱720,000 or less" => "₱720,000 or less".Translate(),
        "Over ₱720,000" => "Over ₱720,000".Translate(),
        _ => atc.Condition,
    };

    /// <summary>The code, its rate and what it is paid for, such as "WC160 · 2% · Purchases of services by top withholding agents".</summary>
    public static string Label(BirAtc atc) =>
        $"{atc.Code} · {atc.Rate.ToString("0.##", CultureInfo.InvariantCulture)}% · {Nature(atc)}" + (atc.Condition.Length > 0 ? $", {Condition(atc).ToLower(CultureInfo.CurrentCulture)}" : string.Empty);
}

/// <summary>Shows an ATC in a list by <see cref="BirAtcText.Label"/>.</summary>
public sealed class BirAtcLabelConverter : IValueConverter
{
    public static readonly BirAtcLabelConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is BirAtc atc ? BirAtcText.Label(atc) : value?.ToString();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
