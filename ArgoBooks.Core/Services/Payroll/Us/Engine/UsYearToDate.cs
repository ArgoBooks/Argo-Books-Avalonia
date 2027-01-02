using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>What one employee was paid and charged in a calendar year, per tax code, which every yearly limit counts against.</summary>
public class UsYearToDate
{
    private const string StatePrefix = "state:";
    private const string UnemploymentPrefix = "sui:";

    private static readonly IReadOnlyDictionary<string, decimal> NoAmounts = new Dictionary<string, decimal>();

    public decimal Gross { get; init; }

    /// <summary>Bonuses paid, which the federal supplemental rate's yearly threshold counts.</summary>
    public decimal Supplemental { get; init; }

    /// <summary>Federal income tax withheld from regular wages, which Publication 15 requires before a bonus may use the flat rate.</summary>
    public decimal FederalRegularWithholding { get; init; }

    /// <summary>The wages each tax was charged on, keyed by tax code such as "social-security" or "sui:NJ".</summary>
    public IReadOnlyDictionary<string, decimal> TaxableWages { get; init; } = NoAmounts;

    /// <summary>The employee's share of each tax, by tax code.</summary>
    public IReadOnlyDictionary<string, decimal> Employee { get; init; } = NoAmounts;

    /// <summary>The employer's share of each tax, by tax code.</summary>
    public IReadOnlyDictionary<string, decimal> Employer { get; init; } = NoAmounts;

    public IReadOnlyDictionary<UsDeductionKind, decimal> Deductions { get; init; } = new Dictionary<UsDeductionKind, decimal>();

    public decimal EmployerHsa { get; init; }

    /// <summary>The tips of the pay date's calendar month, which the monthly minimum is checked against.</summary>
    public UsMonthTips MonthTips { get; init; } = UsMonthTips.None;

    /// <summary>The year's tips in <see cref="Gross"/> that the monthly minimum left untaxed, which a limit on taxed pay leaves out.</summary>
    public decimal UntaxedTips { get; init; }

    /// <summary>The year's Social Security and Medicare on tips not yet collected or written off, oldest first.</summary>
    public IReadOnlyList<UsTipShortfall> OpenTipShortfalls { get; init; } = [];

    public decimal WagesFor(string code) => TaxableWages.GetValueOrDefault(code);

    public decimal EmployeeFor(string code) => Employee.GetValueOrDefault(code);

    public decimal EmployerFor(string code) => Employer.GetValueOrDefault(code);

    public decimal DeductedFor(UsDeductionKind kind) => Deductions.GetValueOrDefault(kind);

    /// <summary>The pay date's year for the employee: every run but drafts and <paramref name="excluding"/>, plus "Earlier this year" when it is for that year.</summary>
    /// <param name="rates">The edition whose deduction rules fill a blank earlier wages cell; without one no deduction lowers it.</param>
    public static UsYearToDate For(CompanyData data, Employee employee, DateTime payDate, PayRun? excluding, UsPayrollRateTable? rates = null)
    {
        int year = payDate.Year;
        decimal gross = 0m, supplemental = 0m, employerHsa = 0m, federalRegular = 0m;
        decimal card = 0m, cash = 0m, taxedCard = 0m, taxedCash = 0m;
        var untaxedByMonth = new Dictionary<int, decimal>();
        var taxLines = new List<(DateTime PayDate, UsTaxLine Tax)>();
        var wages = new Dictionary<string, decimal>();
        var employeeTax = new Dictionary<string, decimal>();
        var employerTax = new Dictionary<string, decimal>();
        var deductions = new Dictionary<UsDeductionKind, decimal>();

        // A voided run and its reversal both count, so they cancel to nothing.
        foreach (PayRun run in data.PayRuns)
        {
            if (run.Status == PayRunStatus.Draft || run.PayDate.Year != year || (excluding != null && run.Id == excluding.Id))
            {
                continue;
            }

            foreach (PayRunLine line in run.Lines.Where(l => l.EmployeeId == employee.Id))
            {
                gross += line.GrossPay;
                supplemental += line.Bonus;
                if (line.Us is not { } us)
                {
                    continue;
                }

                employerHsa += us.EmployerHsa;
                federalRegular += us.FederalRegularWithholding;

                // A pay that brings its month to the minimum taxes more than its own tips, which takes the month's earlier ones back out.
                Add(untaxedByMonth, run.PayDate.Month, us.CardTips + us.CashTips - us.TaxedCardTips - us.TaxedCashTips);
                if (run.PayDate.Month == payDate.Month)
                {
                    card += us.CardTips;
                    cash += us.CashTips;
                    taxedCard += us.TaxedCardTips;
                    taxedCash += us.TaxedCashTips;
                }

                foreach (UsTaxLine tax in us.Taxes)
                {
                    taxLines.Add((run.PayDate, tax));
                    Add(wages, tax.Code, tax.TaxableWages);
                    Add(employeeTax, tax.Code, tax.Employee);
                    Add(employerTax, tax.Code, tax.Employer);
                }

                foreach (UsDeductionLine deduction in us.Deductions)
                {
                    Add(deductions, deduction.Kind, deduction.Amount);
                }
            }
        }

        if (employee.EarlierThisYear is { } earlier && earlier.Year == year)
        {
            gross += earlier.GrossPay;
            employerHsa += earlier.EmployerHsa;
            foreach (UsTaxAmount amount in earlier.UsTaxes)
            {
                Add(wages, amount.Code, EarlierWages(earlier, amount, employee.Us, rates));
                Add(employeeTax, amount.Code, earlier.EmployeeShare(amount));
                Add(employerTax, amount.Code, earlier.EmployerShare(amount));
            }

            // The form takes no bonus split, so its federal tax counts as withheld from regular wages.
            federalRegular += earlier.UsTaxes.Where(t => t.Code == UsTaxCodes.Federal).Sum(t => t.Withheld);

            foreach (UsDeductionAmount deduction in earlier.UsDeductions)
            {
                Add(deductions, deduction.Kind, deduction.Amount);
            }
        }

        return new UsYearToDate
        {
            Gross = gross,
            Supplemental = supplemental,
            FederalRegularWithholding = federalRegular,
            TaxableWages = wages,
            Employee = employeeTax,
            Employer = employerTax,
            Deductions = deductions,
            EmployerHsa = employerHsa,
            MonthTips = new UsMonthTips(card, cash, taxedCard, taxedCash),

            // Voiding a pay whose tips a later pay taxed leaves that month taxing more than it has, which leaves no tips untaxed rather than fewer than none.
            UntaxedTips = untaxedByMonth.Values.Sum(m => Math.Max(0m, m)),
            OpenTipShortfalls = UsTips.Open(taxLines),
        };
    }

    /// <summary>An earlier row's taxable wages: the figure typed, else the earlier pay a federal, state or unemployment tax applies to, and nothing for a tax the employee is exempt from.</summary>
    public static decimal EarlierWages(EarlierThisYear earlier, UsTaxAmount amount, UsEmployee? us, UsPayrollRateTable? rates)
    {
        string code = amount.Code;

        // A typed Social Security figure is W-2 box 3, which leaves out the box 7 tips that also count toward the wage base.
        if (amount.TaxableWages != 0m && code == UsTaxCodes.SocialSecurity)
        {
            return amount.TaxableWages + EarlierSocialSecurityTips(earlier, us);
        }

        if (amount.TaxableWages != 0m
            || (code is UsTaxCodes.SocialSecurity or UsTaxCodes.Medicare && us?.ExemptFromSocialSecurityAndMedicare == true)
            || (code == UsTaxCodes.Futa && us?.ExemptFromFuta == true))
        {
            return amount.TaxableWages;
        }

        return code switch
        {
            UsTaxCodes.Federal => EarlierSubjectWages(earlier, UsTaxKind.Federal, rates),
            UsTaxCodes.SocialSecurity => EarlierSubjectWages(earlier, UsTaxKind.SocialSecurity, rates),
            UsTaxCodes.Medicare => EarlierSubjectWages(earlier, UsTaxKind.Medicare, rates),
            UsTaxCodes.Futa => EarlierSubjectWages(earlier, UsTaxKind.Futa, rates),
            _ when code.StartsWith(StatePrefix, StringComparison.Ordinal) =>
                EarlierSubjectWages(earlier, UsTaxKind.State, rates, code[StatePrefix.Length..]),
            _ when code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal) =>
                EarlierSubjectWages(earlier, UsTaxKind.Unemployment, rates, code[UnemploymentPrefix.Length..]),
            _ => amount.TaxableWages,
        };
    }

    /// <summary>The earlier Social Security tips, none for an employee exempt from Social Security, whose pay has no Social Security wages.</summary>
    public static decimal EarlierSocialSecurityTips(EarlierThisYear earlier, UsEmployee? us) =>
        us?.ExemptFromSocialSecurityAndMedicare == true ? 0m : earlier.UsSocialSecurityTips;

    /// <summary>The earlier gross pay a tax applies to before any wage base, less the earlier deductions that lower it, as a pay run works it out.</summary>
    /// <param name="state">The state whose own tax this is, whose rules on which deductions lower it apply.</param>
    public static decimal EarlierSubjectWages(EarlierThisYear earlier, UsTaxKind tax, UsPayrollRateTable? rates, string state = "")
    {
        if (rates == null)
        {
            return Math.Max(0m, earlier.GrossPay);
        }

        IEnumerable<UsDeductionLine> deductions = earlier.UsDeductions.Select(d => new UsDeductionLine { Kind = d.Kind, Amount = d.Amount });
        return UsDeductionCalculator.TaxableWages(rates, deductions, earlier.GrossPay, 0m, tax, EarlierState(rates, state, earlier.PaidThrough),
            earlier.EmployerHsa).Total;
    }

    /// <summary>A state's figures on the earlier pay's last day, else its first version in the edition, since that pay can come before the edition starts.</summary>
    public static UsStateRates? EarlierState(UsPayrollRateTable? rates, string state, DateTime paidThrough)
    {
        if (rates == null || string.IsNullOrWhiteSpace(state))
        {
            return null;
        }

        return rates.StateFor(state, paidThrough)
               ?? rates.States.FirstOrDefault(p => string.Equals(p.Key, state, StringComparison.OrdinalIgnoreCase)).Value?
                   .MinBy(v => v.EffectiveFrom ?? DateTime.MinValue);
    }

    private static void Add<TKey>(Dictionary<TKey, decimal> into, TKey key, decimal amount) where TKey : notnull =>
        into[key] = into.GetValueOrDefault(key) + amount;
}
