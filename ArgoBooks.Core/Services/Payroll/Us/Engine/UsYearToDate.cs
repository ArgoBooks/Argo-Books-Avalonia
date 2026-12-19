using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>What one employee was paid and charged in a calendar year, per tax code, which every yearly limit counts against.</summary>
public class UsYearToDate
{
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

    public decimal WagesFor(string code) => TaxableWages.GetValueOrDefault(code);

    public decimal EmployeeFor(string code) => Employee.GetValueOrDefault(code);

    public decimal EmployerFor(string code) => Employer.GetValueOrDefault(code);

    public decimal DeductedFor(UsDeductionKind kind) => Deductions.GetValueOrDefault(kind);

    /// <summary>The pay date's year for the employee: every run but drafts and <paramref name="excluding"/>, plus "Earlier this year" when it is for that year.</summary>
    public static UsYearToDate For(CompanyData data, Employee employee, DateTime payDate, PayRun? excluding)
    {
        int year = payDate.Year;
        decimal gross = 0m, supplemental = 0m, employerHsa = 0m, federalRegular = 0m;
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
                foreach (UsTaxLine tax in us.Taxes)
                {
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
                Add(wages, amount.Code, amount.TaxableWages);
                Add(EmployerPays(amount.Code) ? employerTax : employeeTax, amount.Code, amount.Withheld);
                Add(employerTax, amount.Code, amount.Employer);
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
        };
    }

    /// <summary>The "Earlier this year" form takes one paid figure per tax, which for FUTA and state unemployment is the employer's.</summary>
    internal static bool EmployerPays(string code) =>
        code == UsTaxCodes.Futa || code.StartsWith("sui:", StringComparison.Ordinal);

    private static void Add<TKey>(Dictionary<TKey, decimal> into, TKey key, decimal amount) where TKey : notnull =>
        into[key] = into.GetValueOrDefault(key) + amount;
}
