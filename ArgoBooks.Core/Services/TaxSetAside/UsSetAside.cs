using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.TaxSetAside;

/// <summary>Federal income tax, self-employment tax, and state and local income tax on a US sole proprietor's profit, for a single filer.</summary>
public static class UsSetAside
{
    private static readonly HashSet<string> NetProfitFamilies = ["pa-eit", "pa-philadelphia", "oh-municipal", "mo-earnings", "wilmington"];
    private static readonly HashSet<string> TaxableIncomeFamilies = ["in-county", "md-county", "nyc-resident"];
    private const string MichiganCity = "mi-city";
    private const string Yonkers = "yonkers";

    /// <summary>The tax on the profit for the edition's year, or null when the edition lacks the return figures it needs.</summary>
    public static SetAsideBreakdown? Calculate(decimal profit, string state, string? postalCode, UsPayrollRateTable edition, DateTime today)
    {
        UsFederalRates federal = edition.Federal;
        if (federal.Individual is not { } individual
            || !federal.Withholding.Form2020.Standard.TryGetValue(UsFilingStatus.SingleOrMarriedSeparately, out var table)
            || edition.StateFor(state, today) is not { } stateRates)
        {
            return null;
        }

        UsStateIncomeTax? stateTax = stateRates.IncomeTax;
        if (stateRates.HasIncomeTax && stateTax == null)
        {
            return null;
        }

        decimal p = Math.Max(0m, profit);
        Federal f = FederalFor(p, federal, individual, table);

        StateFigures s = stateTax == null ? new StateFigures(0m, 0m) : StateFor(stateTax, p, f, individual.StandardDeductionSingle);
        decimal local = LocalFor(edition, state, postalCode, p, f, s);

        List<SetAsideLine> lines =
        [
            new(SetAsideLabels.FederalIncomeTax, SetAsideForTaxes.Round(f.IncomeTax)),
            new(SetAsideLabels.StateIncomeTax, SetAsideForTaxes.Round(s.Tax)),
        ];
        if (local > 0m)
        {
            lines.Add(new SetAsideLine(SetAsideLabels.LocalIncomeTax, SetAsideForTaxes.Round(local)));
        }

        lines.Add(new SetAsideLine(SetAsideLabels.SelfEmploymentTax, SetAsideForTaxes.Round(f.SelfEmploymentTax)));
        return new SetAsideBreakdown(individual.Year, "USD", profit, lines);
    }

    /// <summary>The federal figures a state's return starts from, and the federal tax itself.</summary>
    internal sealed record Federal(decimal Agi, decimal TaxableBeforeQbi, decimal Taxable, decimal IncomeTax, decimal SelfEmploymentTax);

    internal static Federal FederalFor(decimal profit, UsFederalRates federal, UsIndividualRates individual, List<UsWithholdingBracket> table)
    {
        decimal ssRate = federal.SocialSecurity.Rate;
        decimal medicareRate = federal.Medicare.Rate;

        // Net earnings from self-employment are the profit less the employer's share of Social Security and Medicare, 92.35% of it.
        decimal earnings = profit * (1m - ssRate - medicareRate);
        decimal socialSecurity = 0m, medicare = 0m, additional = 0m;
        if (earnings >= individual.SelfEmploymentMinimum)
        {
            socialSecurity = 2 * ssRate * Math.Min(earnings, federal.SocialSecurity.WageBase);
            medicare = 2 * medicareRate * earnings;
            additional = federal.Medicare.AdditionalRate * Math.Max(0m, earnings - federal.Medicare.AdditionalThreshold);
        }

        decimal halfSeTax = (socialSecurity + medicare) / 2;
        decimal agi = Math.Max(0m, profit - halfSeTax);
        decimal beforeQbi = Math.Max(0m, agi - individual.StandardDeductionSingle);
        decimal taxable = beforeQbi - Qbi(Math.Max(0m, profit - halfSeTax), beforeQbi, individual);

        return new Federal(agi, beforeQbi, taxable, IncomeTax(taxable, table), socialSecurity + medicare + additional);
    }

    /// <summary>The qualified business income deduction; above the threshold the business counts as a service business paying no wages, the smallest deduction the phase-in allows, so the card never sets aside too little.</summary>
    private static decimal Qbi(decimal qualifiedIncome, decimal taxableBeforeQbi, UsIndividualRates individual)
    {
        decimal deduction = individual.QbiRate * qualifiedIncome;
        if (taxableBeforeQbi > individual.QbiThresholdSingle && individual.QbiPhaseInRangeSingle > 0)
        {
            decimal share = Math.Min(1m, (taxableBeforeQbi - individual.QbiThresholdSingle) / individual.QbiPhaseInRangeSingle);
            deduction *= (1m - share) * (1m - share);
        }

        return Math.Max(0m, Math.Min(deduction, individual.QbiRate * taxableBeforeQbi));
    }

    /// <summary>Form 1040's tax on taxable income, read from Publication 15-T's single table, whose rows are the 1040 rate schedule moved up by its zero-rate first band.</summary>
    private static decimal IncomeTax(decimal taxable, List<UsWithholdingBracket> table)
    {
        if (taxable <= 0m || table.Count == 0)
        {
            return 0m;
        }

        decimal shift = table.Where(r => r.Rate > 0m).Select(r => r.Over).DefaultIfEmpty(0m).Min();
        decimal wages = taxable + shift;
        UsWithholdingBracket row = table.Where(r => r.Over <= wages).OrderBy(r => r.Over).Last();
        return row.TaxBase + row.Rate * (wages - row.Over);
    }

    internal sealed record StateFigures(decimal Taxable, decimal Tax);

    internal static StateFigures StateFor(UsStateIncomeTax tax, decimal profit, Federal f, decimal federalStandardDeduction)
    {
        decimal agi = f.Agi;
        decimal income = tax.Base switch
        {
            UsStateIncomeTax.FederalTaxableIncomeBase => f.Taxable,
            UsStateIncomeTax.FederalTaxableIncomeBeforeQbiBase => f.TaxableBeforeQbi,
            UsStateIncomeTax.NetProfitBase => profit,
            _ => agi
        };

        income -= Math.Min(Math.Max(0m, income), tax.BusinessIncomeDeduction);
        income -= Phased(tax.StandardDeductionFor(federalStandardDeduction), tax.StandardDeductionPhaseout, agi);
        income -= Phased(tax.PersonalExemption, tax.PersonalExemptionPhaseout, agi);
        if (tax.FederalTaxDeduction is { } federalDeduction)
        {
            income -= FederalTaxDeduction(federalDeduction, f.IncomeTax, agi);
        }

        decimal taxable = Math.Max(0m, income);
        decimal bracketTax = Brackets(tax.Brackets, taxable);
        decimal owed = Recaptured(tax.Recapture, bracketTax, taxable, agi);

        if (tax.PersonalCreditRate is { Count: > 0 } creditRates)
        {
            owed -= RateFor(creditRates.Select(r => (r.Over, r.Rate)), agi) * bracketTax;
        }

        owed -= Phased(tax.PersonalCredit, tax.PersonalCreditPhaseout, agi);
        owed = Math.Max(0m, owed);
        if (agi <= tax.ZeroTaxIfIncomeAtMost)
        {
            owed = 0m;
        }

        return new StateFigures(taxable, owed);
    }

    private static decimal Phased(decimal amount, UsPhaseout? phaseout, decimal agi) =>
        phaseout == null ? amount : phaseout.Apply(amount, agi);

    private static decimal FederalTaxDeduction(UsFederalTaxDeduction deduction, decimal federalTax, decimal agi)
    {
        decimal share = deduction.PercentOfTaxByAgi is { Count: > 0 } rows
            ? RateFor(rows.Select(r => (r.AgiOver, r.Rate)), agi)
            : 1m;
        decimal amount = federalTax * share;
        if (deduction.Cap is { } cap)
        {
            amount = Math.Min(amount, Phased(cap, deduction.Phaseout, agi));
        }

        return Math.Max(0m, amount);
    }

    /// <summary>The rate of the last row whose amount is below the income, or zero when none is.</summary>
    private static decimal RateFor(IEnumerable<(decimal Over, decimal Rate)> rows, decimal income) =>
        rows.Where(r => income > r.Over).OrderBy(r => r.Over).Select(r => r.Rate).LastOrDefault();

    internal static decimal Brackets(List<UsRateOver> brackets, decimal taxable)
    {
        decimal tax = 0m;
        var ordered = brackets.OrderBy(b => b.Over).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            decimal top = i + 1 < ordered.Count ? ordered[i + 1].Over : decimal.MaxValue;
            if (taxable > ordered[i].Over)
            {
                tax += (Math.Min(taxable, top) - ordered[i].Over) * ordered[i].Rate;
            }
        }

        return tax;
    }

    private static decimal Recaptured(List<UsRecapture>? rows, decimal tax, decimal taxable, decimal agi)
    {
        UsRecapture? row = rows?.FirstOrDefault(r => agi > r.AgiOver
                                                     && (r.TaxableIncomeOver == null || taxable > r.TaxableIncomeOver)
                                                     && (r.TaxableIncomeAtMost == null || taxable <= r.TaxableIncomeAtMost));
        if (row == null || row.PhaseInWidth <= 0m)
        {
            return tax;
        }

        decimal share = Math.Min(1m, (agi - row.AgiOver) / row.PhaseInWidth);
        if (row.FlatRate is { } flat)
        {
            return tax + (flat * taxable - tax) * share;
        }

        return tax + (row.RecaptureBase ?? 0m) + (row.IncrementalBenefit ?? 0m) * share;
    }

    /// <summary>A resident's local income tax, only where the company's ZIP code lies mostly in one area whose tax reaches business profit, so taxes on wages alone never count.</summary>
    private static decimal LocalFor(UsPayrollRateTable edition, string state, string? postalCode, decimal profit, Federal f, StateFigures s)
    {
        string zip = new string((postalCode ?? string.Empty).Where(char.IsDigit).Take(5).ToArray());
        if (zip.Length != 5 || !edition.ZipMajority.TryGetValue(zip, out var ids))
        {
            return 0m;
        }

        var areas = ids
            .Select(edition.Area)
            .OfType<UsLocalAreaRates>()
            .Where(a => !a.Retired && string.Equals(a.State, state, StringComparison.OrdinalIgnoreCase)
                        && (a.Family != "oh-municipal" || a.Kind == "municipality"))
            .GroupBy(a => a.Family)
            .Where(g => g.Count() == 1)
            .Select(g => g.First())
            .ToList();

        // Philadelphia isn't part of Pennsylvania's earned income tax, so its own tax replaces it.
        if (areas.Any(a => a.Family == "pa-philadelphia"))
        {
            areas.RemoveAll(a => a.Family == "pa-eit");
        }

        decimal total = 0m;
        foreach (UsLocalAreaRates area in areas)
        {
            total += area.Family switch
            {
                _ when NetProfitFamilies.Contains(area.Family) => area.ResidentRate * profit,
                MichiganCity => area.ResidentRate * Math.Max(0m, f.Agi - Number(area, "exemption")),
                Yonkers => Number(area, "surcharge") * s.Tax,
                "nyc-resident" => ResidentReturn(area) is { } schedule ? Brackets(schedule.Brackets, s.Taxable) : 0m,
                "md-county" => MarylandCounty(area, s.Taxable),
                _ when TaxableIncomeFamilies.Contains(area.Family) => area.ResidentRate * s.Taxable,
                _ => 0m
            };
        }

        return total;
    }

    private static decimal Number(UsLocalAreaRates area, string name) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDecimal()
            : 0m;

    private static UsLocalResidentTax? ResidentReturn(UsLocalAreaRates area) =>
        area.Parameters.ValueKind == JsonValueKind.Object && area.Parameters.TryGetProperty("residentReturn", out var value)
            ? value.Deserialize<UsLocalResidentTax>(UsRateJson.Options)
            : null;

    /// <summary>A Maryland county's tax on Maryland taxable income, by its own brackets where it has them.</summary>
    private static decimal MarylandCounty(UsLocalAreaRates area, decimal taxable)
    {
        if (area.Parameters.ValueKind != JsonValueKind.Object || !area.Parameters.TryGetProperty("singleBrackets", out var rows) || rows.ValueKind != JsonValueKind.Array)
        {
            return area.ResidentRate * taxable;
        }

        decimal tax = 0m, from = 0m;
        foreach (JsonElement row in rows.EnumerateArray())
        {
            decimal rate = row.GetProperty("rate").GetDecimal();
            decimal upTo = row.TryGetProperty("upTo", out var top) && top.ValueKind == JsonValueKind.Number ? top.GetDecimal() : decimal.MaxValue;
            if (taxable > from)
            {
                tax += (Math.Min(taxable, upTo) - from) * rate;
            }

            from = upTo;
        }

        return tax;
    }
}
