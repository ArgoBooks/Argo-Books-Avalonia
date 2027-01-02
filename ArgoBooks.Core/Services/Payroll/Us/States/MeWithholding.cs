using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Maine income tax withholding by the percentage method in Maine Revenue Services' withholding tables, worked out from Form W-4ME.</summary>
public sealed class MeWithholding : IUsStateWithholding
{
    private const string Single = "single";
    private const string Married = "married";
    private const string MarriedHigherSingle = "marriedHigherSingle";

    public string State => "ME";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField(UsStateForm.FilingStatusKey, "Filing status", UsStateFormFieldKind.Choice,
        [
            new UsStateFormOption(Single, "Single or Head of Household"),
            new UsStateFormOption(Married, "Married"),
            new UsStateFormOption(MarriedHigherSingle, "Married, but withholding at higher single rate"),
        ], Help: "Form W-4ME, line 3"),
        new UsStateFormField(UsStateForm.AllowancesKey, "Allowances", UsStateFormFieldKind.Count,
            Help: "Form W-4ME, line 4"),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        MeFormula formula = input.Rates.Formula<MeFormula>();
        decimal wages = input.Wages + input.SupplementalWages;
        if (wages <= 0m)
        {
            return 0m;
        }

        // A bonus paid on its own is withheld at a flat rate; one paid with regular wages is part of the one payment.
        if (input.Wages <= 0m)
        {
            return Round(input.SupplementalWages * formula.SupplementalRate);
        }

        bool married = input.Form.Choice(UsStateForm.FilingStatusKey, Single) == Married;
        int allowances = Math.Max(0, (int)input.Form.Number(UsStateForm.AllowancesKey));
        int periods = Math.Max(1, input.PayPeriodsPerYear);

        decimal annualWages = wages * periods;
        decimal deduction = StandardDeduction(married ? formula.StandardDeduction.Married : formula.StandardDeduction.Single,
            married ? formula.PhaseOut.Married : formula.PhaseOut.Single, annualWages);
        decimal income = annualWages - allowances * formula.Allowance - deduction;
        if (income <= 0m)
        {
            return 0m;
        }

        decimal annualTax = Schedule(married ? formula.Married : formula.Single, income);
        decimal surchargeOver = married ? formula.Surcharge.MarriedOver : formula.Surcharge.SingleOver;
        annualTax += Math.Max(0m, income - surchargeOver) * formula.Surcharge.Rate;

        return Round(annualTax / periods, 0);
    }

    private static decimal StandardDeduction(decimal full, MePhaseOutRange range, decimal annualWages)
    {
        if (annualWages <= range.Start)
        {
            return full;
        }

        if (annualWages >= range.End)
        {
            return 0m;
        }

        return Round(full * (range.End - annualWages) / (range.End - range.Start), 4);
    }

    private static decimal Schedule(List<MeBracket> brackets, decimal income)
    {
        MeBracket bracket = brackets.Where(b => income >= b.Over).MaxBy(b => b.Over)!;
        return bracket.TaxBase + (income - bracket.Over) * bracket.Rate;
    }

    private static decimal Round(decimal value, int decimals = 2) => Math.Round(value, decimals, MidpointRounding.AwayFromZero);
}

/// <summary>The withholding data in Maine's state file.</summary>
public sealed class MeFormula
{
    [JsonPropertyName("allowance")]
    public decimal Allowance { get; set; }

    [JsonPropertyName("standardDeduction")]
    public MeByStatus StandardDeduction { get; set; } = new();

    [JsonPropertyName("phaseOut")]
    public MePhaseOut PhaseOut { get; set; } = new();

    [JsonPropertyName("single")]
    public List<MeBracket> Single { get; set; } = [];

    [JsonPropertyName("married")]
    public List<MeBracket> Married { get; set; } = [];

    [JsonPropertyName("surcharge")]
    public MeSurcharge Surcharge { get; set; } = new();

    [JsonPropertyName("supplementalRate")]
    public decimal SupplementalRate { get; set; }
}

public sealed class MeByStatus
{
    [JsonPropertyName("single")]
    public decimal Single { get; set; }

    [JsonPropertyName("married")]
    public decimal Married { get; set; }
}

public sealed class MePhaseOut
{
    [JsonPropertyName("single")]
    public MePhaseOutRange Single { get; set; } = new();

    [JsonPropertyName("married")]
    public MePhaseOutRange Married { get; set; } = new();
}

public sealed class MePhaseOutRange
{
    [JsonPropertyName("start")]
    public decimal Start { get; set; }

    [JsonPropertyName("end")]
    public decimal End { get; set; }
}

public sealed class MeBracket
{
    [JsonPropertyName("over")]
    public decimal Over { get; set; }

    [JsonPropertyName("taxBase")]
    public decimal TaxBase { get; set; }

    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }
}

public sealed class MeSurcharge
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("singleOver")]
    public decimal SingleOver { get; set; }

    [JsonPropertyName("marriedOver")]
    public decimal MarriedOver { get; set; }
}
