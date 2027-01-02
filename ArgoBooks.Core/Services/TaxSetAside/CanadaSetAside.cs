using ArgoBooks.Core.Models.Payroll;

namespace ArgoBooks.Core.Services.TaxSetAside;

/// <summary>Federal and provincial income tax and CPP on a Canadian sole proprietor's profit, or Quebec tax, QPP, QPIP and the health services fund in Quebec.</summary>
public static class CanadaSetAside
{
    /// <summary>The tax on the profit for the year, averaged over the year's editions, or null when the app holds none for the year or the province.</summary>
    public static SetAsideBreakdown? Calculate(decimal profit, string province, IReadOnlyList<PayrollRateTable> editions, int year)
    {
        bool quebec = string.Equals(province, "QC", StringComparison.OrdinalIgnoreCase);
        var usable = editions
            .Where(e => quebec ? e.Quebec != null : e.Provinces.ContainsKey(province))
            .ToList();
        if (usable.Count == 0)
        {
            return null;
        }

        // CRA prorates a July edition so that the two halves of the year together come to the year's figures, so the year's tax is the average of the two.
        var perEdition = usable.Select(e => quebec ? Quebec(profit, e) : Province(profit, e, e.Provinces[province])).ToList();
        var lines = perEdition[0]
            .Select((line, i) => new SetAsideLine(line.Label, SetAsideForTaxes.Round(perEdition.Average(p => p[i].Amount))))
            .ToList();

        return new SetAsideBreakdown(year, "CAD", profit, lines);
    }

    private static List<SetAsideLine> Province(decimal profit, PayrollRateTable rates, ProvincialRates province)
    {
        decimal p = Math.Max(0m, profit);
        Pension cpp = Pension.On(p, rates.Cpp, rates.Cpp2);
        decimal taxable = Math.Max(0m, p - cpp.Deduction);

        decimal federal = FederalBasicTax(taxable, rates.Federal, cpp.EmployeeBase);

        decimal lowest = province.Brackets.Count > 0 ? province.Brackets[0].Rate : 0m;
        decimal provincial = Math.Max(0m, BracketTax(province.Brackets, taxable)
                                          - lowest * (PersonalAmountFor(province.BasicPersonalAmount, taxable) + cpp.EmployeeBase));
        provincial = ProvincialAdditions(provincial, taxable, province);

        return
        [
            new SetAsideLine(SetAsideLabels.FederalTax, federal),
            new SetAsideLine(SetAsideLabels.ProvincialTax, provincial),
            new SetAsideLine(SetAsideLabels.CppContributions, cpp.Total),
        ];
    }

    private const decimal QpipSelfEmployedMinimum = 2_000m;

    private static List<SetAsideLine> Quebec(decimal profit, PayrollRateTable rates)
    {
        QuebecRates qc = rates.Quebec!;
        decimal p = Math.Max(0m, profit);
        Pension qpp = Pension.On(p, qc.Qpp, qc.Qpp2);

        // QPIP on self-employment income is split like QPP: the part above the employee rate comes off income, the employee part earns the federal credit.
        QpipRates qpip = qc.Qpip;
        // Revenu Québec charges no self-employed premium on less than $2,000 of such income (line 439 of the TP-1).
        decimal premium = p < QpipSelfEmployedMinimum ? 0m : Math.Min(p, qpip.MaxInsurableEarnings) * qpip.RateSelfEmployed;
        decimal employeeShare = qpip.RateSelfEmployed > 0 ? Math.Min(1m, qpip.RateEmployee / qpip.RateSelfEmployed) : 0m;
        decimal premiumDeduction = premium * (1m - employeeShare);

        decimal federalTaxable = Math.Max(0m, p - qpp.Deduction - premiumDeduction);
        decimal federal = FederalBasicTax(federalTaxable, rates.Federal, qpp.EmployeeBase + premium * employeeShare) * (1m - qc.FederalAbatement);

        // Quebec gives no credit for QPP or QPIP, since its basic personal amount allows for them, but it does allow the deduction for workers on business income.
        decimal workerDeduction = Math.Min(p * qc.WorkerDeductionRate, qc.WorkerDeductionMaxAnnual);
        decimal quebecTaxable = Math.Max(0m, federalTaxable - workerDeduction);
        decimal quebecTax = Math.Max(0m, BracketTax(qc.Brackets, quebecTaxable) - qc.CreditRate * qc.BasicPersonalAmount);

        decimal fund = qc.HealthServicesFund?.ContributionOn(p) ?? 0m;

        return
        [
            new SetAsideLine(SetAsideLabels.FederalTax, federal),
            new SetAsideLine(SetAsideLabels.QuebecTax, quebecTax),
            new SetAsideLine(SetAsideLabels.QppContributions, qpp.Total),
            new SetAsideLine(SetAsideLabels.QpipPremiums, premium),
            new SetAsideLine(SetAsideLabels.HealthServicesFund, fund),
        ];
    }

    /// <summary>Federal tax before Quebec's abatement, with the basic personal amount and the given contributions as credits at the lowest rate.</summary>
    private static decimal FederalBasicTax(decimal taxable, FederalRates federal, decimal contributionCredits)
    {
        decimal credits = federal.LowestRateForCredits * (PersonalAmountFor(federal.BasicPersonalAmount, taxable) + contributionCredits);
        return Math.Max(0m, BracketTax(federal.Brackets, taxable) - credits);
    }

    private static decimal ProvincialAdditions(decimal tax, decimal taxable, ProvincialRates province)
    {
        // Ontario's surtax is charged on its basic tax, before the low-income reduction.
        if (province.Surtax is { } surtax)
        {
            decimal basic = tax;
            for (int i = 0; i < surtax.Thresholds.Count && i < surtax.Rates.Count; i++)
            {
                tax += Math.Max(0m, basic - surtax.Thresholds[i]) * surtax.Rates[i];
            }
        }

        if (province.TaxReduction is { } reduction)
        {
            decimal credit = reduction.PhaseOutStart > 0
                ? taxable > reduction.PhaseOutEnd ? 0m : reduction.Basic - Math.Max(0m, taxable - reduction.PhaseOutStart) * reduction.PhaseOutRate
                : reduction.Basic * 2 - tax;
            tax -= Math.Max(0m, Math.Min(tax, credit));
        }

        if (province.HealthPremium is { Count: > 0 } bands)
        {
            tax += HealthPremium(taxable, bands);
        }

        return tax;
    }

    private static decimal HealthPremium(decimal income, List<HealthPremiumBand> bands)
    {
        foreach (HealthPremiumBand band in bands)
        {
            if (income > band.IncomeOver && (band.IncomeUpTo == null || income <= band.IncomeUpTo))
            {
                return Math.Min(band.Premium + (income - band.IncomeOver) * band.RateOnExcess, band.MaxPremium);
            }
        }

        return 0m;
    }

    /// <summary>The personal amount after its high-income reduction, which a return applies though payroll does not.</summary>
    internal static decimal PersonalAmountFor(PersonalAmount amount, decimal income)
    {
        if (amount.PhaseoutEnd <= amount.PhaseoutStart || income <= amount.PhaseoutStart)
        {
            return amount.Maximum;
        }

        if (income >= amount.PhaseoutEnd)
        {
            return amount.Minimum;
        }

        return amount.Maximum - (amount.Maximum - amount.Minimum) * (income - amount.PhaseoutStart) / (amount.PhaseoutEnd - amount.PhaseoutStart);
    }

    /// <summary>T4127's rate times income less the bracket's constant, which is the progressive tax on the income.</summary>
    internal static decimal BracketTax(List<TaxBracket> brackets, decimal income)
    {
        if (brackets.Count == 0 || income <= 0)
        {
            return 0m;
        }

        TaxBracket bracket = brackets.FirstOrDefault(b => b.UpTo == null || income <= b.UpTo) ?? brackets[^1];
        return Math.Max(0m, bracket.Rate * income - bracket.ConstantK);
    }

    /// <summary>A self-employed person's CPP or QPP, both halves, split as CRA does: the employer half and the enhanced part come off income, the base employee part is a credit.</summary>
    private sealed record Pension(decimal Total, decimal Deduction, decimal EmployeeBase)
    {
        public static Pension On(decimal earnings, CppRates first, Cpp2Rates second)
        {
            decimal pensionable = Math.Max(0m, Math.Min(earnings, first.YmpeCeiling) - first.BasicExemptionAnnual);
            decimal employee = pensionable * first.RateEmployee;
            decimal employer = pensionable * first.RateEmployer;
            decimal employeeBase = pensionable * first.BaseRateEmployee;

            decimal band = Math.Max(0m, Math.Min(earnings, second.YampeCeiling) - first.YmpeCeiling);
            decimal secondEmployee = band * second.RateEmployee;
            decimal secondEmployer = band * second.RateEmployer;

            decimal deduction = employer + secondEmployer + (employee - employeeBase) + secondEmployee;
            return new Pension(employee + employer + secondEmployee + secondEmployer, deduction, employeeBase);
        }
    }
}
