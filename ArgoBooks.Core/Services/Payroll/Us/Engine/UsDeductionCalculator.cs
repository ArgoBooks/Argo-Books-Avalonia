using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>The taxes a deduction can lower the wages of, matching the columns of <see cref="UsTaxability"/>.</summary>
public enum UsTaxKind
{
    Federal,
    SocialSecurity,
    Medicare,
    Futa,
    State,
    Local,
    Unemployment,
    Programs,
}

/// <summary>One tax's wages for a pay period, split into regular pay and the bonus.</summary>
public readonly record struct UsWages(decimal Regular, decimal Supplemental)
{
    public decimal Total => Regular + Supplemental;
}

/// <summary>Works out each pre-tax deduction for one pay, and the wages each tax is charged on once they are taken.</summary>
public static class UsDeductionCalculator
{
    /// <summary>Each of the employee's deductions in order, each stopped at its yearly limit and at the gross pay still left.</summary>
    /// <param name="companyEmployeeCount">The company's employees, which choose a small employer's limit; null keeps the usual limit.</param>
    public static List<UsDeductionLine> Calculate(UsEmployee us, decimal gross, UsPayrollRateTable rates, UsYearToDate yearToDate,
        decimal employerHsa, decimal priorYearSocialSecurityWages, int? companyEmployeeCount = null)
    {
        var lines = new List<UsDeductionLine>();
        var thisPay = new Dictionary<UsDeductionKind, decimal>();
        decimal left = Math.Max(0m, gross);

        foreach (UsDeduction deduction in us.Deductions)
        {
            decimal wanted = Round(deduction.IsPercentOfGross ? gross * deduction.Amount / 100m : deduction.Amount);
            decimal amount = Math.Clamp(wanted, 0m, left);

            if (YearlyLimit(rates, deduction, us, priorYearSocialSecurityWages, companyEmployeeCount) is { } limit)
            {
                decimal used = yearToDate.DeductedFor(deduction.Kind) + thisPay.GetValueOrDefault(deduction.Kind);

                // The HSA limit is on everything paid into the account, so the employer's contributions use it up too.
                if (deduction.Kind == UsDeductionKind.Hsa)
                {
                    used += yearToDate.EmployerHsa + employerHsa;
                }

                amount = Math.Min(amount, Math.Max(0m, limit - used));
            }

            thisPay[deduction.Kind] = thisPay.GetValueOrDefault(deduction.Kind) + amount;
            left -= amount;
            lines.Add(new UsDeductionLine { Kind = deduction.Kind, Amount = amount });
        }

        return lines;
    }

    /// <summary>The year's limit for a deduction with any catch-up the employee qualifies for, or null when the kind has none.</summary>
    /// <param name="companyEmployeeCount">The company's employees, which choose a small employer's limit; null keeps the usual limit.</param>
    public static decimal? YearlyLimit(UsPayrollRateTable rates, UsDeduction deduction, UsEmployee us, decimal priorYearSocialSecurityWages,
        int? companyEmployeeCount = null)
    {
        if (!rates.Deductions.Limits.TryGetValue(deduction.Kind, out UsDeductionLimit? limit))
        {
            return null;
        }

        if (deduction.Kind == UsDeductionKind.Hsa)
        {
            decimal coverage = deduction.HsaCoverage == UsHsaCoverage.Family ? limit.Family : limit.SelfOnly;
            return coverage + (us.Age55OrOlder ? limit.CatchUp : 0m);
        }

        bool small = companyEmployeeCount is { } count && limit.SmallEmployerMaxEmployees is { } most && count <= most;
        decimal annual = small ? limit.SmallEmployerAnnual ?? limit.Annual : limit.Annual;
        decimal catchUp = small ? limit.SmallEmployerCatchUp ?? limit.CatchUp : limit.CatchUp;
        return annual + (PreTaxCatchUpAllowed(rates, deduction.Kind, us, priorYearSocialSecurityWages) ? catchUp : 0m);
    }

    /// <summary>The wages one tax is charged on: the deductions it allows come off regular pay first, and off the bonus only past that.</summary>
    /// <param name="state">The state whose own taxes are being worked out, whose overrides apply to the state, local, unemployment and program columns.</param>
    /// <param name="employerHsa">The employer's HSA contribution, which is regular wages for the income tax of a state that taxes HSA contributions.</param>
    /// <param name="tips">The tips this pay taxes, which Publication 15 adds to the regular wages.</param>
    public static UsWages TaxableWages(UsPayrollRateTable rates, IEnumerable<UsDeductionLine> deductions, decimal regular, decimal supplemental,
        UsTaxKind tax, UsStateRates? state = null, decimal employerHsa = 0m, decimal tips = 0m)
    {
        regular += tips;
        if (tax == UsTaxKind.State && state != null && Override(state, UsDeductionKind.Hsa)?.State == false)
        {
            regular += employerHsa;
        }

        decimal lowering = deductions.Where(d => Lowers(rates.Deductions, state, d.Kind, tax)).Sum(d => d.Amount);
        decimal fromRegular = Math.Min(lowering, Math.Max(0m, regular));

        return new UsWages(Math.Max(0m, regular - fromRegular), Math.Max(0m, supplemental - (lowering - fromRegular)));
    }

    /// <summary>True when the deduction kind lowers that tax's wages: the edition's rule, changed by the state's override for the state's own taxes.</summary>
    public static bool Lowers(UsDeductionRules rules, UsStateRates? state, UsDeductionKind kind, UsTaxKind tax)
    {
        UsTaxabilityOverride? change = state == null ? null : Override(state, kind);
        bool? overridden = tax switch
        {
            UsTaxKind.State => change?.State,
            UsTaxKind.Local => change?.Local,
            UsTaxKind.Unemployment => change?.Unemployment,
            UsTaxKind.Programs => change?.Programs,
            _ => null,
        };
        if (overridden is { } stateRule)
        {
            return stateRule;
        }

        // A kind the edition doesn't list lowers nothing, so a gap in the file charges more tax rather than less.
        if (!rules.Taxability.TryGetValue(kind, out UsTaxability? taxability))
        {
            return false;
        }

        return tax switch
        {
            UsTaxKind.Federal => taxability.Federal,
            UsTaxKind.SocialSecurity => taxability.SocialSecurity,
            UsTaxKind.Medicare => taxability.Medicare,
            UsTaxKind.Futa => taxability.Futa,
            UsTaxKind.State => taxability.State,
            UsTaxKind.Local => taxability.Local,
            UsTaxKind.Unemployment => taxability.Unemployment,
            UsTaxKind.Programs => taxability.Programs,
            _ => false,
        };
    }

    private static UsTaxabilityOverride? Override(UsStateRates state, UsDeductionKind kind)
    {
        string name = kind.ToString();
        foreach ((string key, UsTaxabilityOverride change) in state.DeductionTaxability)
        {
            if (string.Equals(key.Trim(), name, StringComparison.OrdinalIgnoreCase))
            {
                return change;
            }
        }

        return null;
    }

    /// <summary>An employee over the edition's prior-year wage threshold may only catch up after tax, which the app doesn't offer; SIMPLE IRAs are outside that rule (26 U.S.C. 414(v)(7)(C)).</summary>
    private static bool PreTaxCatchUpAllowed(UsPayrollRateTable rates, UsDeductionKind kind, UsEmployee us, decimal priorYearSocialSecurityWages)
    {
        decimal threshold = rates.Federal.RothCatchUpWageThreshold;
        bool rothOnly = kind != UsDeductionKind.SimpleIra && threshold > 0m && priorYearSocialSecurityWages > threshold;
        return us.Age50OrOlder && !rothOnly;
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
