using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>The Tax tab: how PAYE is worked out, a directive, extra tax, and the grey card with a pay's tax worked out from the form.</summary>
public partial class ZaEmployeeModalViewModel
{
    [ObservableProperty]
    private IReadOnlyList<ZaChoice<ZaTaxMethod>> _taxMethods = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirective), nameof(IsDirectivePercent), nameof(IsDirectiveAmount), nameof(IsCasual), nameof(IsNonResidentDirector))]
    private int _taxMethodIndex;

    public bool IsDirective => TaxMethod is ZaTaxMethod.DirectivePercent or ZaTaxMethod.DirectiveAmount;

    public bool IsDirectivePercent => TaxMethod == ZaTaxMethod.DirectivePercent;

    public bool IsDirectiveAmount => TaxMethod == ZaTaxMethod.DirectiveAmount;

    public bool IsCasual => TaxMethod == ZaTaxMethod.Casual;

    public bool IsNonResidentDirector => TaxMethod == ZaTaxMethod.NonResidentDirector;

    [ObservableProperty]
    private string _extraTax = string.Empty;

    [ObservableProperty]
    private string _extraTaxLabel = string.Empty;

    [ObservableProperty]
    private string _extraTaxError = string.Empty;

    [ObservableProperty]
    private string _directiveNumber = string.Empty;

    [ObservableProperty]
    private string _directivePercent = string.Empty;

    [ObservableProperty]
    private string _directiveAmount = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<ZaChoice<int>> _directiveYears = [];

    [ObservableProperty]
    private int _directiveYearIndex;

    [ObservableProperty]
    private string _directiveError = string.Empty;

    [ObservableProperty]
    private string _casualQuestion = string.Empty;

    [ObservableProperty]
    private string _nonResidentNote = string.Empty;

    [ObservableProperty]
    private string _taxCardTitle = string.Empty;

    public ObservableCollection<ZaTaxLine> TaxCardLines { get; } = [];

    [ObservableProperty]
    private string _taxCardNote = string.Empty;

    private ZaTaxMethod TaxMethod => Pick(TaxMethods, TaxMethodIndex, ZaTaxMethod.Tables);

    private void LoadTax(ZaEmployee za)
    {
        ZaIncomeTaxRates? rates = Rates?.IncomeTax;
        string casual = ZaPayText.Percent(rates?.CasualRate ?? 0.25m);
        string director = ZaPayText.Percent(rates?.NonResidentDirectorRate ?? 0.25m);
        TaxMethods =
        [
            new(ZaTaxMethod.Tables, "SARS tables".Translate()), new(ZaTaxMethod.Casual, "Casual worker ({0})".TranslateFormat(casual)),
            new(ZaTaxMethod.DirectivePercent, "Directive: a percentage".Translate()), new(ZaTaxMethod.DirectiveAmount, "Directive: an amount a pay".Translate()),
            new(ZaTaxMethod.NonResidentDirector, "Non-resident non-executive director ({0})".TranslateFormat(director)),
        ];
        CasualQuestion = "Run payroll asks each pay: \"Worked at least {0} hours a day for under {1} a day?\"".TranslateFormat(
            ZaPayText.Number(rates?.CasualHoursPerDay ?? 5m), ZaPayText.WholeRand(rates?.CasualDailyLimit ?? 394m));
        NonResidentNote = "SARS doesn't set a rate for this. Argo Books takes {0}; ask SARS for a directive to be sure.".TranslateFormat(director);

        int taxYear = ZaTaxYear.For(Today);
        DirectiveYears = new[] { taxYear - 1, taxYear, taxYear + 1 }.Select(y => new ZaChoice<int>(y, ZaTaxYear.Label(y))).ToList();
        ZaTaxSettings tax = za.Tax;
        TaxMethodIndex = IndexOf(TaxMethods, tax.Method);
        ExtraTax = ZaPayText.Typed(tax.ExtraPerPay);
        DirectiveNumber = tax.DirectiveNumber ?? string.Empty;
        DirectivePercent = ZaPayText.TypedNumber(tax.DirectivePercent);
        DirectiveAmount = ZaPayText.Typed(tax.DirectiveAmount);
        DirectiveYearIndex = IndexOf(DirectiveYears, tax.DirectiveTaxYear == 0 ? taxYear : tax.DirectiveTaxYear);
    }

    private void BuildTax(ZaEmployee za) => za.Tax = new ZaTaxSettings
    {
        Method = TaxMethod,
        DirectiveNumber = IsDirective ? Text(DirectiveNumber) : null,
        DirectivePercent = IsDirectivePercent ? ZaPayText.AmountOf(DirectivePercent) : 0m,
        DirectiveAmount = IsDirectiveAmount ? ZaPayText.AmountOf(DirectiveAmount) : 0m,
        DirectiveTaxYear = IsDirective ? Pick(DirectiveYears, DirectiveYearIndex, ZaTaxYear.For(Today)) : 0,
        ExtraPerPay = ZaPayText.AmountOf(ExtraTax),
    };

    private bool ValidateTax()
    {
        ExtraTaxError = !ZaPayText.TryAmount(ExtraTax, out decimal extra) || extra < 0m ? "Enter amounts as numbers, like 25,000.".Translate() : string.Empty;
        DirectiveError = !IsDirective ? string.Empty
            : DirectiveNumber.Trim().Length == 0 ? "Enter the directive number.".Translate()
            : IsDirectivePercent && (!ZaPayText.TryAmount(DirectivePercent, out decimal percent) || percent <= 0m || percent > 100m)
                ? "Enter the directive's percentage, such as 18.".Translate()
            : IsDirectiveAmount && (!ZaPayText.TryAmount(DirectiveAmount, out decimal amount) || amount < 0m)
                ? "Enter the tax a pay the directive gives.".Translate()
            : string.Empty;
        return ExtraTaxError.Length + DirectiveError.Length == 0;
    }

    /// <summary>Works out the employee's latest pay, or the next one when none is recorded yet, from the form, and writes it onto the grey card.</summary>
    private ZaPayResult? RefreshTaxCard(CompanyData data, Employee draft, ZaPayrollSetup setup)
    {
        ExtraTaxLabel = (IsHer ? "Extra tax she asked for" : IsHis ? "Extra tax he asked for" : "Extra tax they asked for").Translate();
        TaxCardLines.Clear();
        TaxCardNote = string.Empty;
        PayFrequency frequency = draft.PayFrequency;
        try
        {
            (DateTime start, DateTime end, DateTime payDate, PayRun? run) = CardPeriod(data, draft, setup);
            TaxCardTitle = frequency switch
            {
                PayFrequency.Weekly => "Tax for the week to {0}".TranslateFormat(ZaPayText.Date(end)),
                PayFrequency.Biweekly => "Tax for the fortnight to {0}".TranslateFormat(ZaPayText.Date(end)),
                PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
                _ => "Tax for {0}".TranslateFormat(ZaPayText.Month(end)),
            };
            if (draft.PayRate <= 0m)
            {
                TaxCardNote = "Enter their pay to see the tax.".Translate();
                return null;
            }

            ZaPayrollRateTable? edition = _rates.GetForDate(payDate);
            if (edition == null)
            {
                TaxCardNote = ZaPayRefusals.NoRates.Translate();
                return null;
            }

            int taxYear = ZaTaxYear.For(payDate);
            var earlierRuns = data.PayRuns
                .Where(r => r.Status != PayRunStatus.Draft && r != run && ZaTaxYear.For(r.PayDate) == taxYear
                            && (r.PayDate.Date < payDate.Date || (run != null && r.PayDate.Date == payDate.Date && r.CreatedAt < run.CreatedAt)))
                .ToList();
            List<PayRunLine> earlier = earlierRuns.SelectMany(r => r.Lines).ToList();
            List<PayRunLine> earlierThisMonth = earlierRuns
                .Where(r => r.PayDate.Year == payDate.Year && r.PayDate.Month == payDate.Month)
                .SelectMany(r => r.Lines)
                .ToList();
            ZaPayEntries entries = run?.Lines.FirstOrDefault(l => l.EmployeeId == draft.Id)?.Za?.Entries ?? new ZaPayEntries();
            List<ZaPayrollRateTable> earlierEditions = _rates.GetAll().Where(t => t.EffectiveTo.Date < edition.EffectiveFrom.Date).ToList();

            ZaPayResult result = new ZaPayrollEngine().Calculate(new ZaPayInput(
                draft, setup, frequency, start, end, payDate, entries, earlier, earlierThisMonth, 0m, 0m, false, edition, earlierEditions));
            WriteTaxCard(result.Line.Tax, draft, edition, taxYear);
            return result;
        }
        catch (ZaPayrollNotSupportedException ex)
        {
            TaxCardLines.Clear();
            TaxCardNote = ex.Message.Translate();
            return null;
        }
    }

    /// <summary>The latest recorded pay's period, or with none the period the next pay covers: the calendar month, or the week or fortnight ending on the next pay day.</summary>
    private (DateTime Start, DateTime End, DateTime PayDate, PayRun? Run) CardPeriod(CompanyData data, Employee draft, ZaPayrollSetup setup)
    {
        PayRun? latest = data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId) && r.Lines.Any(l => l.EmployeeId == draft.Id && l.Za != null))
            .OrderByDescending(r => r.PayDate)
            .FirstOrDefault();
        if (latest != null)
            return (latest.PeriodStart.Date, latest.PeriodEnd.Date, latest.PayDate.Date, latest);

        IReadOnlyCollection<DateTime> holidays = (_rates.GetForDate(Today) ?? Rates)?.HolidayDates ?? [];
        if (draft.PayFrequency == PayFrequency.Monthly)
        {
            var first = new DateTime(Today.Year, Today.Month, 1);
            DateTime payDate = ZaPayDays.MonthlyPayDate(first.Year, first.Month, setup.MonthlyPayDay, holidays, setup.PayDayMoves);
            return (first, first.AddMonths(1).AddDays(-1), payDate, null);
        }

        DateTime nominal = ZaPayDays.NextNominalPayDay(Today.AddDays(-1), draft.PayFrequency, setup);
        (DateTime start, DateTime end) = draft.PayFrequency == PayFrequency.Weekly ? ZaPayDays.WeekEnding(nominal) : ZaPayDays.FortnightEnding(nominal);
        return (start, end, ZaPayDays.Move(nominal, holidays, setup.PayDayMoves), null);
    }

    private void WriteTaxCard(ZaTaxWorking w, Employee draft, ZaPayrollRateTable edition, int taxYear)
    {
        void Line(string name, decimal amount, bool total = false) => TaxCardLines.Add(new ZaTaxLine(name, ZaPayText.Amount(amount), total));

        (string forPeriod, string payeForPeriod, string shareOfPeriod) = draft.PayFrequency switch
        {
            PayFrequency.Weekly => ("Tax for the week".Translate(), "PAYE for the week".Translate(), "Share of the week worked".Translate()),
            PayFrequency.Biweekly => ("Tax for the fortnight".Translate(), "PAYE for the fortnight".Translate(), "Share of the fortnight worked".Translate()),
            PayFrequency.FourWeekly => throw new NotSupportedException(PayFrequencyExtensions.FourWeeklyIsIrishOnly),
            _ => ("Tax for the month".Translate(), "PAYE for the month".Translate(), "Share of the month worked".Translate()),
        };
        ZaEmployee za = draft.Za!;
        decimal extra = za.Tax.ExtraPerPay;

        if (w.Method != ZaTaxMethod.Tables)
        {
            Line("Pay and benefits that count for tax".Translate(), w.Remuneration);
            string method = w.Method switch
            {
                ZaTaxMethod.Casual => "Casual worker's tax ({0})".TranslateFormat(ZaPayText.Percent(edition.IncomeTax.CasualRate)),
                ZaTaxMethod.DirectivePercent => "Tax by the directive ({0})".TranslateFormat(ZaPayText.Number(za.Tax.DirectivePercent) + "%"),
                ZaTaxMethod.DirectiveAmount => "Tax by the directive".Translate(),
                _ => "Non-resident director's tax ({0})".TranslateFormat(ZaPayText.Percent(edition.IncomeTax.NonResidentDirectorRate)),
            };
            Line(method, w.PeriodTax);
            if (extra > 0m)
                Line("Extra tax asked for".Translate(), extra);
            Line(payeForPeriod, w.Paye, true);
            return;
        }

        Line("Pay and benefits that count for tax".Translate(), w.Remuneration - w.Irregular);
        if (w.RetirementDeduction != 0m)
            Line("Retirement funds".Translate(), -w.RetirementDeduction);
        Line("Taxable".Translate(), w.Balance, true);
        string multiple = w.PeriodsInYear.ToString(CultureInfo.InvariantCulture);
        if (w.PeriodPortion is decimal portion && portion is > 0m and < 1m)
        {
            string share = portion.ToString("0.0000", CultureInfo.InvariantCulture);
            TaxCardLines.Add(new ZaTaxLine(shareOfPeriod, share));
            multiple += " / " + share;
        }

        Line("For the year (x {0})".TranslateFormat(multiple), w.AnnualEquivalent);
        Line("Tax on that".Translate(), ZaIncomeTax.BracketTax(w.AnnualEquivalent, edition.IncomeTax));
        int age = ZaTaxYear.AgeAtYearEnd(za.DateOfBirth ?? ZaIdNumbers.BirthDate(za.IdNumber, Today), taxYear);
        Line("Less the primary rebate".Translate(), -edition.IncomeTax.Rebates.Primary);
        if (age >= 65)
            Line("Less the secondary rebate".Translate(), -edition.IncomeTax.Rebates.Secondary);
        if (age >= 75)
            Line("Less the tertiary rebate".Translate(), -edition.IncomeTax.Rebates.Tertiary);
        Line("Tax for the year".Translate(), w.AnnualTax, true);
        Line(forPeriod, w.PeriodTax);
        if (w.Irregular != 0m)
            Line("Tax on {0} of once-off pay".TranslateFormat(ZaPayText.Rand(w.Irregular)), w.IrregularTax);
        if (w.MedicalCreditUsed > 0m)
        {
            int members = za.MedicalAid?.Members ?? 0;
            Line(members == 1 ? "Medical tax credit (1 person)".Translate() : "Medical tax credit ({0} people)".TranslateFormat(members), -w.MedicalCreditUsed);
        }

        if (w.AdditionalMedicalCreditUsed > 0m)
            Line("Additional medical credit".Translate(), -w.AdditionalMedicalCreditUsed);
        if (w.Adjustment != 0m)
            Line("Correction for the tax year so far".Translate(), w.Adjustment);
        if (extra > 0m)
            Line("Extra tax asked for".Translate(), extra);
        Line(payeForPeriod, w.Paye, true);
    }

    private string TaxSnapshot() => string.Join(';', new object?[]
    {
        TaxMethodIndex, ExtraTax, DirectiveNumber, DirectivePercent, DirectiveAmount, DirectiveYearIndex,
    });
}
