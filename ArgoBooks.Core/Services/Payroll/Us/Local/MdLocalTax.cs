using System.Text.Json;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Local;

/// <summary>
/// Maryland's county income tax, withheld with the state tax: the county rate on wages less the standard deduction allowance and the
/// employee's exemptions, the special 2.25% for nonresidents, and the county's highest rate on a bonus.
/// </summary>
public sealed class MdLocalTax : IUsLocalTax
{
    private const string NonresidentArea = "MD-NONRES";
    private const string UnknownCountyArea = "MD-UNKNOWN";

    public string State => "MD";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public IReadOnlyList<UsTaxLine> Calculate(UsLocalTaxInput input)
    {
        UsEmployee us = input.Employee.Us ?? new UsEmployee();
        string home = UsTaxCodes.Normalize(input.Employee.Address.State);
        bool resident = home.Length == 0 || home == State;

        // The MW507 is the work state's form for someone working in Maryland and the home state's form for a resident working elsewhere.
        UsStateForm form = (UsTaxCodes.Normalize(input.Employee.Province) == State ? us.StateForm : us.HomeStateForm) ?? new UsStateForm();
        // MW507 lines 6 and 7 exempt some Pennsylvania residents from Maryland local tax.
        if (form.Exempt || (home == "PA" && (form.Toggle("line6") || form.Toggle("line7"))))
        {
            return [];
        }

        UsLocalAreaRates area;
        if (resident)
        {
            // A resident owes county tax even when another state's credit leaves no Maryland state tax, as the guide's Delaware table shows.
            area = input.HomeAreas.FirstOrDefault() ?? Find(input, UnknownCountyArea);
        }
        else if (input.Reciprocity && home == "PA")
        {
            // MW507 line 5 exempts a Pennsylvania resident from the state tax only; the county they work in still taxes them.
            area = input.WorkAreas.FirstOrDefault() ?? Find(input, UnknownCountyArea);
        }
        else if (input.StateWithholding > 0m)
        {
            area = Find(input, NonresidentArea);
        }
        else
        {
            // A nonresident with no Maryland state tax, such as a reciprocal state's resident or a military spouse, owes no local tax.
            return [];
        }

        bool county = area.Id != NonresidentArea;
        MdParameters parameters = Read(area);
        int periods = Math.Max(input.PayPeriodsPerYear, 1);
        // A certificate that is not on file counts as one exemption.
        decimal exemptions = form.Fields.ContainsKey(UsStateForm.AllowancesKey) ? form.Number(UsStateForm.AllowancesKey) : 1m;
        decimal allowance = PerPeriod(parameters.StandardDeduction, periods) + exemptions * PerPeriod(parameters.Exemption, periods);
        decimal taxable = Math.Max(0m, input.Wages - allowance);

        decimal tax = county ? RegularTax(area, parameters, form, taxable, periods) : taxable * area.ResidentRate;
        tax += input.SupplementalWages * area.ResidentRate;
        tax = Math.Round(tax, 2, MidpointRounding.AwayFromZero);
        if (tax <= 0m)
        {
            return [];
        }

        UsCollector? collector = input.Rates.Collectors.FirstOrDefault(c => string.Equals(c.Id, area.CollectorId, StringComparison.OrdinalIgnoreCase));
        return
        [
            new UsTaxLine
            {
                Code = UsTaxCodes.Local(area.Id),
                Name = county ? $"{area.Name} income tax" : area.Name,
                AgencyId = UsTaxCodes.LocalAgency(area.CollectorId),
                AgencyName = collector?.Name ?? area.CollectorId,
                Employee = tax,
                TaxableWages = input.Wages + input.SupplementalWages,
            },
        ];
    }

    private static UsLocalAreaRates Find(UsLocalTaxInput input, string id) =>
        input.Rates.Area(id)
        ?? throw new UsPayrollNotSupportedException($"The Maryland local tax area {id} is missing from the payroll tables.");

    // The guide lists the allowances for the common pay frequencies; any other count spreads the annual amount.
    private static decimal PerPeriod(Dictionary<string, decimal> table, int periods) =>
        table.TryGetValue(periods.ToString(System.Globalization.CultureInfo.InvariantCulture), out decimal amount)
            ? amount
            : table.GetValueOrDefault("1") / periods;

    private static decimal RegularTax(UsLocalAreaRates area, MdParameters parameters, UsStateForm form, decimal taxable, int periods)
    {
        bool joint = IsJoint(form.Choice(UsStateForm.FilingStatusKey, string.Empty));
        List<MdBracket>? brackets = joint ? parameters.JointBrackets : parameters.SingleBrackets;
        if (brackets is not { Count: > 0 })
        {
            return taxable * area.ResidentRate;
        }

        // A county with brackets taxes the year's taxable income, so the period is scaled up and the tax scaled back.
        decimal annual = taxable * periods;
        decimal tax = 0m;
        decimal lower = 0m;
        foreach (MdBracket bracket in brackets)
        {
            decimal top = bracket.UpTo ?? decimal.MaxValue;
            if (annual > lower)
            {
                tax += (Math.Min(annual, top) - lower) * bracket.Rate;
            }

            lower = top;
        }

        return tax / periods;
    }

    // Married filing jointly, head of household and qualifying surviving spouse use the joint brackets; single and married filing separately do not.
    private static bool IsJoint(string status)
    {
        string key = status.ToLowerInvariant();
        if (key.Length == 0 || key.Contains("separate", StringComparison.Ordinal) || key.Contains("single", StringComparison.Ordinal))
        {
            return false;
        }

        return key.Contains("married", StringComparison.Ordinal) || key.Contains("joint", StringComparison.Ordinal)
            || key.Contains("head", StringComparison.Ordinal) || key.Contains("hoh", StringComparison.Ordinal)
            || key.Contains("widow", StringComparison.Ordinal) || key.Contains("surviv", StringComparison.Ordinal);
    }

    private static MdParameters Read(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object
            ? JsonSerializer.Deserialize<MdParameters>(area.Parameters.GetRawText(), UsRateJson.Options) ?? new MdParameters()
            : new MdParameters();

    private sealed class MdParameters
    {
        [System.Text.Json.Serialization.JsonPropertyName("standardDeduction")]
        public Dictionary<string, decimal> StandardDeduction { get; set; } = [];

        [System.Text.Json.Serialization.JsonPropertyName("exemption")]
        public Dictionary<string, decimal> Exemption { get; set; } = [];

        [System.Text.Json.Serialization.JsonPropertyName("singleBrackets")]
        public List<MdBracket>? SingleBrackets { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("jointBrackets")]
        public List<MdBracket>? JointBrackets { get; set; }
    }

    private sealed class MdBracket
    {
        [System.Text.Json.Serialization.JsonPropertyName("upTo")]
        public decimal? UpTo { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
