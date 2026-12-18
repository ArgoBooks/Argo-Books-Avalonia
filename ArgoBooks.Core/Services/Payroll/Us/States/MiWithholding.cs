using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Michigan income tax withholding: Form 446's direct percentage method.</summary>
public sealed class MiWithholding : IUsStateWithholding
{
    public string State => "MI";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("exemptions", "Personal and dependent exemptions", UsStateFormFieldKind.Count,
            Help: "MI-W4 line 6. Leave at 0 if no certificate was filed."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        MiFormula formula = input.Rates.Formula<MiFormula>();

        // Residents of the reciprocal states are not taxed on Michigan work; their own state withholds.
        if (!input.IsResident && formula.ReciprocalHomeStates.Contains(input.HomeState, StringComparer.OrdinalIgnoreCase))
        {
            return 0m;
        }

        decimal exemption = formula.PersonalExemption * Math.Max(0m, Math.Floor(input.Form.Number("exemptions"))) / Math.Max(1, input.PayPeriodsPerYear);
        decimal regular = Math.Max(0m, input.Wages - exemption) * formula.Rate;

        // A bonus is taxed flat, with no exemption allowance.
        decimal bonus = Math.Max(0m, input.SupplementalWages) * formula.SupplementalRate;
        return Math.Round(regular + bonus, 2, MidpointRounding.AwayFromZero);
    }
}

/// <summary>Michigan's figures from the state file's withholding section.</summary>
public sealed class MiFormula
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("personalExemption")]
    public decimal PersonalExemption { get; set; }

    [JsonPropertyName("supplementalRate")]
    public decimal SupplementalRate { get; set; }

    [JsonPropertyName("reciprocalHomeStates")]
    public List<string> ReciprocalHomeStates { get; set; } = [];
}
