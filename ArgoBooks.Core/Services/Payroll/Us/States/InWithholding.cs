using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Indiana income tax withholding (Departmental Notice #1): the flat state rate on wages less the WH-4's exemption amounts spread over the pay periods.</summary>
public sealed class InWithholding : IUsStateWithholding
{
    public string State => "IN";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("personalExemptions", "Personal exemptions", UsStateFormFieldKind.Count,
            Help: "WH-4 line 5, including extra exemptions for age 65 or older and blind"),
        new UsStateFormField("additionalDependents", "Additional dependent exemptions", UsStateFormFieldKind.Count,
            Help: "WH-4 line 6"),
        new UsStateFormField("firstTimeDependents", "First-time additional dependent exemptions", UsStateFormFieldKind.Count,
            Help: "WH-4 line 7"),
        new UsStateFormField("adoptedChildren", "Adopted child dependent exemptions", UsStateFormFieldKind.Count,
            Help: "WH-4 line 8"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        Formula formula = input.Rates.Formula<Formula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        // The guide's tables round each exemption kind's per-period amount to the cent before adding.
        decimal constant =
            Constant(input.Form.Number("personalExemptions"), formula.PersonalExemption, periods)
            + Constant(input.Form.Number("additionalDependents"), formula.DependentExemption, periods)
            + Constant(input.Form.Number("firstTimeDependents"), formula.FirstTimeDependentExemption, periods)
            + Constant(input.Form.Number("adoptedChildren"), formula.AdoptedChildExemption, periods);

        decimal regular = Math.Max(0m, input.Wages - constant) * formula.Rate;

        // A bonus or other non-periodic payment is taxed without exemptions.
        decimal supplemental = Math.Max(0m, input.SupplementalWages) * formula.Rate;

        return Round(regular) + Round(supplemental);
    }

    private static decimal Constant(decimal count, decimal amount, int periods) =>
        Round(Math.Max(0m, Math.Truncate(count)) * amount / periods);

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private sealed class Formula
    {
        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }

        [JsonPropertyName("personalExemption")]
        public decimal PersonalExemption { get; set; }

        [JsonPropertyName("dependentExemption")]
        public decimal DependentExemption { get; set; }

        [JsonPropertyName("firstTimeDependentExemption")]
        public decimal FirstTimeDependentExemption { get; set; }

        [JsonPropertyName("adoptedChildExemption")]
        public decimal AdoptedChildExemption { get; set; }
    }
}
