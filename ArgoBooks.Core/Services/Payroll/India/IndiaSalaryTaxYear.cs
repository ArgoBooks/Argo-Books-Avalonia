using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>A tax year's salary and what was taken from it, the figures one tax working starts from.</summary>
public sealed record IndiaSalaryYear
{
    /// <summary>Taxable salary for the year, earlier employers' included.</summary>
    public decimal Salary { get; init; }

    /// <summary>House rent allowance from this employer for the year.</summary>
    public decimal HouseRentAllowance { get; init; }

    /// <summary>Basic pay and dearness allowance for the same months, the "salary" rule 279 measures HRA against.</summary>
    public decimal BasicPay { get; init; }

    /// <summary>Months of the year the employee works here, which the monthly rent is counted over.</summary>
    public int MonthsEmployed { get; init; }

    /// <summary>The employee's PF for the year, which counts towards section 123 under the old regime.</summary>
    public decimal ProvidentFund { get; init; }

    public decimal ProfessionalTax { get; init; }

    public decimal OtherIncome { get; init; }
}

/// <summary>Works a year's salary through one regime: exemptions, deductions, then the tax.</summary>
public static class IndiaSalaryTaxYear
{
    /// <param name="proofsNeeded">True from the month proofs are due, when a declared deduction without proof stops counting.</param>
    public static IndiaTaxWorking Work(IndiaSalaryYear year, IndiaTaxRegime regime, int age, string? city,
        IndiaTaxDeclarations? declarations, bool proofsNeeded, IndiaIncomeTaxRates rates)
    {
        var used = new HashSet<string>(StringComparer.Ordinal)
        {
            regime == IndiaTaxRegime.Old ? IndiaIncomeTaxFigures.OldRegime : IndiaIncomeTaxFigures.NewRegime,
            IndiaIncomeTaxFigures.Rounding,
        };
        var working = new IndiaTaxWorking { Regime = regime, Salary = year.Salary, OtherIncome = year.OtherIncome };
        bool old = regime == IndiaTaxRegime.Old;
        IndiaTaxDeclarations claims = old ? declarations ?? new IndiaTaxDeclarations() : new IndiaTaxDeclarations();
        IndiaOldRegimeClaims limits = rates.OldRegimeClaims;
        decimal unproven = 0m;

        decimal Counted(IndiaTaxDeclaration declaration, decimal times = 1m)
        {
            decimal amount = Math.Max(0m, declaration.Amount) * times;
            if (!proofsNeeded || declaration.ProofReceived)
                return amount;

            unproven += amount;
            return 0m;
        }

        decimal rent = Counted(claims.RentPerMonth, year.MonthsEmployed);
        if (old && rent > 0m && year.HouseRentAllowance > 0m)
        {
            working.HraExempt = HraExempt(year, rent, city, limits);
            used.Add(IndiaIncomeTaxFigures.Hra);
        }

        decimal afterExemptions = Math.Max(0m, year.Salary - working.HraExempt);
        working.StandardDeduction = Math.Min(rates.For(regime).StandardDeduction, afterExemptions);
        working.ProfessionalTax = old ? Math.Max(0m, year.ProfessionalTax) : 0m;
        decimal fromSalary = Math.Max(0m, afterExemptions - working.StandardDeduction - working.ProfessionalTax);

        decimal interest = Counted(claims.HomeLoanInterest);
        if (interest > 0m)
        {
            working.HomeLoanInterest = Math.Min(interest, limits.HomeLoanInterestLimit);
            used.Add(IndiaIncomeTaxFigures.HomeLoanInterest);
        }

        decimal grossTotal = Math.Max(0m, fromSalary + year.OtherIncome - working.HomeLoanInterest);

        if (old)
        {
            decimal savings = Math.Max(0m, year.ProvidentFund) + Counted(claims.Savings);
            working.Savings = Math.Min(savings, limits.SavingsLimit);
            working.OwnPension = Math.Min(Counted(claims.OwnPension), limits.OwnPensionLimit);
            working.HealthInsurance =
                Math.Min(Counted(claims.HealthInsurance), age >= limits.SeniorAge ? limits.HealthInsuranceSeniorLimit : limits.HealthInsuranceLimit)
                + Math.Min(Counted(claims.ParentsHealthInsurance), claims.ParentsAreSenior ? limits.HealthInsuranceSeniorLimit : limits.HealthInsuranceLimit);
            if (working.Savings > 0m)
                used.Add(IndiaIncomeTaxFigures.Savings);
            if (working.OwnPension > 0m)
                used.Add(IndiaIncomeTaxFigures.OwnPension);
            if (working.HealthInsurance > 0m)
                used.Add(IndiaIncomeTaxFigures.HealthInsurance);
        }

        IndiaTaxOnIncome tax = IndiaIncomeTax.TaxOn(
            grossTotal - working.Savings - working.OwnPension - working.HealthInsurance, regime, age, rates);
        working.TaxableIncome = tax.TotalIncome;
        working.Tax = tax.Tax;
        working.Rebate = tax.Rebate;
        working.Surcharge = tax.Surcharge;
        working.Cess = tax.Cess;
        working.TaxForYear = tax.Payable;
        working.UnprovenIgnored = old ? unproven : 0m;
        if (tax.Cess > 0m)
            used.Add(IndiaIncomeTaxFigures.Cess);

        working.Unchecked = Unchecked(rates, used);
        return working;
    }

    /// <summary>Rule 279: the least of the HRA received, rent above a tenth of salary, and half or 40% of salary depending on the city.</summary>
    public static decimal HraExempt(IndiaSalaryYear year, decimal rent, string? city, IndiaOldRegimeClaims limits)
    {
        decimal share = IsHigherRateCity(city, limits) ? limits.HraHigherRate : limits.HraOtherRate;
        decimal rentOver = rent - year.BasicPay * limits.HraRentOverSalary;
        return Math.Max(0m, Math.Min(year.HouseRentAllowance, Math.Min(rentOver, year.BasicPay * share)));
    }

    public static bool IsHigherRateCity(string? city, IndiaOldRegimeClaims limits) =>
        !string.IsNullOrWhiteSpace(city)
        && limits.HraHigherRateCities.Any(c => string.Equals(c.Trim(), city.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The figure groups in use that no official page has confirmed yet.</summary>
    public static List<string> Unchecked(IndiaIncomeTaxRates rates, IReadOnlyCollection<string> used) =>
        rates.Sources.Where(s => !s.Checked && used.Contains(s.Figure)).Select(s => s.Figure).Distinct(StringComparer.Ordinal).ToList();
}
