using System.Globalization;

namespace ArgoBooks.Core.Services.Payroll.Za;

/// <summary>The English "Worth knowing" sentences the South African pay engine gives, with their figures in {0}, {1} and so on, for the pay run window to translate.</summary>
public static class ZaPayNotes
{
    // Each pronoun has its own sentence because the SA ID number records whether its holder is a woman or a man, and anyone else gets "their".
    public const string BonusHer = "{0}: her R{1} bonus is taxed as a once-a-year payment, R{2} of tax.";
    public const string BonusHis = "{0}: his R{1} bonus is taxed as a once-a-year payment, R{2} of tax.";
    public const string BonusTheir = "{0}: their R{1} bonus is taxed as a once-a-year payment, R{2} of tax.";

    public const string OvertimeHer = "{0}: {1} overtime hours at {2} times her normal rate, R{3}.";
    public const string OvertimeHis = "{0}: {1} overtime hours at {2} times his normal rate, R{3}.";
    public const string OvertimeTheir = "{0}: {1} overtime hours at {2} times their normal rate, R{3}.";
    public const string OneOvertimeHourHer = "{0}: {1} overtime hour at {2} times her normal rate, R{3}.";
    public const string OneOvertimeHourHis = "{0}: {1} overtime hour at {2} times his normal rate, R{3}.";
    public const string OneOvertimeHourTheir = "{0}: {1} overtime hour at {2} times their normal rate, R{3}.";

    public const string InterestFreeLoanHer = "{0}: her interest-free loan of R{1} is a taxable benefit of R{2} at the {3}% official rate.";
    public const string InterestFreeLoanHis = "{0}: his interest-free loan of R{1} is a taxable benefit of R{2} at the {3}% official rate.";
    public const string InterestFreeLoanTheir = "{0}: their interest-free loan of R{1} is a taxable benefit of R{2} at the {3}% official rate.";
    public const string LowInterestLoanHer = "{0}: her low-interest loan of R{1} is a taxable benefit of R{2} at the {3}% official rate.";
    public const string LowInterestLoanHis = "{0}: his low-interest loan of R{1} is a taxable benefit of R{2} at the {3}% official rate.";
    public const string LowInterestLoanTheir = "{0}: their low-interest loan of R{1} is a taxable benefit of R{2} at the {3}% official rate.";

    /// <summary>The run's sentence for two or more people whose pay reaches UIF's monthly ceiling: the most UIF a month, the count and the ceiling.</summary>
    public const string UifCeiling = "UIF stops at R{0} each for {1} people paid over R{2}.";

    /// <summary>One line's sentence when its pay reaches the ceiling: the most UIF a month, the name and the ceiling.</summary>
    public const string UifCeilingOne = "UIF stops at R{0} each for {1}, who is paid over R{2}.";

    public const string UnderUifHours = "{0} works fewer than {1} hours a month, so there's no UIF.";

    public const string BelowNationalMinimum = "{0} is paid R{1} an hour, under the R{2} national minimum wage.";
    public const string BelowPublicWorksMinimum = "{0} is paid R{1} an hour, under the R{2} public works minimum wage.";
    public const string BelowOwnMinimum = "{0} is paid R{1} an hour, under the R{2} minimum wage you entered.";

    public const string FinalPeriodMore = "{0}'s PAYE is the year's final figure: R{1} more to settle the tax year.";
    public const string FinalPeriodLess = "{0}'s PAYE is the year's final figure: R{1} less to settle the tax year.";

    /// <summary>The tax year whose tables are missing and the tax year whose tables the pay uses instead, both as SARS writes them, such as 2027/28.</summary>
    public const string CarriedForward =
        "SARS's {0} tables aren't in Argo Books yet, so this pay run uses the {1} tables. Argo Books corrects the tax on a later pay once they arrive.";

    public const string LateTablesRefund = "{0}: the new tables mean R{1} less tax so far this year, given back on this pay.";
    public const string LateTablesPartRefund = "{0}: the new tables mean R{1} less tax so far this year. R{2} is given back on this pay and the rest on later pays.";
    public const string LateTablesMore = "{0}: the new tables mean R{1} more tax so far this year, so R{2} more is taken on this pay.";

    /// <summary>The run's one UIF ceiling sentence from its lines' own, naming the person when only one pay reaches the ceiling.</summary>
    public static ZaPayNote? UifCeilingForRun(IEnumerable<ZaPayNote> lineNotes)
    {
        List<ZaPayNote> capped = lineNotes.Where(n => n.Format == UifCeilingOne).ToList();
        return capped.Count switch
        {
            0 => null,
            1 => capped[0],
            _ => new ZaPayNote(UifCeiling, [capped[0].Args[0], capped.Count.ToString(CultureInfo.InvariantCulture), capped[0].Args[2]]),
        };
    }
}

/// <summary>Why the pay engine can't work out a pay, each the whole message of the <see cref="ZaPayrollNotSupportedException"/> it throws, so the window can translate it.</summary>
public static class ZaPayRefusals
{
    public const string TwiceMonthly = ZaTaxYear.NoTwiceMonthlyTables;
    public const string NoRates = "Argo Books doesn't have South Africa's payroll rates for this pay date yet.";
    public const string MissingFigure = "Argo Books doesn't have one of SARS's figures this pay needs for its pay date yet.";
    public const string MissingFund = "An employee belongs to a fund that isn't in payroll setup any more. Add the fund back, or take it off the employee.";
    public const string NoKilometreRate = "Argo Books doesn't have SARS's rate a kilometre for this tax year.";
    public const string NoCompanyCarRates = "Argo Books doesn't have SARS's company car rates for this tax year.";
    public const string NoFirstFortnightlyPayDay = "Fortnightly pay needs the first fortnightly pay day in payroll setup.";

    internal static bool IsRefusal(string message) =>
        message is TwiceMonthly or NoRates or MissingFigure or MissingFund or NoKilometreRate or NoCompanyCarRates or NoFirstFortnightlyPayDay;
}

/// <summary>The English names the pay engine gives the items and recoveries on a line, stored in English and translated on screen.</summary>
public static class ZaPayItemNames
{
    public const string Salary = "Salary";
    public const string Wages = "Wages";
    public const string Overtime = "Overtime";
    public const string Sunday = "Sunday pay";
    public const string PublicHoliday = "Public holiday pay";
    public const string DaysWithoutPay = "Days without pay";
    public const string LeavePay = "Leave pay";
    public const string Commission = "Commission";
    public const string Bonus = "Bonus";
    public const string BackPay = "Back pay";
    public const string Advance = "Advance";
    public const string OtherPay = "Other pay";
    public const string OtherNotTaxable = "Other pay, not taxable";
    public const string TravelAllowance = "Travel allowance";
    public const string CellPhoneAllowance = "Cell phone allowance";
    public const string OtherAllowance = "Allowance";
    public const string NotTaxableAllowance = "Allowance, not taxable";
    public const string KilometrePay = "Kilometre pay";
    public const string KilometrePayTaxed = "Kilometre pay above SARS's rate";
    public const string LoanBenefit = "Staff loan benefit";
    public const string CarBenefit = "Company car";
    public const string MedicalBenefit = "Medical aid paid by the business";
    public const string PensionBenefit = "Pension fund paid by the business";
    public const string ProvidentBenefit = "Provident fund paid by the business";
    public const string AnnuityBenefit = "Retirement annuity paid by the business";
    public const string CouncilBenefit = "Union or council paid by the business";
    public const string LeavePayout = "Unused leave paid out";
    public const string Severance = "Severance pay";
    public const string LoanRepayment = "Staff loan repayment";
}
