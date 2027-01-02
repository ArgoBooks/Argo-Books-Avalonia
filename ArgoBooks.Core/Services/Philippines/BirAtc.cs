using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;

namespace ArgoBooks.Core.Services.Philippines;

/// <summary>An alphanumeric tax code for expanded (creditable) withholding: what is paid for, to whom, and the rate.</summary>
/// <param name="Rate">The rate in percent, such as 5 for 5%.</param>
/// <param name="Nature">What the payment is for, as the 2307's first column prints it.</param>
/// <param name="Condition">When this code rather than its pair applies, such as the payee's gross income for the year, or empty when it has no pair.</param>
/// <param name="BaseShare">The share of the payment the rate is taken on, one half for an e-marketplace's remittances.</param>
public sealed record BirAtc(string Code, decimal Rate, string Nature, string Condition, decimal BaseShare = 1m)
{
    /// <summary>The rate on the whole payment, such as 0.5 for 1% on one half.</summary>
    public decimal EffectiveRate => Rate * BaseShare;

    /// <summary>Whether the payee is a person (WI codes) rather than a corporation or other juridical person (WC codes).</summary>
    public bool IsIndividual => Code.StartsWith("WI", StringComparison.Ordinal);

    public string Description => Condition.Length > 0 ? $"{Nature}, {Condition.ToLowerInvariant()}" : Nature;

    public string Label => ToString();

    public override string ToString() => $"{Code} · {Rate.ToString("0.##", CultureInfo.InvariantCulture)}% · {Description}";
}

/// <summary>BIR's schedule of expanded withholding codes, which a business quotes when it withholds from a supplier and a customer's BIR Form 2307 quotes when it withholds from the business.</summary>
public static class BirAtcs
{
    private const string PersonLow = "Gross income for the year of ₱3M or less";
    private const string PersonHigh = "Gross income over ₱3M, or VAT-registered";
    private const string CompanyLow = "Gross income for the year of ₱720,000 or less";
    private const string CompanyHigh = "Gross income over ₱720,000";

    // Schedule of Alphanumeric Tax Codes, page 2 of BIR Form 1601-EQ: https://bir-cdn.bir.gov.ph/local/pdf/1601-EQ%20January%202019%20ENCS%20final.pdf
    public static readonly IReadOnlyList<BirAtc> All = Build();

    public static BirAtc? Find(string? code) => All.FirstOrDefault(a => string.Equals(a.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The codes for the business as a payee: WI codes for a sole proprietor, WC codes for any other business, both when no business type is set.</summary>
    public static IReadOnlyList<BirAtc> For(CompanyData? data)
    {
        string? type = data?.Settings.Company.BusinessType;
        if (string.IsNullOrWhiteSpace(type))
            return All;
        bool individual = type == CompanyInfo.SoleProprietorship;
        return [.. All.Where(a => a.IsIndividual == individual)];
    }

    private static List<BirAtc> Build()
    {
        var list = new List<BirAtc>();

        void Tiered(string number, string nature, bool corporations = true)
        {
            list.Add(new BirAtc($"WI{number}", 5m, nature, PersonLow));
            list.Add(new BirAtc($"WI{Next(number)}", 10m, nature, PersonHigh));
            if (!corporations)
                return;
            list.Add(new BirAtc($"WC{number}", 10m, nature, CompanyLow));
            list.Add(new BirAtc($"WC{Next(number)}", 15m, nature, CompanyHigh));
        }

        void Single(string number, decimal rate, string nature, bool corporations = true, string condition = "", decimal baseShare = 1m)
        {
            list.Add(new BirAtc($"WI{number}", rate, nature, condition, baseShare));
            if (corporations)
                list.Add(new BirAtc($"WC{number}", rate, nature, condition, baseShare));
        }

        Tiered("010", "Professional fees (lawyers, CPAs, engineers, etc.)");
        Tiered("020", "Professional entertainers (actors, singers, lyricists, composers, emcees)");
        Tiered("030", "Professional athletes");
        Tiered("040", "Directors and producers of movies, stage, radio, television and musical productions");
        Tiered("050", "Management and technical consultants");
        Tiered("060", "Business and bookkeeping agents and agencies");
        Tiered("070", "Insurance agents and insurance adjusters");
        Tiered("080", "Other recipients of talent fees");
        Tiered("090", "Fees of directors who are not employees of the company", corporations: false);
        Single("100", 5m, "Rentals of real and personal property used in business", condition: "Personal property only when over ₱10,000 a year");
        Single("110", 5m, "Cinematographic film rentals");
        Single("120", 2m, "Income payments to certain contractors");
        Single("130", 15m, "Income distribution to beneficiaries of estates and trusts", corporations: false);
        Tiered("139", "Commissions of customs, insurance, stock, immigration and commercial brokers, agents of entertainers and real estate service practitioners");
        // BIR numbers the medical practitioners' pair the other way round: 151 is the lower rate and 150 the higher.
        list.Add(new BirAtc("WI151", 5m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", PersonLow));
        list.Add(new BirAtc("WI150", 10m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", PersonHigh));
        list.Add(new BirAtc("WC151", 10m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", CompanyLow));
        list.Add(new BirAtc("WC150", 15m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", CompanyHigh));
        list.Add(new BirAtc("WI152", 10m, "Payments by general professional partnerships to their partners", "₱720,000 or less"));
        list.Add(new BirAtc("WI153", 15m, "Payments by general professional partnerships to their partners", "Over ₱720,000"));
        Single("156", 0.5m, "Income payments made by credit card companies");
        Single("159", 15m, "Additional income payments to government personnel from importers, shipping and airline companies for overtime services", corporations: false);
        Single("640", 1m, "Payments by government offices and GOCCs to local suppliers of goods");
        Single("157", 2m, "Payments by government offices and GOCCs to local suppliers of services");
        Single("158", 1m, "Purchases of goods by top withholding agents");
        Single("160", 2m, "Purchases of services by top withholding agents");
        Tiered("515", "Commissions and rebates of independent sales representatives and marketing agents");
        Single("530", 1m, "Payments to embalmers by funeral parlors", corporations: false);
        Single("535", 1m, "Payments by pre-need companies to funeral parlors");
        Single("540", 5m, "Tolling fees paid to refineries");
        Single("610", 1m, "Purchases of agricultural products", condition: "Over ₱300,000 from the supplier in the year");
        Single("630", 5m, "Purchases of minerals, mineral products and quarry resources");
        Single("632", 1m, "Purchases of gold by the Bangko Sentral ng Pilipinas from gold miners and suppliers");
        Single("650", 15m, "MERALCO refunds of meter deposits, active contracts");
        Single("651", 15m, "MERALCO refunds of meter deposits, terminated contracts");
        Single("660", 10m, "Interest on MERALCO meter deposit refunds, residential and general service over 200 kWh");
        Single("661", 15m, "Interest on MERALCO meter deposit refunds, non-residential");
        Single("662", 10m, "Interest on other distribution utilities' meter deposit refunds, residential and general service over 200 kWh");
        Single("663", 15m, "Interest on other distribution utilities' meter deposit refunds, non-residential");
        Single("680", 5m, "Purchases of goods and services by political parties and candidates for their campaigns");
        list.Add(new BirAtc("WC690", 1m, "Income payments received by REITs", ""));
        Single("710", 15m, "Interest from debt instruments that are not deposit substitutes");
        Single("720", 1m, "Purchases of locally produced raw sugar");
        // RR 16-2023 Sec. 3: https://assets.kpmg.com/content/dam/kpmg/ph/pdf/InTAX/2024/RR%20No.%2016-2023.pdf
        Single("760", 1m, "Remittances by e-marketplace operators and digital financial services providers to online sellers", condition: "On one half of the gross remittance",
            baseShare: 0.5m);
        return list;
    }

    private static string Next(string number) =>
        (int.Parse(number, CultureInfo.InvariantCulture) + 1).ToString("000", CultureInfo.InvariantCulture);
}
