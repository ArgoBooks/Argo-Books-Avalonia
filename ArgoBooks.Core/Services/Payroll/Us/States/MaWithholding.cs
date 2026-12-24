using System.Text.Json.Serialization;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.States;

/// <summary>Massachusetts income tax withholding: Circular M's percentage method and its supplemental wage rule.</summary>
public sealed class MaWithholding : IUsStateWithholding
{
    public string State => "MA";

    public bool IsImplemented => true;

    public IReadOnlyList<UsStateFormField> FormFields { get; } =
    [
        new UsStateFormField("exemptions", "Total withholding exemptions", UsStateFormFieldKind.Count,
            Help: "M-4 line 4: 1 personal (2 if 65 or over), 4 for a spouse (5 if 65 or over), and one for each dependent. Leave at 0 if no certificate was filed."),
        new UsStateFormField("headOfHousehold", "Head of household", UsStateFormFieldKind.Toggle, Help: "M-4 box A."),
        new UsStateFormField("blind", "Employee is blind", UsStateFormFieldKind.Toggle, Help: "M-4 box B."),
        new UsStateFormField("spouseBlind", "Spouse is blind and not subject to withholding", UsStateFormFieldKind.Toggle, Help: "M-4 box C."),
        new UsStateFormField("student", "Full-time student with yearly income under $8,000", UsStateFormFieldKind.Toggle,
            Help: "M-4 box D. No Massachusetts tax is withheld."),
        new UsStateFormField("msrra", "Military spouse exempt (Form M-4-MS on file)", UsStateFormFieldKind.Toggle,
            Help: "No Massachusetts tax is withheld."),
    ];

    public decimal Withhold(UsStateWithholdingInput input)
    {
        MaFormula formula = input.Rates.Formula<MaFormula>();
        UsStateForm form = input.Form;
        if (form.Toggle("student") || form.Toggle("msrra"))
        {
            return 0m;
        }

        int periods = Math.Max(1, input.PayPeriodsPerYear);
        int exemptions = (int)Math.Max(0m, Math.Floor(form.Number("exemptions")));
        MaPeriod? row = formula.Periods.FirstOrDefault(p => p.PeriodsPerYear == periods);
        MaPeriod annual = formula.Periods.First(p => p.PeriodsPerYear == 1);

        decimal tax = 0m;
        decimal wages = Math.Max(0m, input.Wages);
        decimal minimum = row?.NoWithholdingBelow ?? annual.NoWithholdingBelow / periods;
        if (wages > 0m && !(exemptions > 0 && wages < minimum))
        {
            // Circular M deducts the Social Security and Medicare withheld until the year's total reaches its 2,000 limit.
            decimal ficaLeft = Math.Max(0m, formula.FicaDeductionAnnualMax - Math.Max(0m, input.YearToDateSocialSecurityAndMedicare));
            decimal fica = Math.Min(Math.Max(0m, input.SocialSecurityAndMedicare), ficaLeft);
            decimal exemption = exemptions == 0 ? 0m
                : row != null ? row.PerExemption * exemptions + row.ExemptionBase
                : (annual.PerExemption * exemptions + annual.ExemptionBase) / periods;
            decimal annualTaxable = Math.Max(0m, wages - fica - exemption) * periods;
            tax = AnnualTax(formula, annualTaxable) / periods;

            decimal hoh = form.Toggle("headOfHousehold") ? row?.HeadOfHousehold ?? annual.HeadOfHousehold / periods : 0m;
            int blindPeople = (form.Toggle("blind") ? 1 : 0) + (form.Toggle("spouseBlind") ? 1 : 0);
            decimal blind = blindPeople * (row?.Blind ?? annual.Blind / periods);
            tax = Math.Max(0m, tax - hoh - blind);
        }

        decimal bonus = Math.Max(0m, input.SupplementalWages);
        if (bonus > 0m)
        {
            // A bonus on its own check is measured against the period's earlier regular wages, which carry the year's full FICA deduction.
            decimal regularWages = wages > 0m ? wages : Math.Max(0m, input.EarlierRegularWages);
            decimal annualFica = wages > 0m
                ? Math.Min(Math.Max(0m, input.SocialSecurityAndMedicare) * periods, formula.FicaDeductionAnnualMax)
                : formula.FicaDeductionAnnualMax;
            tax += BonusTax(formula, bonus, regularWages, annualFica, exemptions, periods, input.YearToDateSupplemental, annual);
        }

        return Math.Round(tax, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal AnnualTax(MaFormula formula, decimal annualTaxable) =>
        Math.Min(annualTaxable, formula.SurtaxThreshold) * formula.Rate
        + Math.Max(0m, annualTaxable - formula.SurtaxThreshold) * formula.SurtaxRate;

    // Circular M section G: the bonus plus the annualized regular wages and earlier bonuses decides how much of it falls over the surtax threshold.
    private static decimal BonusTax(MaFormula formula, decimal bonus, decimal wages, decimal annualFica, int exemptions, int periods, decimal earlierBonuses, MaPeriod annual)
    {
        decimal annualWages = wages * periods;
        decimal annualExemption = exemptions == 0 ? 0m : annual.PerExemption * exemptions + annual.ExemptionBase;
        decimal total = bonus + Math.Max(0m, annualWages - annualFica - annualExemption) + earlierBonuses;
        if (total <= formula.SurtaxThreshold)
        {
            return bonus * formula.Rate;
        }

        decimal excess = total - formula.SurtaxThreshold;
        return Math.Min(bonus * formula.SurtaxRate, excess * formula.SurtaxRate + (bonus - excess) * formula.Rate);
    }
}

/// <summary>Massachusetts' figures from the state file's withholding section.</summary>
public sealed class MaFormula
{
    [JsonPropertyName("rate")]
    public decimal Rate { get; set; }

    [JsonPropertyName("surtaxRate")]
    public decimal SurtaxRate { get; set; }

    [JsonPropertyName("surtaxThreshold")]
    public decimal SurtaxThreshold { get; set; }

    [JsonPropertyName("ficaDeductionAnnualMax")]
    public decimal FicaDeductionAnnualMax { get; set; }

    [JsonPropertyName("periods")]
    public List<MaPeriod> Periods { get; set; } = [];
}

/// <summary>Circular M's exemption factors and reductions for one payroll period; the row with one period a year serves any other frequency.</summary>
public sealed class MaPeriod
{
    [JsonPropertyName("periodsPerYear")]
    public int PeriodsPerYear { get; set; }

    [JsonPropertyName("perExemption")]
    public decimal PerExemption { get; set; }

    [JsonPropertyName("exemptionBase")]
    public decimal ExemptionBase { get; set; }

    [JsonPropertyName("headOfHousehold")]
    public decimal HeadOfHousehold { get; set; }

    [JsonPropertyName("blind")]
    public decimal Blind { get; set; }

    [JsonPropertyName("noWithholdingBelow")]
    public decimal NoWithholdingBelow { get; set; }
}
