using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Ohio income tax withholding by the Department of Taxation's Optional Computer Formula.</summary>
public sealed class OhWithholding : IUsStateWithholding
{
    private static readonly string[] WaiverKeys =
    [
        "militaryResidentOutsideOhio", "militaryNonresident", "militarySpouse", "statutoryExempt",
    ];

    public string State => "OH";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("yourExemption", "Personal exemption for yourself", UsStateFormFieldKind.Count,
            Help: "IT 4 line 1: enter 0 if you are a dependent on another person's Ohio return, otherwise 1."),
        new UsStateFormField("spouseExemption", "Personal exemption for your spouse", UsStateFormFieldKind.Count,
            Help: "IT 4 line 2: enter 0 if single or your spouse files a separate Ohio return, otherwise 1."),
        new UsStateFormField("dependents", "Exemptions for dependents", UsStateFormFieldKind.Count,
            Help: "IT 4 line 3: the number of dependents."),
        new UsStateFormField("reciprocityResident", "Full-year resident of Indiana, Kentucky, Michigan, Pennsylvania or West Virginia", UsStateFormFieldKind.Toggle,
            Help: "IT 4 section III: no Ohio income tax is withheld."),
        new UsStateFormField("militaryResidentOutsideOhio", "Ohio resident military servicemember stationed outside Ohio", UsStateFormFieldKind.Toggle,
            Help: "IT 4 section III: on active duty military orders."),
        new UsStateFormField("militaryNonresident", "Nonresident military servicemember stationed in Ohio", UsStateFormFieldKind.Toggle,
            Help: "IT 4 section III: stationed in Ohio due to military orders."),
        new UsStateFormField("militarySpouse", "Nonresident civilian spouse of a military servicemember", UsStateFormFieldKind.Toggle,
            Help: "IT 4 section III: present in Ohio solely due to the spouse's military orders."),
        new UsStateFormField("statutoryExempt", "Exempt under Ohio Revised Code 5747.06(A)(1) through (6)", UsStateFormFieldKind.Toggle,
            Help: "IT 4 section III: for example agricultural labor or domestic service in a private home."),
    ];

    public bool ClaimsReciprocity(UsStateForm form) => form.Toggle("reciprocityResident");

    public decimal Withhold(UsStateWithholdingInput input)
    {
        if (WaiverKeys.Any(input.Form.Toggle))
        {
            return 0m;
        }

        var formula = input.Rates.Formula<OhFormula>();
        int periods = Math.Max(1, input.PayPeriodsPerYear);
        decimal exemptions = Math.Max(0m, input.Form.Number("yourExemption"))
            + Math.Max(0m, input.Form.Number("spouseExemption"))
            + Math.Max(0m, input.Form.Number("dependents"));

        decimal taxableWage = (input.Wages + input.SupplementalWages) * periods - formula.ExemptionAmount * exemptions;
        if (taxableWage <= 0m)
        {
            return 0m;
        }

        OhBracket bracket = formula.Brackets.Where(b => taxableWage > b.Over).OrderBy(b => b.Over).Last();
        decimal yearly = bracket.Base + (taxableWage - bracket.Over) * bracket.Rate;
        return Math.Round(yearly / periods, 2, MidpointRounding.AwayFromZero);
    }

    private sealed class OhFormula
    {
        [JsonPropertyName("exemptionAmount")]
        public decimal ExemptionAmount { get; set; }

        [JsonPropertyName("brackets")]
        public List<OhBracket> Brackets { get; set; } = [];
    }

    private sealed class OhBracket
    {
        [JsonPropertyName("over")]
        public decimal Over { get; set; }

        [JsonPropertyName("base")]
        public decimal Base { get; set; }

        [JsonPropertyName("rate")]
        public decimal Rate { get; set; }
    }
}
