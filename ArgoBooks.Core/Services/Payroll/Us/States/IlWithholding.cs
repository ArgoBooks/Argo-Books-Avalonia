using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>The figures in the state file's withholding section: the flat rate and the dollar value of each allowance on Form IL-W-4.</summary>
public sealed record IlFormula(
    [property: JsonPropertyName("rate")] decimal Rate,
    [property: JsonPropertyName("allowance")] decimal Allowance,
    [property: JsonPropertyName("additionalAllowance")] decimal AdditionalAllowance);

/// <summary>Illinois income tax withholding by the IL-700-T automated payroll method.</summary>
public sealed class IlWithholding : IUsStateWithholding
{
    public const string AdditionalAllowancesKey = "additionalAllowances";

    public string State => "IL";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.AllowancesKey, "Basic allowances", UsStateFormFieldKind.Count,
            Help: "Line 1 of Form IL-W-4"),
        new UsStateFormField(AdditionalAllowancesKey, "Additional allowances", UsStateFormFieldKind.Count,
            Help: "Line 2 of Form IL-W-4"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        IlFormula formula = input.Rates.Formula<IlFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        decimal basic = Math.Max(0m, input.Form.Number(UsStateForm.AllowancesKey));
        decimal additional = Math.Max(0m, input.Form.Number(AdditionalAllowancesKey));

        // Bonuses have no rate of their own in the guide, so they join the regular wages under one exemption.
        decimal exemption = (basic * formula.Allowance + additional * formula.AdditionalAllowance) / periods;
        decimal taxable = Math.Max(0m, input.Wages + input.SupplementalWages - exemption);

        return Math.Round(taxable * formula.Rate, 2, MidpointRounding.AwayFromZero);
    }
}
