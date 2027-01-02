namespace ArgoBooks.Core.Services.Philippines;

/// <summary>An alphanumeric tax code for expanded withholding tax: what is paid for, to whom, and the rate.</summary>
/// <param name="Rate">The rate in percent, such as 5 for 5%.</param>
/// <param name="Nature">What the payment is for, as the 2307's first column prints it.</param>
/// <param name="Condition">When this code rather than its pair applies, such as the payee's gross income for the year, or empty when it has no pair.</param>
public sealed record BirAtc(string Code, decimal Rate, string Nature, string Condition)
{
    /// <summary>Whether the payee is a person (WI codes) rather than a corporation or other juridical person (WC codes).</summary>
    public bool IsIndividual => Code.StartsWith("WI", StringComparison.Ordinal);
}

/// <summary>The expanded withholding codes a business meets when it pays its suppliers, from BIR's schedule of ATCs.</summary>
public static class BirAtcs
{
    private const string PersonLow = "Gross income for the year of ₱3M or less";
    private const string PersonHigh = "Gross income over ₱3M, or VAT-registered";
    private const string CompanyLow = "Gross income for the year of ₱720,000 or less";
    private const string CompanyHigh = "Gross income over ₱720,000";

    // Schedule of Alphanumeric Tax Codes, page 2 of BIR Form 1601-EQ: https://bir-cdn.bir.gov.ph/local/pdf/1601-EQ%20January%202019%20ENCS%20final.pdf
    public static readonly IReadOnlyList<BirAtc> All = Build();

    public static BirAtc? Find(string? code) => All.FirstOrDefault(a => string.Equals(a.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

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

        void Single(string number, decimal rate, string nature, bool corporations = true, string condition = "")
        {
            list.Add(new BirAtc($"WI{number}", rate, nature, condition));
            if (corporations)
                list.Add(new BirAtc($"WC{number}", rate, nature, condition));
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
        Tiered("139", "Commissions of customs, insurance, stock, immigration and commercial brokers, agents of entertainers and real estate service practitioners");
        // BIR numbers the medical practitioners' pair the other way round: 151 is the lower rate and 150 the higher.
        list.Add(new BirAtc("WI151", 5m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", PersonLow));
        list.Add(new BirAtc("WI150", 10m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", PersonHigh));
        list.Add(new BirAtc("WC151", 10m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", CompanyLow));
        list.Add(new BirAtc("WC150", 15m, "Professional fees of medical practitioners paid by hospitals, clinics and HMOs", CompanyHigh));
        Single("158", 1m, "Purchases of goods by top withholding agents");
        Single("160", 2m, "Purchases of services by top withholding agents");
        Tiered("515", "Commissions and rebates of independent sales representatives and marketing agents");
        Single("530", 1m, "Payments to embalmers by funeral parlors", corporations: false);
        Single("610", 1m, "Purchases of agricultural products", condition: "Over ₱300,000 from the supplier in the year");
        return list;
    }

    private static string Next(string number) =>
        (int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) + 1).ToString("000", System.Globalization.CultureInfo.InvariantCulture);
}
