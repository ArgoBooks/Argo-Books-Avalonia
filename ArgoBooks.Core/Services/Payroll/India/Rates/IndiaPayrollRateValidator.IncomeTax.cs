using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

public static partial class IndiaPayrollRateValidator
{
    // Salary TDS can't be worked out without both regimes' slabs, so an edition lacking them is refused rather than taking no tax.
    private static void CheckIncomeTax(IndiaIncomeTaxRates tax, List<string> problems)
    {
        CheckRegime("newRegime", tax.NewRegime, problems);
        CheckRegime("oldRegime", tax.OldRegime, problems);

        if (tax.CessRate is < 0m or > 1m)
            problems.Add("incomeTax.cessRate must be between 0 and 1.");

        if (tax.NoPanRate is <= 0m or > 1m)
            problems.Add("incomeTax.noPanRate must be above 0 and at most 1.");

        if (tax.ProofsNeededFromMonth is < 0 or > 12)
            problems.Add("incomeTax.proofsNeededFromMonth must be a month from 1 to 12, or 0 for never.");

        IndiaOldRegimeClaims claims = tax.OldRegimeClaims;
        if (new[] { claims.SavingsLimit, claims.OwnPensionLimit, claims.HealthInsuranceLimit, claims.HealthInsuranceSeniorLimit, claims.HomeLoanInterestLimit }
            .Any(limit => limit < 0m))
        {
            problems.Add("incomeTax.oldRegimeClaims limits must not be negative.");
        }

        if (new[] { claims.HraHigherRate, claims.HraOtherRate, claims.HraRentOverSalary }.Any(rate => rate is < 0m or > 1m))
            problems.Add("incomeTax.oldRegimeClaims HRA rates must be between 0 and 1.");

        foreach (IndiaRateSource source in tax.Sources)
        {
            if (!IndiaIncomeTaxFigures.All.Contains(source.Figure))
                problems.Add($"incomeTax source '{source.Figure}' is not a known figure.");
            if (string.IsNullOrWhiteSpace(source.Url))
                problems.Add($"incomeTax source '{source.Figure}' has no url.");
        }
    }

    private static void CheckRegime(string name, IndiaTaxRegimeRates regime, List<string> problems)
    {
        CheckSlabs($"incomeTax.{name}.slabs", regime.Slabs, requireZeroStart: true, problems);
        CheckSlabs($"incomeTax.{name}.surcharge", regime.Surcharge, requireZeroStart: false, problems);

        int previousAge = 0;
        foreach (IndiaAgeSlabs band in regime.AgeSlabs)
        {
            if (band.FromAge <= previousAge)
                problems.Add($"incomeTax.{name}.ageSlabs must rise in age; {band.FromAge} follows {previousAge}.");
            previousAge = band.FromAge;
            CheckSlabs($"incomeTax.{name}.ageSlabs[{band.FromAge}]", band.Slabs, requireZeroStart: true, problems);
        }

        if (regime.StandardDeduction < 0m || regime.Rebate.IncomeUpTo < 0m || regime.Rebate.Maximum < 0m)
            problems.Add($"incomeTax.{name} standard deduction and rebate must not be negative.");
    }

    private static void CheckSlabs(string name, List<IndiaTaxSlab> slabs, bool requireZeroStart, List<string> problems)
    {
        if (requireZeroStart && (slabs.Count == 0 || slabs[0].From != 0m))
        {
            problems.Add($"{name} must start from 0.");
            return;
        }

        for (int i = 0; i < slabs.Count; i++)
        {
            if (slabs[i].Rate is < 0m or > 1m)
                problems.Add($"{name} rate {slabs[i].Rate} must be between 0 and 1.");
            if (i > 0 && slabs[i].From <= slabs[i - 1].From)
                problems.Add($"{name} must rise; {slabs[i].From} follows {slabs[i - 1].From}.");
        }
    }
}
