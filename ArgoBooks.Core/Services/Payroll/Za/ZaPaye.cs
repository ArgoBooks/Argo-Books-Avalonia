using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>How an irregular amount in a pay is taxed.</summary>
public enum ZaIrregularKind
{
    /// <summary>A bonus or other annual payment, taxed by SARS's bonus method on top of the year's regular pay.</summary>
    Annual,

    /// <summary>Pay for several periods at once, such as quarterly commission, back pay or an advance, taxed as if spread over them.</summary>
    Spread,
}

/// <summary>One irregular amount in a pay; CoversPeriods counts only for a spread amount.</summary>
public sealed record ZaIrregular(ZaIrregularKind Kind, decimal Amount, int CoversPeriods);

/// <summary>The whole tax period's figures for the final tax-period calculation on the tax year's last pay or a final pay, this pay included.</summary>
/// <param name="RegularBalanceForPeriod">Regular remuneration less the retirement deductions, over every pay in the tax period.</param>
/// <param name="AnnualPaymentsForPeriod">Each bonus, annual payment and amount for several periods paid in the tax period.</param>
/// <param name="PeriodsWorked">The pay periods worked in the tax period, a part period counting as its share.</param>
/// <param name="CreditsForPeriod">The medical credits due on every pay in the tax period.</param>
/// <param name="PayeAlreadyTaken">PAYE taken on the tax year's earlier pays, figures from before Argo Books included.</param>
public sealed record ZaFinalPeriod(
    decimal RegularBalanceForPeriod,
    IReadOnlyList<decimal> AnnualPaymentsForPeriod,
    decimal PeriodsWorked,
    decimal CreditsForPeriod,
    decimal PayeAlreadyTaken);

/// <summary>What one pay's PAYE is worked from.</summary>
/// <param name="Age">The age on the tax year's last day, or -1 when the birth date is unknown.</param>
/// <param name="Remuneration">Every amount that counts for tax, irregular pay included.</param>
/// <param name="RegularRemuneration">The remuneration less the irregular amounts.</param>
/// <param name="RetirementContributions">The employee's and the business's fund contributions for the pay.</param>
/// <param name="MonthlyMedicalFees">The medical aid's monthly fees from both sides, for the additional credit.</param>
/// <param name="DirectivePercent">A directive's percentage of pay, such as 18 for 18%.</param>
/// <param name="ExtraPerPay">Extra PAYE the employee asked for, added after every method.</param>
/// <param name="CasualExempt">A casual worker on at least the set hours a day for under the daily limit, who has no tax taken.</param>
/// <param name="Final">The tax period's figures when this pay is the tax year's last or a final pay; the tables method alone uses them.</param>
/// <param name="PeriodPortion">The share of the pay period the employee was employed for, which a part period's pay is annualised by; 0 or 1 is a whole period.</param>
public sealed record ZaPayeInput(
    ZaTaxMethod Method,
    int PeriodsInYear,
    int Age,
    decimal Remuneration,
    decimal RegularRemuneration,
    decimal RetirementContributions,
    IReadOnlyList<ZaIrregular> Irregular,
    int MedicalMembers,
    decimal MonthlyMedicalFees,
    decimal DirectivePercent,
    decimal DirectiveAmount,
    decimal ExtraPerPay,
    bool CasualExempt,
    ZaFinalPeriod? Final,
    decimal PeriodPortion = 1m);

/// <summary>Every figure a pay's PAYE came from, each rounded to cents.</summary>
/// <param name="Balance">Regular remuneration less the retirement deduction, never below zero.</param>
/// <param name="AnnualEquivalent">The balance times the pays in the year; on a final tax-period pay, the tax period's annual equivalent.</param>
/// <param name="AnnualTax">The tax on the annual equivalent.</param>
/// <param name="PeriodTax">The regular pay's tax for this pay, or the whole tax under a method other than the tables.</param>
/// <param name="IrregularTax">What the irregular pay adds, so that it and the period tax make up the tax before credits.</param>
/// <param name="MedicalCredit">The medical credit due for the pay, which only the tables method gives.</param>
/// <param name="MedicalCreditUsed">The part of the credit the tax left room for.</param>
/// <param name="Adjustment">What the final tax-period calculation changed PAYE by from the usual figure.</param>
/// <param name="Paye">The tax to take from the pay, the employee's extra included.</param>
public sealed record ZaPayeResult(
    decimal RetirementDeduction,
    decimal Balance,
    decimal AnnualEquivalent,
    decimal AnnualTax,
    decimal PeriodTax,
    decimal IrregularTax,
    decimal TaxBeforeCredits,
    decimal MedicalCredit,
    decimal AdditionalMedicalCredit,
    decimal MedicalCreditUsed,
    decimal AdditionalMedicalCreditUsed,
    decimal Adjustment,
    decimal Paye);

/// <summary>PAYE for one pay by SARS's statutory formula, which SARS accepts in place of its printed tables.</summary>
public static class ZaPaye
{
    public static ZaPayeResult Calculate(ZaPayeInput input, ZaIncomeTaxRates rates)
    {
        int periods = input.PeriodsInYear;
        decimal deduction = ZaRetirement.Deduction(input.RetirementContributions, input.Remuneration, periods, rates);
        decimal balance = Math.Max(0m, input.RegularRemuneration - deduction);

        if (input.Method != ZaTaxMethod.Tables)
        {
            decimal flat = Round(FlatTax(input, deduction, rates));
            return new ZaPayeResult(deduction, balance, 0m, 0m, flat, 0m, flat, 0m, 0m, 0m, 0m, 0m, flat + input.ExtraPerPay);
        }

        decimal portion = WholeOr(input.PeriodPortion);
        decimal annualEquivalent = AnnualEquivalent(balance, periods, portion);
        decimal annualTax = ZaIncomeTax.AnnualTax(annualEquivalent, input.Age, rates);
        decimal periodTax = annualTax / periods * portion;
        decimal taxBeforeCredits = Round(periodTax + IrregularTax(annualEquivalent, input.Irregular, periods, input.Age, rates));
        decimal shownPeriodTax = Round(periodTax);

        decimal credit = ZaMedicalCredits.PeriodCredit(input.MedicalMembers, periods, rates);
        decimal additional = ZaMedicalCredits.PeriodAdditionalCredit(input.Age, input.MedicalMembers, input.MonthlyMedicalFees, periods, rates);
        decimal room = Math.Max(0m, taxBeforeCredits);
        decimal creditUsed = Math.Min(room, credit);
        decimal additionalUsed = Math.Min(room - creditUsed, additional);
        decimal usual = room - creditUsed - additionalUsed;

        decimal paye = usual;
        if (input.Final is { } final)
        {
            (annualEquivalent, annualTax, decimal periodTotal) = FinalPeriodTax(final, periods, input.Age, rates);
            paye = Math.Max(0m, Round(periodTotal) - final.CreditsForPeriod - final.PayeAlreadyTaken);
        }

        return new ZaPayeResult(deduction, balance, Round(annualEquivalent), Round(annualTax), shownPeriodTax, taxBeforeCredits - shownPeriodTax,
            taxBeforeCredits, credit, additional, creditUsed, additionalUsed, paye - usual, paye + input.ExtraPerPay);
    }

    /// <summary>A pay's balance as a year's pay: SARS annualises a part period by its share of the period, so a joiner's first pay is taxed at the rate of a whole one.</summary>
    public static decimal AnnualEquivalent(decimal balance, int periodsInYear, decimal portion) => balance * periodsInYear / WholeOr(portion);

    /// <summary>The tax for a whole tax period: the regular balance annualised over the pays worked, plus the irregular pay on top, before credits.</summary>
    public static decimal TaxForPeriod(ZaFinalPeriod final, int periodsInYear, int age, ZaIncomeTaxRates rates) =>
        Round(FinalPeriodTax(final, periodsInYear, age, rates).Tax);

    /// <summary>How much more PAYE the earlier lines should have taken under new tables: positive is under-deducted, negative over-deducted.</summary>
    public static decimal Rework(IReadOnlyList<ZaTaxWorking> earlier, int age, ZaIncomeTaxRates newRates)
    {
        decimal difference = 0m;
        foreach (ZaTaxWorking line in earlier)
        {
            // A directive or a flat rate doesn't come from the tables, so new tables leave it as it was.
            if (line.Method != ZaTaxMethod.Tables || line.PeriodsInYear <= 0)
            {
                continue;
            }

            // A void's reversal holds its original's figures negated, and the tax isn't linear, so it takes back the original's own difference.
            difference += line.Remuneration < 0m ? -Reworked(Negated(line), age, newRates) : Reworked(line, age, newRates);
        }

        return difference;
    }

    private static decimal Reworked(ZaTaxWorking line, int age, ZaIncomeTaxRates newRates)
    {
        int periods = line.PeriodsInYear;
        decimal portion = WholeOr(line.PeriodPortion ?? 1m);
        decimal regularTax = ZaIncomeTax.AnnualTax(AnnualEquivalent(line.Balance, periods, portion), age, newRates) / periods * portion;

        // The working keeps one irregular total and can't tell a bonus from pay spread over periods, so that part keeps the tax it was worked with.
        decimal reworked = Math.Max(0m, Round(regularTax + line.IrregularTax) - line.MedicalCredit - line.AdditionalMedicalCredit);

        // The PAYE the line took on the tables, leaving out any extra the employee asked for, which new tables don't change.
        decimal taken = line.TaxBeforeCredits - line.MedicalCreditUsed - line.AdditionalMedicalCreditUsed + line.Adjustment;
        return reworked - taken;
    }

    private static ZaTaxWorking Negated(ZaTaxWorking line) => line with
    {
        Balance = -line.Balance,
        IrregularTax = -line.IrregularTax,
        TaxBeforeCredits = -line.TaxBeforeCredits,
        MedicalCredit = -line.MedicalCredit,
        AdditionalMedicalCredit = -line.AdditionalMedicalCredit,
        MedicalCreditUsed = -line.MedicalCreditUsed,
        AdditionalMedicalCreditUsed = -line.AdditionalMedicalCreditUsed,
        Adjustment = -line.Adjustment,
    };

    private static decimal FlatTax(ZaPayeInput input, decimal deduction, ZaIncomeTaxRates rates) => input.Method switch
    {
        ZaTaxMethod.Casual => input.CasualExempt ? 0m : rates.CasualRate * Math.Max(0m, input.Remuneration - deduction),

        // SARS has a directive's percentage applied to pay before any deduction.
        ZaTaxMethod.DirectivePercent => input.DirectivePercent / 100m * input.Remuneration,
        ZaTaxMethod.DirectiveAmount => input.DirectiveAmount,
        ZaTaxMethod.NonResidentDirector => rates.NonResidentDirectorRate * input.Remuneration,
        _ => throw new ArgumentOutOfRangeException(nameof(input), input.Method, null),
    };

    /// <summary>Annual payments by the bonus method and pay for several periods by the spread method, each on top of the regular pay alone.</summary>
    private static decimal IrregularTax(decimal annualEquivalent, IReadOnlyList<ZaIrregular> items, int periods, int age, ZaIncomeTaxRates rates)
    {
        decimal annualPayments = items.Where(i => i.Kind == ZaIrregularKind.Annual).Sum(i => i.Amount);
        decimal tax = BonusTax(annualEquivalent, annualPayments, age, rates);
        decimal regularTax = ZaIncomeTax.AnnualTax(annualEquivalent, age, rates);
        foreach (ZaIrregular item in items.Where(i => i.Kind == ZaIrregularKind.Spread))
        {
            int covers = Math.Max(1, item.CoversPeriods);
            decimal spreadTax = ZaIncomeTax.AnnualTax(annualEquivalent + item.Amount * periods / covers, age, rates);
            tax += covers * (spreadTax - regularTax) / periods;
        }

        return tax;
    }

    private static decimal BonusTax(decimal annualEquivalent, decimal payments, int age, ZaIncomeTaxRates rates) =>
        ZaIncomeTax.AnnualTax(annualEquivalent + payments, age, rates) - ZaIncomeTax.AnnualTax(annualEquivalent, age, rates);

    private static (decimal AnnualEquivalent, decimal AnnualTax, decimal Tax) FinalPeriodTax(ZaFinalPeriod final, int periodsInYear, int age, ZaIncomeTaxRates rates)
    {
        decimal worked = final.PeriodsWorked > 0m ? final.PeriodsWorked : 1m;
        decimal annualEquivalent = final.RegularBalanceForPeriod * periodsInYear / worked;
        decimal annualTax = ZaIncomeTax.AnnualTax(annualEquivalent, age, rates);
        decimal tax = annualTax * worked / periodsInYear + BonusTax(annualEquivalent, final.AnnualPaymentsForPeriod.Sum(), age, rates);
        return (annualEquivalent, annualTax, tax);
    }

    // A final pay for the days after the last day has no share of a period, and the whole tax period's calculation sets its tax, so it is worked as a whole period.
    private static decimal WholeOr(decimal portion) => portion is > 0m and < 1m ? portion : 1m;

    private static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
}
