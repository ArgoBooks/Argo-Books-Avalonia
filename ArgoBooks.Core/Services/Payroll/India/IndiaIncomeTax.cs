using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;

namespace ArgoBooks.Core.Services.Payroll.India;

/// <summary>The tax on a total income under one regime: slabs, the section 156 rebate, surcharge, cess and rounding.</summary>
/// <param name="TotalIncome">The income rounded to ₹10, as section 516 has it.</param>
/// <param name="Tax">Tax from the slabs.</param>
/// <param name="Payable">Tax less the rebate, plus surcharge and cess, rounded to ₹10.</param>
public sealed record IndiaTaxOnIncome(decimal TotalIncome, decimal Tax, decimal Rebate, decimal Surcharge, decimal Cess, decimal Payable);

public static class IndiaIncomeTax
{
    /// <summary>Works out the tax a resident individual of the given age owes on a total income for the year.</summary>
    public static IndiaTaxOnIncome TaxOn(decimal totalIncome, IndiaTaxRegime regime, int age, IndiaIncomeTaxRates rates)
    {
        IndiaTaxRegimeRates regimeRates = rates.For(regime);
        List<IndiaTaxSlab> slabs = regimeRates.SlabsFor(age);
        decimal income = RoundToTen(Math.Max(0m, totalIncome));
        decimal tax = SlabTax(income, slabs);
        decimal rebate = Rebate(income, tax, regimeRates.Rebate);
        decimal afterRebate = tax - rebate;
        decimal surcharge = Surcharge(income, afterRebate, slabs, regimeRates.Surcharge);
        decimal cess = (afterRebate + surcharge) * rates.CessRate;
        return new IndiaTaxOnIncome(income, tax, rebate, surcharge, cess, RoundToTen(afterRebate + surcharge + cess));
    }

    /// <summary>Section 516: paise are dropped, then a last digit of 5 or more rounds up to the next ₹10 and anything less rounds down.</summary>
    public static decimal RoundToTen(decimal amount)
    {
        decimal rupees = decimal.Truncate(amount);
        decimal lastDigit = rupees % 10m;
        return lastDigit >= 5m ? rupees - lastDigit + 10m
            : lastDigit <= -5m ? rupees - lastDigit - 10m
            : rupees - lastDigit;
    }

    public static decimal SlabTax(decimal income, IReadOnlyList<IndiaTaxSlab> slabs)
    {
        decimal tax = 0m;
        for (int i = 0; i < slabs.Count; i++)
        {
            decimal from = slabs[i].From;
            decimal to = i + 1 < slabs.Count ? slabs[i + 1].From : decimal.MaxValue;
            if (income <= from)
                break;

            tax += (Math.Min(income, to) - from) * slabs[i].Rate;
        }

        return tax;
    }

    /// <summary>The employee's age at the end of the tax year, or 0 when their date of birth isn't known.</summary>
    public static int AgeAtEndOf(DateTime taxYearEnd, DateTime? dateOfBirth)
    {
        if (dateOfBirth is not { } born)
            return 0;

        // The law counts a birthday from the day before, so someone born on 1 April reaches the age within the year ending 31 March.
        DateTime counted = taxYearEnd.Date.AddDays(1);
        int age = counted.Year - born.Year;
        return born.Date.AddYears(age) > counted ? age - 1 : age;
    }

    private static decimal Rebate(decimal income, decimal tax, IndiaTaxRebate rebate)
    {
        if (tax <= 0m || rebate.IncomeUpTo <= 0m)
            return 0m;

        if (income <= rebate.IncomeUpTo)
            return Math.Min(tax, rebate.Maximum);

        // Section 156(2)(b): just over the limit, tax is cut to the amount the income is over by.
        decimal over = income - rebate.IncomeUpTo;
        return rebate.MarginalRelief && tax > over ? tax - over : 0m;
    }

    private static decimal Surcharge(decimal income, decimal tax, List<IndiaTaxSlab> slabs, List<IndiaTaxSlab> surcharges)
    {
        int band = surcharges.FindLastIndex(s => income > s.From);
        if (band < 0 || tax <= 0m)
            return 0m;

        decimal rate = surcharges[band].Rate;
        decimal threshold = surcharges[band].From;
        decimal rateBelow = band > 0 ? surcharges[band - 1].Rate : 0m;

        // Marginal relief: tax and surcharge may not pass the threshold's tax and surcharge by more than the income above the threshold.
        decimal atThreshold = SlabTax(threshold, slabs) * (1m + rateBelow);
        decimal withSurcharge = Math.Min(tax * (1m + rate), atThreshold + (income - threshold));
        return Math.Max(0m, withSurcharge - tax);
    }
}
