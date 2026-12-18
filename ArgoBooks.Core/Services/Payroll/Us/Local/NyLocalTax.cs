using System.Text.Json;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>New York City resident withholding (NYS-50-T-NYC) and Yonkers resident surcharge and non-resident earnings tax (NYS-50-T-Y), worked out with each guide's exact calculation method from the tables in the edition.</summary>
public sealed class NyLocalTax : IUsLocalTax
{
    public const string NewYorkCityId = "NY-NYC";
    public const string YonkersId = "NY-YONKERS";

    // Pay periods a year that have their own tables, tried in this order when converting another pay period.
    private static readonly int[] CommonPeriods = [12, 24, 26, 52];

    public string State => "NY";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("filingStatus", "Marital status for New York City and Yonkers", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single or head of household"),
            new UsStateFormOption("married", "Married"),
        ], Help: "Married but withhold at higher single rate counts as single."),
        new UsStateFormField("nycAllowances", "New York City allowances", UsStateFormFieldKind.Count, Help: "IT-2104 line 2."),
        new UsStateFormField("yonkersAllowances", "Yonkers allowances", UsStateFormFieldKind.Count, Help: "IT-2104 line 1."),
        new UsStateFormField("nycAdditional", "Extra New York City withholding each pay", UsStateFormFieldKind.Money, Help: "IT-2104 line 4."),
        new UsStateFormField("yonkersAdditional", "Extra Yonkers withholding each pay", UsStateFormFieldKind.Money, Help: "IT-2104 line 5."),
    ];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        var lines = new List<UsTaxLine>();
        UsLocalAreaRates? city = input.HomeAreas.FirstOrDefault(a => Is(a, NewYorkCityId));
        if (city != null)
        {
            lines.Add(CityLine(input, city));
        }

        UsLocalAreaRates? yonkers = input.HomeAreas.FirstOrDefault(a => Is(a, YonkersId));
        bool resident = yonkers != null;
        yonkers ??= input.WorkAreas.FirstOrDefault(a => Is(a, YonkersId));
        if (yonkers != null)
        {
            lines.Add(YonkersLine(input, yonkers, resident));
        }

        return lines;
    }

    private static bool Is(UsLocalAreaRates area, string id) => string.Equals(area.Id, id, StringComparison.OrdinalIgnoreCase);

    private UsTaxLine CityLine(UsLocalTaxInput input, UsLocalAreaRates area)
    {
        ResidentParameters p = Read<ResidentParameters>(area);
        decimal tax = Resident(p, Married(input), (int)(input.Form?.Number("nycAllowances") ?? 0m), input.Wages, input.PayPeriodsPerYear, 1m);
        tax += input.SupplementalWages * p.SupplementalRate;
        return Line(area, tax + Extra(input.Form, "nycAdditional"), input);
    }

    private UsTaxLine YonkersLine(UsLocalTaxInput input, UsLocalAreaRates area, bool resident)
    {
        YonkersParameters p = Read<YonkersParameters>(area);
        decimal tax;
        if (resident)
        {
            tax = Resident(p, Married(input), YonkersAllowances(input), input.Wages, input.PayPeriodsPerYear, p.Surcharge)
                + input.SupplementalWages * p.SupplementalRate
                + Extra(input.Form, "yonkersAdditional");
        }
        else
        {
            tax = ForPeriod(p.Nonresident.Tables, input.Wages, input.PayPeriodsPerYear,
                    (table, wages, _) => TaxableWages(table, wages) * p.NonresidentRate)
                + input.SupplementalWages * p.NonresidentSupplementalRate;
        }

        return Line(area, tax, input);
    }

    private static UsTaxLine Line(UsLocalAreaRates area, decimal tax, UsLocalTaxInput input) => new()
    {
        Code = UsTaxCodes.Local(area.Id),
        Name = area.Name,
        AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
        AgencyName = input.Rates.Collectors.FirstOrDefault(c => c.Id == area.CollectorId)?.Name ?? string.Empty,
        Employee = Math.Round(tax, 2, MidpointRounding.AwayFromZero),
        TaxableWages = input.Wages + input.SupplementalWages,
    };

    private static decimal Extra(UsStateForm? form, string key) => form == null ? 0m : Math.Max(0m, form.Number(key));

    private static T Read<T>(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object
            ? area.Parameters.Deserialize<T>(UsRateJson.Options) ?? throw new InvalidDataException($"{area.Id} has no tax tables.")
            : throw new InvalidDataException($"{area.Id} has no tax tables.");

    // The employee's own certificate wins; otherwise the New York state certificate saved as the work state's or the home state's.
    private static UsStateForm? StateForm(UsLocalTaxInput input)
    {
        UsEmployee? us = input.Employee.Us;
        if (us == null)
        {
            return null;
        }

        return UsTaxCodes.Normalize(input.Employee.Province) == "NY" ? us.StateForm : us.HomeStateForm;
    }

    private static bool Married(UsLocalTaxInput input)
    {
        string status = input.Form?.Choice(UsStateForm.FilingStatusKey, string.Empty) ?? string.Empty;
        if (status.Length == 0)
        {
            status = StateForm(input)?.Choice(UsStateForm.FilingStatusKey, string.Empty) ?? string.Empty;
        }

        return string.Equals(status.Trim(), "married", StringComparison.OrdinalIgnoreCase);
    }

    private static int YonkersAllowances(UsLocalTaxInput input)
    {
        if (input.Form != null && input.Form.Fields.TryGetValue("yonkersAllowances", out string? value) && !string.IsNullOrWhiteSpace(value))
        {
            return (int)input.Form.Number("yonkersAllowances");
        }

        return (int)(StateForm(input)?.Number(UsStateForm.AllowancesKey) ?? 0m);
    }

    /// <summary>The period's tax before rounding: the table for the pay period, or the nearest common period's table scaled up or down.</summary>
    private static decimal Resident(ResidentParameters p, bool married, int allowances, decimal wages, int periods, decimal surcharge)
    {
        string status = married ? "married" : "single";
        return ForPeriod(p.Tables[status], wages, periods, (table, scaled, key) =>
        {
            decimal net = scaled - (p.Deduction[status][key] + p.Exemption[key] * allowances);
            return net <= 0m ? 0m : Table(table, net, int.Parse(key), p.TopRates?.GetValueOrDefault(status)) * surcharge;
        });
    }

    private static decimal Table(TaxTable table, decimal net, int periods, List<TopBand>? top)
    {
        if (top is { Count: > 0 } && table.TopRatesFrom is { } limit && net >= limit)
        {
            decimal annual = net * periods;
            TopBand band = top.LastOrDefault(b => b.Over <= annual) ?? top[0];
            return annual * band.Rate / periods;
        }

        TaxRow row = table.Rows.Last(r => r.Over <= net);
        return (net - row.Over) * row.Rate + row.Base;
    }

    private static decimal TaxableWages(ExclusionTable table, decimal wages)
    {
        if (wages < table.NoTaxBelow)
        {
            return 0m;
        }

        return wages - table.Rows.Last(r => r.From <= wages).Exclusion;
    }

    private static decimal ForPeriod<TTable>(Dictionary<string, TTable> tables, decimal wages, int periods, Func<TTable, decimal, string, decimal> work)
    {
        if (tables.TryGetValue(periods.ToString(), out TTable? own))
        {
            return work(own, wages, periods.ToString());
        }

        foreach (int common in CommonPeriods)
        {
            if (periods > 0 && common % periods == 0 && tables.TryGetValue(common.ToString(), out TTable? table))
            {
                int factor = common / periods;
                return work(table, wages / factor, common.ToString()) * factor;
            }
        }

        // A pay period no common table divides into is annualized and the yearly tax split back across the periods.
        return work(tables["1"], wages * periods, "1") / Math.Max(periods, 1);
    }

    private class ResidentParameters
    {
        [JsonPropertyName("supplementalRate")]
        public decimal SupplementalRate { get; set; }

        [JsonPropertyName("deduction")]
        public Dictionary<string, Dictionary<string, decimal>> Deduction { get; set; } = [];

        [JsonPropertyName("exemption")]
        public Dictionary<string, decimal> Exemption { get; set; } = [];

        [JsonPropertyName("tables")]
        public Dictionary<string, Dictionary<string, TaxTable>> Tables { get; set; } = [];

        [JsonPropertyName("topRates")]
        public Dictionary<string, List<TopBand>>? TopRates { get; set; }
    }

    private sealed class YonkersParameters : ResidentParameters
    {
        [JsonPropertyName("surcharge")]
        public decimal Surcharge { get; set; }

        [JsonPropertyName("nonresidentRate")]
        public decimal NonresidentRate { get; set; }

        [JsonPropertyName("nonresidentSupplementalRate")]
        public decimal NonresidentSupplementalRate { get; set; }

        [JsonPropertyName("nonresident")]
        public NonresidentParameters Nonresident { get; set; } = new();
    }

    private sealed class NonresidentParameters
    {
        [JsonPropertyName("tables")]
        public Dictionary<string, ExclusionTable> Tables { get; set; } = [];
    }

    private sealed class TaxTable
    {
        [JsonPropertyName("rows")]
        public List<TaxRow> Rows { get; set; } = [];

        [JsonPropertyName("topRatesFrom")]
        public decimal? TopRatesFrom { get; set; }
    }

    private sealed class TaxRow
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("base")]
        public decimal Base { get; set; }
    }

    private sealed class TopBand
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }

    private sealed class ExclusionTable
    {
        [JsonPropertyName("noTaxBelow")]
        public decimal NoTaxBelow { get; set; }

        [JsonPropertyName("rows")]
        public List<ExclusionRow> Rows { get; set; } = [];
    }

    private sealed class ExclusionRow
    {
        [JsonPropertyName("from")]
        public decimal From { get; set; }

        [JsonPropertyName("exclusion")]
        public decimal Exclusion { get; set; }
    }
}
