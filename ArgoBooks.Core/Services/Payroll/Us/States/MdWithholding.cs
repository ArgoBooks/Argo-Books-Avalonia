using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Maryland income tax withholding: the Comptroller's percentage method, state part only (the county tax is the local class's).</summary>
public sealed class MdWithholding : IUsStateWithholding
{
    public string State => "MD";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Withholding rate", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("single", "Single"),
            new UsStateFormOption("married", "Married (surviving spouse or unmarried Head of Household) rate"),
            new UsStateFormOption("married-single-rate", "Married, but withhold at Single rate"),
        ]),
        new UsStateFormField(UsStateForm.AllowancesKey, "Total number of exemptions you are claiming", UsStateFormFieldKind.Count,
            Help: "Line 1. When no certificate is on file, one exemption counts."),
        new UsStateFormField("line4", "Exempt: lives in DC, Virginia or West Virginia", UsStateFormFieldKind.Toggle,
            Help: "Line 4. Residents of those states who keep no place of abode in Maryland for 183 days or more."),
        new UsStateFormField("line5", "Exempt from state tax: lives in Pennsylvania", UsStateFormFieldKind.Toggle,
            Help: "Line 5. Pennsylvania residents who keep no place of abode in Maryland for 183 days or more."),
        new UsStateFormField("line6", "Exempt from county tax: lives in York or Adams County, Pennsylvania", UsStateFormFieldKind.Toggle,
            Help: "Line 6. Exempts a Pennsylvania resident of York or Adams County from Maryland local tax."),
        new UsStateFormField("line7", "Exempt from county tax: lives in a Pennsylvania locality that does not tax Maryland residents", UsStateFormFieldKind.Toggle,
            Help: "Line 7. Exempts a resident of a Pennsylvania locality with no earnings or income tax on Maryland residents from Maryland local tax."),
        new UsStateFormField("line8", "Exempt: military spouse", UsStateFormFieldKind.Toggle,
            Help: "Line 8. Servicemembers Civil Relief Act, as amended by the Military Spouses Residency Relief Act."),
    ];

    public bool ClaimsReciprocity(UsStateForm form) => form.Toggle("line4") || form.Toggle("line5");

    public decimal Withhold(UsStateWithholdingInput input)
    {
        UsStateForm form = input.Form;
        if (!input.IsResident && form.Toggle("line8"))
        {
            return 0m;
        }

        MdFormula formula = input.Rates.Formula<MdFormula>();
        decimal tax = Regular(formula, input.Wages, input.PayPeriodsPerYear, form);
        tax += input.SupplementalWages * formula.SupplementalRate;
        return Math.Round(tax, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal Regular(MdFormula formula, decimal wages, int periods, UsStateForm form)
    {
        MdPeriod period = formula.Periods.FirstOrDefault(p => p.PeriodsPerYear == periods) ?? formula.PeriodFor(periods);
        if (wages < period.MinimumWages)
        {
            return 0m;
        }

        decimal exemptions = form.Fields.TryGetValue(UsStateForm.AllowancesKey, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? form.Number(UsStateForm.AllowancesKey)
            : formula.DefaultExemptions;
        decimal taxable = wages - period.StandardDeduction - exemptions * period.Exemption;
        if (taxable <= 0m)
        {
            return 0m;
        }

        // Only "married" is the joint rate; "married, but withhold at Single rate" and everything else use the single brackets.
        List<MdBracket> brackets = form.Choice(UsStateForm.FilingStatusKey, "single") == "married" ? formula.Married : formula.Single;
        decimal tax = 0m;
        for (int i = 0; i < brackets.Count; i++)
        {
            decimal from = brackets[i].Over / period.Divisor;
            if (taxable <= from)
            {
                break;
            }

            decimal to = i + 1 < brackets.Count ? brackets[i + 1].Over / period.Divisor : decimal.MaxValue;
            tax += (Math.Min(taxable, to) - from) * brackets[i].Rate;
        }

        return tax;
    }
}

internal sealed class MdFormula
{
    [JsonPropertyName("supplementalRate")]
    public decimal SupplementalRate { get; set; }

    [JsonPropertyName("defaultExemptions")]
    public decimal DefaultExemptions { get; set; }

    [JsonPropertyName("annual")]
    public MdPeriod Annual { get; set; } = new();

    [JsonPropertyName("single")]
    public List<MdBracket> Single { get; set; } = [];

    [JsonPropertyName("married")]
    public List<MdBracket> Married { get; set; } = [];

    [JsonPropertyName("periods")]
    public List<MdPeriod> Periods { get; set; } = [];

    /// <summary>A pay frequency the guide has no row for: the annual figures spread over the periods.</summary>
    public MdPeriod PeriodFor(int periods) => new()
    {
        PeriodsPerYear = periods,
        Divisor = periods,
        Exemption = Annual.Exemption / periods,
        StandardDeduction = Annual.StandardDeduction / periods,
        MinimumWages = Annual.MinimumWages / periods,
    };
}

internal sealed class MdPeriod
{
    [JsonPropertyName("periodsPerYear")]
    public int PeriodsPerYear { get; set; }

    // The guide's daily tables divide the annual brackets by 364, though its allowances use 365 days.
    [JsonPropertyName("divisor")]
    public decimal Divisor { get; set; } = 1m;

    [JsonPropertyName("exemption")]
    public decimal Exemption { get; set; }

    [JsonPropertyName("standardDeduction")]
    public decimal StandardDeduction { get; set; }

    [JsonPropertyName("minimumWages")]
    public decimal MinimumWages { get; set; }
}

internal sealed class MdBracket
{
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}
