using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;

namespace ArgoBooks.Core.Services.Payroll.Ie;

/// <summary>The Irish review notes the engine raises itself, the run's own checks, and every note kind's English sentence, whose {0} is the name, {1} the amount and {2} the date.</summary>
public static class IeEngineNotes
{
    /// <summary>{1} the cut-off this pay got, {3} the standard rate, {4} the higher rate, {5} the emergency USC rate.</summary>
    public const string EmergencyCutOffSentence = "{0} has no RPN, so this pay is on emergency tax: {3}% on the first €{1} and {4}% after, no tax credits, and USC at {5}%. A cumulative RPN refunds the difference in the pay after it arrives.";

    /// <summary>{4} the higher rate, {5} the emergency USC rate.</summary>
    public const string EmergencyAllHigherSentence = "{0} has no RPN, so this pay is on emergency tax: {4}% on all of it, no tax credits, and USC at {5}%. A cumulative RPN refunds the difference in the pay after it arrives.";

    /// <summary>{4} the higher rate, {5} the emergency USC rate.</summary>
    public const string EmergencyNoPpsnSentence = "{0} has no PPSN, so this pay is on emergency tax: {4}% on all of it, no tax credits, and USC at {5}%. Add the PPSN in the employee window once they have it.";

    /// <summary>{1} the cut-off this pay got, {3} the standard rate, {4} the higher rate, {5} the emergency USC rate.</summary>
    public const string EmergencyRpnCutOffSentence = "Revenue's RPN puts {0} on emergency tax: {3}% on the first €{1} and {4}% after, no tax credits, and USC at {5}%.";

    /// <summary>{4} the higher rate, {5} the emergency USC rate.</summary>
    public const string EmergencyRpnAllHigherSentence = "Revenue's RPN puts {0} on emergency tax: {4}% on all of this pay, no tax credits, and USC at {5}%.";

    /// <summary>{1} the Class S rate.</summary>
    public const string ClassSDirectorSentence = "{0} is a proprietary director on PRSI Class S: {1}% from their pay and nothing from you.";

    /// <summary>{2} the pay date.</summary>
    public const string SendByPayDateSentence = "Send this pay run to Revenue on or before {2}.";

    /// <summary>{1} the income tax and USC refunded.</summary>
    public const string TaxRefundSentence = "{0} gets €{1} of tax and USC back in this pay, from the figures on their latest RPN.";

    /// <summary>{1} the pay over the step, {3} the step, {4} the higher employer rate, {5} the lower one.</summary>
    public const string EmployerPrsiStepWeeklySentence = "{0} earns €{1} over €{3} a week, so your PRSI on all of their pay is {4}%, not {5}%.";

    public const string EmployerPrsiStepFortnightlySentence = "{0} earns €{1} over €{3} a fortnight, so your PRSI on all of their pay is {4}%, not {5}%.";

    public const string EmployerPrsiStepFourWeeklySentence = "{0} earns €{1} over €{3} for the four weeks, so your PRSI on all of their pay is {4}%, not {5}%.";

    public const string EmployerPrsiStepMonthlySentence = "{0} earns €{1} over €{3} a month, so your PRSI on all of their pay is {4}%, not {5}%.";

    public const string Week53WeeklySentence = "This is week 53: everyone gets an extra week's credits and cut-off on the week 1 basis.";

    public const string Week53FortnightlySentence = "This is the year's 27th fortnightly pay day: everyone gets an extra fortnight's credits and cut-off on the week 1 basis.";

    public const string Week53FourWeeklySentence = "This is the year's 14th four-weekly pay day: everyone gets an extra four weeks' credits and cut-off on the week 1 basis.";

    /// <summary>{3} the employee rate, {4} the lower employer rate, {5} the higher one.</summary>
    public const string PrsiRateChangeSentence = "New PRSI rates apply from this pay: {3}% from employees, and {4}% from you, or {5}% on pay over the step.";

    /// <summary>{1} the hourly minimum for the employee's age.</summary>
    public const string BelowMinimumWageSentence = "{0}'s pay is below the minimum wage of €{1} an hour for their age.";

    /// <summary>{1} the run's contributions, {3} the time they are due by.</summary>
    public const string MyFutureFundTodaySentence = "Upload the MyFutureFund file and pay €{1} by {3} today.";

    /// <summary>{1} the run's contributions, {2} the pay date, {3} the time they are due by.</summary>
    public const string MyFutureFundOnDateSentence = "Upload the MyFutureFund file and pay €{1} by {3} on {2}.";

    /// <summary>{1} the sick days this year with this pay.</summary>
    public const string SickPayOverFiveDaysSentence = "{0} has {1} sick days this year with this pay, more than statutory sick pay covers. Pay the extra days only if their contract gives them.";

    /// <summary>{2} the day 13 weeks' service is reached.</summary>
    public const string SickPayBeforeThirteenWeeksSentence = "{0} reaches 13 weeks' service on {2}, so statutory sick pay isn't due for sick days before then.";

    /// <summary>{2} the day the RPN was imported.</summary>
    public const string StaleRpnSentence = "Import RPNs again: {0}'s RPN is from {2}.";

    public const string NoEmployerNumberSentence = "Enter your employer registration number in Payroll setup before approving.";

    public const string BadPpsnCheckLetterSentence = "{0}'s PPSN has the wrong check letter. Correct it in the employee window before approving.";

    /// <summary>{1} the RPN's tax year, {3} the pay's.</summary>
    public const string RpnTaxYearMismatchSentence = "{0}'s RPN is for {1}, not {3}. Import their RPN for {3} before approving.";

    public const string GrossBelowPayForIncomeTaxSentence = "{0}'s gross pay is below their pay for income tax, which Revenue refuses.";

    public const string GrossBelowPayForUscSentence = "{0}'s gross pay is below their pay for USC, which Revenue refuses.";

    public const string UscPayBelowTaxPaySentence = "{0}'s pay for USC is below their pay for income tax, which Revenue refuses.";

    public const string EmergencyWithNoTaxSentence = "{0} is on emergency tax but this pay has no income tax, which Revenue refuses.";

    /// <summary>{1} the USC charged.</summary>
    public const string UscOnExemptEmployeeSentence = "{0} is exempt from USC on their RPN, but this pay charges €{1} of USC, which Revenue refuses.";

    public const string MissingEmploymentIdSentence = "{0} has no Employment ID. Add one in the employee window before approving.";

    public const string RepeatedLineSentence = "{0} is in this pay run more than once. Remove the extra line before approving.";

    /// <summary>{2} the enrolment date.</summary>
    public const string NewEnrolmentSentence = "Tell {0} in writing that they were enrolled in MyFutureFund on {2}. The welcome letter is in the portal's secure mailbox.";

    public const string UnderSixteenClassMSentence = "{0} is under 16, so this pay is on PRSI Class M: nothing from them or from you.";

    /// <summary>{2} the cessation date on the RPN.</summary>
    public const string RpnCeasedSentence = "{0}'s RPN says this employment ended on {2}. Check the start and leave dates with Revenue.";

    /// <summary>{2} the day of the last AEPN.</summary>
    public const string StaleAepnSentence = "Import the AEPN again before paying: the last one is from {2}.";

    public const string NoAepnSentence = "Import the AEPN from the MyFutureFund portal before paying, so Argo Books knows who is enrolled.";

    /// <summary>{1} the overtime hours.</summary>
    public const string OvertimeWithoutRateSentence = "{0} has {1} overtime hours but no overtime rate or contracted hours to pay them at. Add one in the employee window.";

    /// <summary>A worked-out line's notes the components don't raise, from the RPN it was given (any tax year) and the pay at the frequency's own PRSI bands.</summary>
    public static List<IeNote> ForLine(Employee employee, IePayLine line, IeRpn? given, IePrsiResult prsi, decimal periodPrsiPay, bool secondRun,
        IeAepnEntry? aepn, DateTime? previousPayDate, DateTime periodStart, DateTime payDate, IePayrollRateTable rates)
    {
        string id = employee.Id;
        IeEmployee ie = employee.Ie ?? new IeEmployee();
        var notes = new List<IeNote>();

        if (line.Basis == IeTaxBasis.Emergency)
            notes.Add(new IeNote(IeNoteKind.EmergencyTax, id, Blocks: false, Amount: line.Tax.CumulativeCutOff, Detail: line.EmergencyReason?.ToString()));
        if (given != null && given.TaxYear != line.TaxYear)
            notes.Add(new IeNote(IeNoteKind.RpnTaxYearMismatch, id, Blocks: true, Amount: given.TaxYear, Detail: line.TaxYear.ToString(CultureInfo.InvariantCulture)));
        if (line.Rpn?.EmploymentCessationDate is { } ceased && ceased.Date < payDate.Date)
            notes.Add(new IeNote(IeNoteKind.RpnCeased, id, Blocks: false, Date: ceased.Date));
        if (!string.IsNullOrWhiteSpace(ie.Ppsn) && !IeIds.IsPpsn(ie.Ppsn))
            notes.Add(new IeNote(IeNoteKind.BadPpsnCheckLetter, id, Blocks: true));
        if (!IeIds.IsEmploymentId(ie.EmploymentId) && string.IsNullOrWhiteSpace(ie.EmployerReference))
            notes.Add(new IeNote(IeNoteKind.MissingEmploymentId, id, Blocks: true));

        if (prsi.Working is { Class: IePrsiClass.S, Exempt: false })
            notes.Add(new IeNote(IeNoteKind.ClassSDirector, id, Blocks: false, Amount: prsi.RatePeriod.ClassSEmployeePercent));
        if (prsi.UnderAge)
            notes.Add(new IeNote(IeNoteKind.UnderSixteenClassM, id, Blocks: false));
        if (!secondRun && prsi.OverEmployerStep && StepCliff(rates, line.Frequency, payDate, periodPrsiPay) is { } over)
            notes.Add(new IeNote(IeNoteKind.EmployerPrsiStep, id, Blocks: false, Amount: over));

        decimal refund = -(Math.Min(0m, line.Tax.Tax) + Math.Min(0m, line.Usc.Usc));
        if (refund > 0m)
            notes.Add(new IeNote(IeNoteKind.TaxRefund, id, Blocks: false, Amount: refund));

        if (line.GrossPay < line.PayForIncomeTax)
            notes.Add(new IeNote(IeNoteKind.GrossBelowPayForIncomeTax, id, Blocks: true));
        if (line.GrossPay < line.PayForUsc)
            notes.Add(new IeNote(IeNoteKind.GrossBelowPayForUsc, id, Blocks: true));
        if (line.PayForUsc < line.PayForIncomeTax)
            notes.Add(new IeNote(IeNoteKind.UscPayBelowTaxPay, id, Blocks: true));
        if (line.Basis == IeTaxBasis.Emergency && line.PayForIncomeTax > 0m && line.Tax.Tax <= 0m)
            notes.Add(new IeNote(IeNoteKind.EmergencyWithNoTax, id, Blocks: true));
        if (line.Rpn?.UscStatus == IeUscStatus.Exempt && line.Usc.Usc > 0m)
            notes.Add(new IeNote(IeNoteKind.UscOnExemptEmployee, id, Blocks: true, Amount: line.Usc.Usc));

        // An enrolment dated before the last pay was already told about with that pay.
        if (line.MyFutureFund != null && aepn?.EnrolmentDate is { } enrolled && enrolled.Date > (previousPayDate?.Date ?? periodStart.Date.AddDays(-1)))
            notes.Add(new IeNote(IeNoteKind.NewEnrolment, id, Blocks: false, Date: enrolled.Date));

        return notes;
    }

    /// <summary>The run's own notes: the employer number, repeated lines, RPNs older than the last import, the AEPN's age, the deadlines, week 53 and a PRSI rate change.</summary>
    public static List<IeNote> RunNotes(CompanyData data, PayRun run, IePayrollRateTable rates)
    {
        var notes = new List<IeNote>();
        IePayrollSetup setup = data.Settings.Company.IePayroll ?? new IePayrollSetup();
        List<IePayLine> lines = [.. run.Lines.Select(l => l.Ie).OfType<IePayLine>()];
        PayFrequency? frequency = lines.Count > 0 ? lines[0].Frequency : null;
        int taxYear = lines.Select(l => l.TaxYear).FirstOrDefault(y => y > 0, run.PayDate.Year);

        if (!IeIds.IsEmployerNumber(setup.EmployerRegistrationNumber))
            notes.Add(new IeNote(IeNoteKind.NoEmployerNumber, string.Empty, Blocks: true));

        foreach (IGrouping<string, PayRunLine> repeated in run.Lines.GroupBy(l => l.EmployeeId).Where(g => g.Count() > 1))
            notes.Add(new IeNote(IeNoteKind.RepeatedLine, repeated.Key, Blocks: true));

        DateTime? lastImport = data.Employees.SelectMany(e => new[] { e.Ie?.Rpn, e.Ie?.PreviousRpn }).OfType<IeRpn>().Where(r => r.TaxYear == taxYear).Select(r => (DateTime?)r.ImportedAt)
            .Concat((data.IePayrollFilings?.RpnImports ?? []).Where(i => i.TaxYear == taxYear).Select(i => (DateTime?)i.ImportedAt))
            .Max();
        foreach (PayRunLine line in run.Lines)
        {
            if (line.Ie?.Rpn is { } used && lastImport is { } last && used.ImportedAt.Date < last.Date)
                notes.Add(new IeNote(IeNoteKind.StaleRpn, line.EmployeeId, Blocks: true, Date: used.ImportedAt));
        }

        if (AepnNote(data, run, rates) is { } aepn)
            notes.Add(aepn);

        notes.Add(new IeNote(IeNoteKind.SendByPayDate, string.Empty, Blocks: false, Date: run.PayDate.Date));

        if (lines.Any(l => l.IsWeek53))
            notes.Add(new IeNote(IeNoteKind.Week53, string.Empty, Blocks: false));

        if (frequency is { } f && rates.Prsi.RatePeriodOn(run.PayDate) is { } ratePeriod
            && rates.Prsi.RatePeriods.OrderBy(p => p.From).FirstOrDefault() is { } first && ratePeriod.Id != first.Id
            && !data.PayRuns.Any(r => r.Id != run.Id && r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId)
                                      && r.PayDate.Date >= ratePeriod.From.Date && r.PayDate.Date <= run.PayDate.Date
                                      && r.Lines.Any(l => l.Ie?.Frequency == f)))
            notes.Add(new IeNote(IeNoteKind.PrsiRateChange, string.Empty, Blocks: false, Date: ratePeriod.From.Date, Detail: ratePeriod.Id));

        decimal mff = lines.Sum(l => l.MyFutureFund is { } m ? m.Employee + m.Employer : 0m);
        if (mff > 0m)
            notes.Add(new IeNote(IeNoteKind.MyFutureFundDeadline, string.Empty, Blocks: false, Amount: mff, Date: MyFutureFundDue(run.PayDate, rates)));

        return notes;
    }

    /// <summary>The moment the run's MyFutureFund file and payment are due: the edition's time on the pay date, 18:30 in 2027.</summary>
    public static DateTime MyFutureFundDue(DateTime payDate, IePayrollRateTable rates) => payDate.Date + rates.MyFutureFund.PayDateDeadline;

    /// <summary>The employer PRSI step for the frequency and the two employer rates on either side of it, at the rates in force on the pay date.</summary>
    public static (decimal Step, decimal HighPercent, decimal LowPercent) EmployerStep(IePayrollRateTable rates, PayFrequency frequency, DateTime payDate)
    {
        IePrsiRatePeriod? period = rates.Prsi.RatePeriodOn(payDate);
        return (rates.Prsi.For(frequency)?.EmployerStep ?? 0m, period?.ClassAEmployerHighPercent ?? 0m, period?.ClassAEmployerLowPercent ?? 0m);
    }

    /// <summary>The English sentence for any Irish note, the components' included; the MyFutureFund deadline reads "today" when its date is the given day.</summary>
    public static string Sentence(IeNote note, PayFrequency frequency, DateTime? today = null) => note.Kind switch
    {
        IeNoteKind.EmergencyTax => EmergencySentence(note),
        IeNoteKind.ClassSDirector => ClassSDirectorSentence,
        IeNoteKind.CompanyCarNotionalPay => IeBenefits.CarSentence,
        IeNoteKind.NewLpt => IeLpt.Sentence(note, frequency),
        IeNoteKind.SendByPayDate => SendByPayDateSentence,
        IeNoteKind.TaxRefund => TaxRefundSentence,
        IeNoteKind.EmployerPrsiStep => frequency switch
        {
            PayFrequency.Weekly => EmployerPrsiStepWeeklySentence,
            PayFrequency.Biweekly => EmployerPrsiStepFortnightlySentence,
            PayFrequency.FourWeekly => EmployerPrsiStepFourWeeklySentence,
            _ => EmployerPrsiStepMonthlySentence,
        },
        IeNoteKind.Week53 => frequency switch
        {
            PayFrequency.Biweekly => Week53FortnightlySentence,
            PayFrequency.FourWeekly => Week53FourWeeklySentence,
            _ => Week53WeeklySentence,
        },
        IeNoteKind.PrsiRateChange => PrsiRateChangeSentence,
        IeNoteKind.BelowMinimumWage => BelowMinimumWageSentence,
        IeNoteKind.MyFutureFundDeadline => today?.Date == note.Date?.Date ? MyFutureFundTodaySentence : MyFutureFundOnDateSentence,
        IeNoteKind.SickPayOverFiveDays => SickPayOverFiveDaysSentence,
        IeNoteKind.SickPayBeforeThirteenWeeks => SickPayBeforeThirteenWeeksSentence,
        IeNoteKind.StaleRpn => StaleRpnSentence,
        IeNoteKind.NoEmployerNumber => NoEmployerNumberSentence,
        IeNoteKind.BadPpsnCheckLetter => BadPpsnCheckLetterSentence,
        IeNoteKind.RpnTaxYearMismatch => RpnTaxYearMismatchSentence,
        IeNoteKind.NegativeNetPay => IeNetPay.NegativeSentence,
        IeNoteKind.GrossBelowPayForIncomeTax => GrossBelowPayForIncomeTaxSentence,
        IeNoteKind.GrossBelowPayForUsc => GrossBelowPayForUscSentence,
        IeNoteKind.UscPayBelowTaxPay => UscPayBelowTaxPaySentence,
        IeNoteKind.EmergencyWithNoTax => EmergencyWithNoTaxSentence,
        IeNoteKind.UscOnExemptEmployee => UscOnExemptEmployeeSentence,
        IeNoteKind.MissingEmploymentId => MissingEmploymentIdSentence,
        IeNoteKind.RepeatedLine => RepeatedLineSentence,
        IeNoteKind.NewEnrolment => NewEnrolmentSentence,
        IeNoteKind.BenefitShortfall => IeNetPay.BenefitShortfallSentence,
        IeNoteKind.OwedBecomesBenefit => IeBenefits.OwedBecomesBenefitSentence,
        IeNoteKind.MyFutureFundShortfall => IeNetPay.MyFutureFundShortfallSentence,
        IeNoteKind.UnderSixteenClassM => UnderSixteenClassMSentence,
        IeNoteKind.PensionOverReliefLimit => IePensions.OverLimitSentence,
        IeNoteKind.SmallBenefitTaxed => IeBenefits.SmallBenefitSentence(note),
        IeNoteKind.RpnCeased => RpnCeasedSentence,
        IeNoteKind.StaleAepn => note.Date == null ? NoAepnSentence : StaleAepnSentence,
        IeNoteKind.OvertimeWithoutRate => OvertimeWithoutRateSentence,
        _ => string.Empty,
    };

    /// <summary>The values for a note's sentence, formatted for the culture: the name, the amount to the cent, the date, and the figures from the edition some sentences take.</summary>
    public static object[] Arguments(IeNote note, string employeeName, IePayrollRateTable rates, PayFrequency frequency, DateTime payDate, IFormatProvider? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        string amount = note.Amount.ToString("N2", culture);
        string date = note.Date?.ToString("dddd d MMMM", culture) ?? string.Empty;
        object[] Values(params object[] extra) => [employeeName, amount, date, .. extra];
        string Percent(decimal value) => value.ToString("0.##", culture);

        switch (note.Kind)
        {
            case IeNoteKind.EmergencyTax:
                return Values(Percent(rates.IncomeTax.StandardRatePercent), Percent(rates.IncomeTax.HigherRatePercent), Percent(rates.Usc.EmergencyPercent));
            case IeNoteKind.ClassSDirector:
                return [employeeName, Percent(note.Amount), date];
            case IeNoteKind.EmployerPrsiStep:
            {
                (decimal step, decimal high, decimal low) = EmployerStep(rates, frequency, payDate);
                return Values(step.ToString("N0", culture), Percent(high), Percent(low));
            }
            case IeNoteKind.PrsiRateChange when rates.Prsi.RatePeriodOn(payDate) is { } period:
                return Values(Percent(period.ClassAEmployeePercent), Percent(period.ClassAEmployerLowPercent), Percent(period.ClassAEmployerHighPercent));
            case IeNoteKind.MyFutureFundDeadline:
                return Values(note.Date?.ToString("HH:mm", culture) ?? string.Empty);
            case IeNoteKind.SickPayOverFiveDays:
                return [employeeName, note.Amount.ToString("0.#", culture), date];
            case IeNoteKind.RpnTaxYearMismatch:
                return [employeeName, note.Amount.ToString("0", culture), date, note.Detail ?? string.Empty];
            case IeNoteKind.SmallBenefitTaxed:
                return Values(note.Detail == nameof(IeSmallBenefitReason.AfterFifth)
                    ? rates.Benefits.SmallBenefitsMaxCount.ToString(culture)
                    : rates.Benefits.SmallBenefitsMaxTotal.ToString("N0", culture));
            default:
                return Values();
        }
    }

    private static string EmergencySentence(IeNote note)
    {
        bool cutOff = note.Amount > 0m;
        return note.Detail switch
        {
            nameof(IeEmergencyReason.NoPpsn) => EmergencyNoPpsnSentence,
            nameof(IeEmergencyReason.EmergencyRpn) => cutOff ? EmergencyRpnCutOffSentence : EmergencyRpnAllHigherSentence,
            _ => cutOff ? EmergencyCutOffSentence : EmergencyAllHigherSentence,
        };
    }

    // The note is worth showing only when pay just over the step costs the business more in PRSI than the pay over it.
    private static decimal? StepCliff(IePayrollRateTable rates, PayFrequency frequency, DateTime payDate, decimal pay)
    {
        (decimal step, decimal high, decimal low) = EmployerStep(rates, frequency, payDate);
        decimal over = pay - step;
        decimal extraCost = Math.Round(pay * (high - low) / 100m, 2, MidpointRounding.AwayFromZero);
        return over > 0m && over < extraCost ? over : null;
    }

    // Anyone on the AEPN, or with no pension through payroll that would exempt them, might be enrolled, so the run needs an AEPN from on or after its pay date.
    private static IeNote? AepnNote(CompanyData data, PayRun run, IePayrollRateTable rates)
    {
        bool mightBeEnrolled = run.Lines
            .Select(l => data.Employees.FirstOrDefault(e => e.Id == l.EmployeeId))
            .OfType<Employee>()
            .Any(e => e.Ie?.Aepn != null || (e.Ie != null && !e.Ie.Pensions.Any(p => InForce(p, run.PayDate)) && InAgeRange(e.Ie.DateOfBirth, run.PayDate, rates.MyFutureFund)));
        if (!mightBeEnrolled)
            return null;

        DateTime? last = data.Employees.Select(e => e.Ie?.Aepn?.DownloadedAt)
            .Concat((data.IePayrollFilings?.AepnImports ?? []).Select(i => (DateTime?)i.ImportedAt))
            .Max();
        return last is { } on && on.Date >= run.PayDate.Date ? null : new IeNote(IeNoteKind.StaleAepn, string.Empty, Blocks: false, Date: last);
    }

    private static bool InForce(IePension pension, DateTime payDate) =>
        (pension.From is not { } from || from.Date <= payDate.Date) && (pension.To is not { } to || to.Date >= payDate.Date);

    private static bool InAgeRange(DateTime? dateOfBirth, DateTime payDate, IeMyFutureFundRates rates)
    {
        if (dateOfBirth is not { } born || rates.MaximumAge <= 0)
            return true;
        int age = IeMinimumWage.Age(born, payDate);
        return age >= rates.MinimumAge && age <= rates.MaximumAge;
    }
}
