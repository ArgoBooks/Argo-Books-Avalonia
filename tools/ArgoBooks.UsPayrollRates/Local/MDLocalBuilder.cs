using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.UsPayrollRates.Census;

namespace ArgoBooks.UsPayrollRates.Local;

/// <summary>
/// Writes local/MD.json: the 24 county rates from the Comptroller's 2026 withholding sources, joined to the Census county files
/// for each county's ZIP codes and Census key.
/// </summary>
public class MDLocalBuilder : ILocalBuilder
{
    private const string Collector = "MD-COMPTROLLER";

    // County code and name as the Comptroller's 2026 memo (Attachment 1) lists them, with the Census county GEOID.
    private static readonly (string Code, string Name, string Geoid)[] Counties =
    [
        ("01", "Allegany County", "24001"), ("02", "Anne Arundel County", "24003"), ("03", "Baltimore County", "24005"),
        ("04", "Baltimore City", "24510"), ("05", "Calvert County", "24009"), ("06", "Caroline County", "24011"),
        ("07", "Carroll County", "24013"), ("08", "Cecil County", "24015"), ("09", "Charles County", "24017"),
        ("10", "Dorchester County", "24019"), ("11", "Frederick County", "24021"), ("12", "Garrett County", "24023"),
        ("13", "Harford County", "24025"), ("14", "Howard County", "24027"), ("15", "Kent County", "24029"),
        ("16", "Montgomery County", "24031"), ("17", "Prince George's County", "24033"), ("18", "Queen Anne's County", "24035"),
        ("19", "St. Mary's County", "24037"), ("20", "Somerset County", "24039"), ("21", "Talbot County", "24041"),
        ("22", "Washington County", "24043"), ("23", "Wicomico County", "24045"), ("24", "Worcester County", "24047"),
    ];

    // Flat county rates for 2026; Anne Arundel (02) and Frederick (11) are progressive and listed separately.
    private static readonly Dictionary<string, decimal> FlatRates = new()
    {
        ["01"] = 0.0320m, ["03"] = 0.0320m, ["04"] = 0.0320m, ["05"] = 0.0320m, ["06"] = 0.0320m, ["07"] = 0.0303m,
        ["08"] = 0.0274m, ["09"] = 0.0303m, ["10"] = 0.0330m, ["12"] = 0.0265m, ["13"] = 0.0306m, ["14"] = 0.0320m,
        ["15"] = 0.0330m, ["16"] = 0.0320m, ["17"] = 0.0320m, ["18"] = 0.0320m, ["19"] = 0.0320m, ["20"] = 0.0320m,
        ["21"] = 0.0240m, ["22"] = 0.0295m, ["23"] = 0.0320m, ["24"] = 0.0225m,
    };

    private static readonly object[] AnneArundelSingle =
        [new { upTo = 50000m, rate = 0.0270m }, new { upTo = 400000m, rate = 0.0294m }, new { rate = 0.0320m }];

    private static readonly object[] AnneArundelJoint =
        [new { upTo = 75000m, rate = 0.0270m }, new { upTo = 480000m, rate = 0.0294m }, new { rate = 0.0320m }];

    private static readonly object[] FrederickSingle =
        [new { upTo = 25000m, rate = 0.0225m }, new { upTo = 50000m, rate = 0.0275m }, new { upTo = 150000m, rate = 0.0296m }, new { rate = 0.0320m }];

    private static readonly object[] FrederickJoint =
        [new { upTo = 25000m, rate = 0.0225m }, new { upTo = 100000m, rate = 0.0275m }, new { upTo = 250000m, rate = 0.0296m }, new { rate = 0.0320m }];

    // Montgomery's CY 2027 schedule from County Council Resolution 20-1121 (adopted May 13, 2026): one schedule on Maryland taxable income for single and joint filers.
    private static readonly object[] MontgomerySchedule2027 =
        [new { upTo = 50000m, rate = 0.0270m }, new { upTo = 150000m, rate = 0.0300m }, new { rate = 0.0330m }];

    // Per pay period: the guide's allowance for the standard deduction and the value of one exemption, keyed by periods a year.
    private static readonly Dictionary<string, decimal> StandardDeduction = new()
    {
        ["365"] = 9.31m, ["52"] = 65.38m, ["26"] = 130.76m, ["24"] = 141.66m, ["12"] = 283.33m, ["4"] = 850.00m, ["1"] = 3400m,
    };

    private static readonly Dictionary<string, decimal> Exemption = new()
    {
        ["365"] = 8.77m, ["52"] = 61.54m, ["26"] = 123.08m, ["24"] = 133.33m, ["12"] = 266.67m, ["4"] = 800.00m, ["1"] = 3200m,
    };

    public string State => "MD";

    public bool IsImplemented => true;

    /// <summary>The year of the county rates an edition gets; a later edition keeps the 2027 rates until this builder is given that year's.</summary>
    public static int RatesYear(string editionFolder) =>
        int.Parse(Path.GetFileName(editionFolder.TrimEnd('/', '\\'))[..4], CultureInfo.InvariantCulture) >= 2027 ? 2027 : 2026;

    public void Build(string sourcesFolder, string editionFolder, CensusFiles census)
    {
        bool from2027 = RatesYear(editionFolder) == 2027;
        var areas = new List<UsLocalAreaRates>();
        var zips = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var keys = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);

        foreach ((string code, string name, string geoid) in Counties)
        {
            string? gazetteer = census.Name("county", geoid);
            if (!string.Equals(gazetteer, name, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Census county {geoid} is '{gazetteer}', but the Comptroller's list expects {name}.");
            }

            string id = $"MD-{code}";
            areas.Add(code switch
            {
                "08" when from2027 => County(id, name, 0.0272m, Allowances()),
                "16" when from2027 => County(id, name, 0.0330m, new { standardDeduction = StandardDeduction, exemption = Exemption, singleBrackets = MontgomerySchedule2027, jointBrackets = MontgomerySchedule2027 }),
                "02" => County(id, name, 0.0320m, new { standardDeduction = StandardDeduction, exemption = Exemption, singleBrackets = AnneArundelSingle, jointBrackets = AnneArundelJoint }),
                "11" => County(id, name, 0.0320m, new { standardDeduction = StandardDeduction, exemption = Exemption, singleBrackets = FrederickSingle, jointBrackets = FrederickJoint }),
                _ => County(id, name, FlatRates[code], Allowances()),
            });

            keys[$"county:{geoid}"] = [id];
            foreach (string zip in census.ZipsForCounty(geoid).Where(z => z.Length == 5))
            {
                if (!zips.TryGetValue(zip, out var list))
                {
                    list = [];
                    zips[zip] = list;
                }

                list.Add(id);
            }
        }

        areas.Add(Special("MD-NONRES", "Maryland special nonresident tax", "special", 0.0225m));
        areas.Add(Special("MD-UNKNOWN", "Maryland county not given", "default", 0.0330m));

        var sources = new List<UsSource>
        {
                new UsSource("2026 Maryland State and Local Income Tax Withholding Information (Central Payroll Bureau memo, Attachment 1)", "February 4, 2026",
                    "https://www.marylandcomptroller.gov/content/dam/mdcomp/md/state-payroll/memos/2026/2026-maryland-state-and-local-withholding-information.pdf"),
                new UsSource("Maryland Employer Withholding Guide", "Revised December 2025",
                    "https://www.marylandcomptroller.gov/content/dam/mdcomp/tax/instructions/withholding/2026/withholding-guide.pdf"),
                new UsSource("Withholding Tax Facts January 2026 - December 2026 (COM RAD 098)", "Revised 12/25",
                    "https://www.marylandcomptroller.gov/content/dam/mdcomp/tax/legal-publications/facts/withholding-tax-facts-2026.pdf"),
                new UsSource("Tax Alert: changes to standard and itemized deductions and to state and local income tax rates from the 2025 legislative session", "Revised December 22, 2025",
                    "https://www.marylandcomptroller.gov/content/dam/mdcomp/tax/legal-publications/alerts/tax-alert-changes-to-standard-and-itemized-deductions-and-to-state-and-local-income-tax-rates-from-the-2025-legislative-session.pdf"),
        };

        if (from2027)
        {
            sources.Add(new UsSource("Department of Legislative Services, Local Income Tax Rates table (CY 2027 column: Cecil 2.72%, Montgomery 2.70/3.00/3.30%)", "2026",
                "https://dls.maryland.gov/pubs/prod/NoPblTabPDF/CountyTaxRates.pdf"));
            sources.Add(new UsSource("Montgomery County Council Resolution No. 20-1121, County Income Tax Rate Increase and Brackets", "Adopted May 13, 2026", "https://apps.montgomerycountymd.gov/ccllims/DownloadFilePage?FileName=12808_1_26787_Resolution_20-1121_Adopted_20260513.pdf"));
        }

        var file = new LocalFile
        {
            Sources = sources,
            Collectors =
            [
                new UsCollector
                {
                    Id = Collector,
                    Name = "Comptroller of Maryland",
                    Deposits =
                    [
                        // Accelerated filers (withheld $15,000 or more the year before) pay within three business days of the pay date.
                        new UsDepositOption { Frequency = UsDepositFrequency.Semiweekly, Due = new UsDueRule { Rule = "daysAfterPayDate", Days = 3 } },
                        new UsDepositOption { Frequency = UsDepositFrequency.Monthly, Due = new UsDueRule { Rule = "dayOfNextMonth", Day = 15 } },
                        new UsDepositOption { Frequency = UsDepositFrequency.Quarterly, Due = new UsDueRule { Rule = "dayOfMonthAfterQuarter", Day = 15 } },
                        new UsDepositOption { Frequency = UsDepositFrequency.Annually, Due = new UsDueRule { Rule = "annual", Month = 1, Day = 15 } },
                    ],
                },
            ],
            Areas = areas,
            Zips = zips,
            Census = keys,
        };

        var options = new JsonSerializerOptions(UsRateJson.Options)
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        Directory.CreateDirectory(Path.Combine(editionFolder, "local"));
        File.WriteAllText(Path.Combine(editionFolder, "local", "MD.json"), JsonSerializer.Serialize(file, options) + Environment.NewLine);
    }

    private static object Allowances() => new { standardDeduction = StandardDeduction, exemption = Exemption };

    private static UsLocalAreaRates County(string id, string name, decimal rate, object parameters) => new()
    {
        Id = id,
        State = "MD",
        Name = name,
        Kind = "county",
        Family = "md-county",
        ResidentRate = rate,
        NonresidentRate = 0.0225m,
        CollectorId = Collector,
        EffectiveFrom = new DateTime(2026, 1, 1),
        Parameters = JsonSerializer.SerializeToElement(parameters),
    };

    // The nonresident and unknown-county areas have no ZIP or Census key, so a screen never offers them for picking.
    private static UsLocalAreaRates Special(string id, string name, string kind, decimal rate) => new()
    {
        Id = id,
        State = "MD",
        Name = name,
        Kind = kind,
        Family = "md-county",
        ResidentRate = rate,
        NonresidentRate = rate,
        CollectorId = Collector,
        EffectiveFrom = new DateTime(2026, 1, 1),
        Parameters = JsonSerializer.SerializeToElement(Allowances()),
    };

    private class LocalFile
    {
        [JsonPropertyName("sources")]
        public List<UsSource> Sources { get; set; } = [];

        [JsonPropertyName("collectors")]
        public List<UsCollector> Collectors { get; set; } = [];

        [JsonPropertyName("areas")]
        public List<UsLocalAreaRates> Areas { get; set; } = [];

        [JsonPropertyName("zips")]
        public SortedDictionary<string, List<string>> Zips { get; set; } = [];

        [JsonPropertyName("census")]
        public SortedDictionary<string, List<string>> Census { get; set; } = [];
    }
}
