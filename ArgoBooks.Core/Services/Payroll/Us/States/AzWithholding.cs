using System.Globalization;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Arizona income tax withholding: the percentage of gross taxable wages the employee elects on Form A-4.</summary>
public sealed class AzWithholding : IUsStateWithholding
{
    private const string PercentageKey = "percentage";
    private const string WecKey = "wec";

    public string State => "AZ";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(PercentageKey, "Withholding percentage", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption("", "No Form A-4 (2.0%)"),
            new UsStateFormOption("0.5", "0.5%"),
            new UsStateFormOption("1.0", "1.0%"),
            new UsStateFormOption("1.5", "1.5%"),
            new UsStateFormOption("2.0", "2.0%"),
            new UsStateFormOption("2.5", "2.5%"),
            new UsStateFormOption("3.0", "3.0%"),
            new UsStateFormOption("3.5", "3.5%"),
        ], Help: "Box 1 of Form A-4. Without a form Arizona withholds 2.0%. The extra amount goes in additional withholding, and a zero election in the exempt box."),
        new UsStateFormField(WecKey, "Withholding Exemption Certificate (Form WEC) filed", UsStateFormFieldKind.Toggle,
            Help: "For an employee who lives in California, Indiana, Oregon or Virginia and works in Arizona."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        AzFormula formula = input.Rates.Formula<AzFormula>();

        if (!input.IsResident && input.Form.Toggle(WecKey)
            && formula.ExemptNonresidentStates.Contains(input.HomeState, StringComparer.OrdinalIgnoreCase))
        {
            return 0m;
        }

        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return 0m;
        }

        string chosen = input.Form.Choice(PercentageKey, string.Empty);
        decimal percentage = decimal.TryParse(chosen, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal parsed)
            && formula.Percentages.Contains(parsed)
                ? parsed
                : formula.DefaultPercentage;

        return Math.Round(wages * percentage / 100m, 2, MidpointRounding.AwayFromZero);
    }

    private sealed class AzFormula
    {
        [JsonPropertyName("defaultPercentage")]
        public decimal DefaultPercentage { get; set; }

        [JsonPropertyName("percentages")]
        public List<decimal> Percentages { get; set; } = [];

        [JsonPropertyName("exemptNonresidentStates")]
        public List<string> ExemptNonresidentStates { get; set; } = [];
    }
}
