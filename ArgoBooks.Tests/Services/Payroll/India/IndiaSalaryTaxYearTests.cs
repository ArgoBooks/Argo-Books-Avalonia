using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.India;

/// <summary>A year's salary worked through each regime's exemptions and deductions.</summary>
public class IndiaSalaryTaxYearTests
{
    // Priya Kulkarni for 2026-27: ₹1,25,000 a month, PF ₹3,000 a month, Maharashtra Professional Tax ₹200 a month and ₹300 in February.
    private static readonly IndiaSalaryYear Priya = new()
    {
        Salary = 15_00_000m,
        MonthsEmployed = 12,
        ProvidentFund = 36_000m,
        ProfessionalTax = 2_500m,
    };

    private static IndiaTaxDeclarations PriyasDeclarations(bool proved = true) => new()
    {
        Savings = new IndiaTaxDeclaration { Amount = 50_000m, ProofReceived = proved },
        HealthInsurance = new IndiaTaxDeclaration { Amount = 25_000m, ProofReceived = proved },
    };

    private static IndiaTaxWorking Work(IndiaSalaryYear year, IndiaTaxRegime regime, IndiaTaxDeclarations? declarations = null,
        bool proofsNeeded = false, int age = 32, string city = "Pune", IndiaIncomeTaxRates? rates = null) =>
        IndiaSalaryTaxYear.Work(year, regime, age, city, declarations, proofsNeeded, rates ?? IndiaTaxTestData.IncomeTax());

    [Fact]
    public void PriyasNewRegimeCardIsTheDesignsFigures()
    {
        IndiaTaxWorking working = Work(Priya, IndiaTaxRegime.New, PriyasDeclarations());

        Assert.Equal(15_00_000m, working.Salary);
        Assert.Equal(75_000m, working.StandardDeduction);
        Assert.Equal(14_25_000m, working.TaxableIncome);
        Assert.Equal(93_750m, working.Tax);
        Assert.Equal(3_750m, working.Cess);
        Assert.Equal(97_500m, working.TaxForYear);
    }

    [Fact]
    public void TheNewRegimeIgnoresProfessionalTaxPfAndDeclarations()
    {
        IndiaTaxWorking working = Work(Priya, IndiaTaxRegime.New, PriyasDeclarations());

        Assert.Equal(0m, working.ProfessionalTax);
        Assert.Equal(0m, working.Savings);
        Assert.Equal(0m, working.HealthInsurance);
    }

    [Fact]
    public void PriyasOldRegimeComparisonIsTheDesignsFigure()
    {
        IndiaTaxWorking working = Work(Priya, IndiaTaxRegime.Old, PriyasDeclarations());

        Assert.Equal(50_000m, working.StandardDeduction);
        Assert.Equal(2_500m, working.ProfessionalTax);
        Assert.Equal(86_000m, working.Savings);
        Assert.Equal(25_000m, working.HealthInsurance);
        Assert.Equal(13_36_500m, working.TaxableIncome);
        Assert.Equal(2_21_990m, working.TaxForYear);
    }

    [Fact]
    public void DeclarationsWithoutProofStopCountingOnceProofsAreNeeded()
    {
        IndiaTaxWorking before = Work(Priya, IndiaTaxRegime.Old, PriyasDeclarations(proved: false));
        IndiaTaxWorking after = Work(Priya, IndiaTaxRegime.Old, PriyasDeclarations(proved: false), proofsNeeded: true);

        Assert.Equal(2_21_990m, before.TaxForYear);
        Assert.Equal(0m, before.UnprovenIgnored);
        Assert.Equal(36_000m, after.Savings);
        Assert.Equal(0m, after.HealthInsurance);
        Assert.Equal(75_000m, after.UnprovenIgnored);
        Assert.True(after.TaxForYear > before.TaxForYear);
    }

    [Fact]
    public void SavingsStopAtTheSection123Limit()
    {
        var declarations = new IndiaTaxDeclarations { Savings = new IndiaTaxDeclaration { Amount = 2_00_000m, ProofReceived = true } };

        Assert.Equal(1_50_000m, Work(Priya, IndiaTaxRegime.Old, declarations).Savings);
    }

    [Fact]
    public void HealthInsuranceLimitsRiseForSeniors()
    {
        var declarations = new IndiaTaxDeclarations
        {
            HealthInsurance = new IndiaTaxDeclaration { Amount = 60_000m },
            ParentsHealthInsurance = new IndiaTaxDeclaration { Amount = 60_000m },
            ParentsAreSenior = true,
        };

        Assert.Equal(75_000m, Work(Priya, IndiaTaxRegime.Old, declarations).HealthInsurance);
        Assert.Equal(1_00_000m, Work(Priya, IndiaTaxRegime.Old, declarations, age: 61).HealthInsurance);
    }

    [Fact]
    public void HomeLoanInterestIsSetAgainstIncomeUpToTwoLakhUnderTheOldRegimeOnly()
    {
        var declarations = new IndiaTaxDeclarations { HomeLoanInterest = new IndiaTaxDeclaration { Amount = 2_40_000m } };

        IndiaTaxWorking old = Work(Priya, IndiaTaxRegime.Old, declarations);
        Assert.Equal(2_00_000m, old.HomeLoanInterest);
        Assert.Equal(15_00_000m - 50_000m - 2_500m - 2_00_000m - 36_000m, old.TaxableIncome);
        Assert.Equal(0m, Work(Priya, IndiaTaxRegime.New, declarations).HomeLoanInterest);
    }

    [Fact]
    public void HraExemptionIsTheLeastOfRule279sThreeAmounts()
    {
        var year = Priya with { HouseRentAllowance = 3_00_000m, BasicPay = 7_50_000m };
        var rent = new IndiaTaxDeclarations { RentPerMonth = new IndiaTaxDeclaration { Amount = 25_000m } };

        // Rent ₹3,00,000 less a tenth of ₹7,50,000 basic is ₹2,25,000, under both the HRA and half of basic.
        Assert.Equal(2_25_000m, Work(year, IndiaTaxRegime.Old, rent).HraExempt);
        Assert.Equal(0m, Work(year, IndiaTaxRegime.New, rent).HraExempt);
    }

    [Fact]
    public void HraOutsideTheEightCitiesStopsAtFortyPercentOfBasic()
    {
        var year = Priya with { HouseRentAllowance = 4_00_000m, BasicPay = 7_50_000m };
        var rent = new IndiaTaxDeclarations { RentPerMonth = new IndiaTaxDeclaration { Amount = 40_000m } };

        Assert.Equal(3_75_000m, Work(year, IndiaTaxRegime.Old, rent, city: "Mumbai").HraExempt);
        Assert.Equal(3_00_000m, Work(year, IndiaTaxRegime.Old, rent, city: "Nagpur").HraExempt);
        Assert.Equal(3_75_000m, Work(year, IndiaTaxRegime.Old, rent, city: " bangalore ").HraExempt);
    }

    [Fact]
    public void OtherIncomeFromForm122IsTaxedWithTheSalary()
    {
        IndiaTaxWorking working = Work(Priya with { OtherIncome = 1_00_000m }, IndiaTaxRegime.New);

        Assert.Equal(15_25_000m, working.TaxableIncome);
    }

    [Fact]
    public void LowSalaryHasNoTaxAndNoNegativeIncome()
    {
        IndiaTaxWorking working = Work(new IndiaSalaryYear { Salary = 40_000m, MonthsEmployed = 2 }, IndiaTaxRegime.Old);

        Assert.Equal(40_000m, working.StandardDeduction);
        Assert.Equal(0m, working.TaxableIncome);
        Assert.Equal(0m, working.TaxForYear);
    }

    [Fact]
    public void UncheckedFiguresAreListedOnlyWhenUsed()
    {
        IndiaIncomeTaxRates rates = IndiaTaxTestData.IncomeTax();
        rates.Sources.Single(s => s.Figure == IndiaIncomeTaxFigures.Savings).Checked = false;

        Assert.Contains(IndiaIncomeTaxFigures.Savings, Work(Priya, IndiaTaxRegime.Old, PriyasDeclarations(), rates: rates).Unchecked);
        Assert.Empty(Work(Priya, IndiaTaxRegime.New, PriyasDeclarations(), rates: rates).Unchecked);
    }
}
