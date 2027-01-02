using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India.Rates;

public static partial class IndiaPayrollRateValidator
{
    // The bonus, gratuity and final pay figures, which a final settlement and the Bonus and gratuity window use.
    private static void CheckLeaving(IndiaLeavingRules leaving, List<string> problems)
    {
        Positive("leaving.bonusWageCeiling", leaving.BonusWageCeiling, problems);
        Positive("leaving.bonusCalculationCeiling", leaving.BonusCalculationCeiling, problems);
        if (leaving.BonusCalculationCeiling > leaving.BonusWageCeiling)
            problems.Add("leaving.bonusCalculationCeiling must not be more than bonusWageCeiling.");
        if (leaving.BonusMinimumPercent is <= 0m or > 100m || leaving.BonusMaximumPercent < leaving.BonusMinimumPercent || leaving.BonusMaximumPercent > 100m)
            problems.Add("leaving.bonusMinimumPercent and bonusMaximumPercent must be percentages with the minimum no more than the maximum, such as 8.333333 and 20.");
        if (leaving.BonusMinimumDays < 0 || leaving.BonusPayWithinMonths is < 1 or > 24 || leaving.BonusRequiredAtStaff < 1)
            problems.Add("leaving.bonusMinimumDays, bonusPayWithinMonths and bonusRequiredAtStaff must be counts, with the months from 1 to 24.");

        Positive("leaving.gratuityDaysPerYear", leaving.GratuityDaysPerYear, problems);
        Positive("leaving.gratuityDaysPerMonth", leaving.GratuityDaysPerMonth, problems);
        Positive("leaving.gratuityCeiling", leaving.GratuityCeiling, problems);
        if (leaving.GratuityMinimumYears < 1 || leaving.GratuityFixedTermYears < 0 || leaving.GratuityFixedTermYears > leaving.GratuityMinimumYears)
            problems.Add("leaving.gratuityMinimumYears must be at least 1, and gratuityFixedTermYears no more than it.");
        if (leaving.GratuityPayWithinDays < 1 || leaving.GratuityRequiredAtStaff < 1)
            problems.Add("leaving.gratuityPayWithinDays and gratuityRequiredAtStaff must be at least 1.");

        if (leaving.FinalPayWorkingDays < 0 || leaving.MonthlyPayByDay is < 1 or > 28)
            problems.Add("leaving.finalPayWorkingDays must not be negative, and monthlyPayByDay must be a day from 1 to 28.");
        Positive("leaving.leaveDaysPerMonth", leaving.LeaveDaysPerMonth, problems);
        Positive("leaving.noticeDaysPerMonth", leaving.NoticeDaysPerMonth, problems);

        Positive("leaving.retrenchmentDaysPerYear", leaving.RetrenchmentDaysPerYear, problems);
        Positive("leaving.retrenchmentDaysPerMonth", leaving.RetrenchmentDaysPerMonth, problems);
        Positive("leaving.reskillingFundDays", leaving.ReskillingFundDays, problems);
        if (leaving.RetrenchmentMinimumYears < 0 || leaving.RetrenchmentAverageMonths < 1)
            problems.Add("leaving.retrenchmentMinimumYears must not be negative, and retrenchmentAverageMonths must be at least 1.");

        Positive("leaving.gratuityTaxFreeLimit", leaving.GratuityTaxFreeLimit, problems);
        Positive("leaving.leaveTaxFreeLimit", leaving.LeaveTaxFreeLimit, problems);
        Positive("leaving.leaveTaxFreeDaysPerYear", leaving.LeaveTaxFreeDaysPerYear, problems);
        if (leaving.LeaveTaxFreeMonths < 1)
            problems.Add("leaving.leaveTaxFreeMonths must be at least 1.");
        Positive("leaving.retrenchmentTaxFreeLimit", leaving.RetrenchmentTaxFreeLimit, problems);

        foreach (IndiaLeavingSource source in leaving.Sources)
        {
            if (!IndiaLeavingFigures.All.Contains(source.Figure, StringComparer.OrdinalIgnoreCase))
                problems.Add($"leaving source figure '{source.Figure}' is not one of {string.Join(", ", IndiaLeavingFigures.All)}.");
            if (string.IsNullOrWhiteSpace(source.Covers) || string.IsNullOrWhiteSpace(source.Url))
                problems.Add("Every leaving source needs what it covers and its url.");
        }
    }

    private static void Positive(string name, decimal value, List<string> problems)
    {
        if (value <= 0m)
            problems.Add($"{name} must be more than zero.");
    }
}
