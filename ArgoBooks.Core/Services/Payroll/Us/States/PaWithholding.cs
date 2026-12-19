using System.Text.Json.Serialization;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Pennsylvania's one flat withholding rate, as the state file holds it.</summary>
public sealed class PaFormula
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

/// <summary>Pennsylvania income tax withholding (REV-415): the period's compensation, supplemental pay included, times the flat rate.</summary>
public sealed class PaWithholding : IUsStateWithholding
{
    public string State => "PA";

    public bool IsImplemented => true;

    // Pennsylvania has no withholding certificate; the nonwithholding application (REV-419) is the engine's exempt box.
    public IReadOnlyList<UsStateFormField> FormFields { get; } = [];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return 0m;
        }

        return Math.Round(wages * input.Rates.Formula<PaFormula>().Rate, 2, MidpointRounding.AwayFromZero);
    }
}
