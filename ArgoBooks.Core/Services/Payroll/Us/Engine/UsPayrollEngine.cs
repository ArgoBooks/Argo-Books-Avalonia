using System.Globalization;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us.Federal;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.States;

namespace ArgoBooks.Core.Services.Payroll.Us.Engine;

/// <summary>Why the home state withholds on an employee's pay, if it does.</summary>
public enum UsHomeWithholding
{
    None,

    /// <summary>The home state withholds instead of the work state, under a reciprocity agreement the employee claimed.</summary>
    Reciprocity,

    /// <summary>The home state withholds the part of its tax above the work state's.</summary>
    ResidentCredit,
}

/// <summary>Turns one employee's pay for one period into every deduction and tax line, from the edition covering the pay date.</summary>
public class UsPayrollEngine(IUsStateWithholdingSource? states = null, IUsLocalTaxSource? locals = null) : IUsPayrollCalculator
{
    private const decimal SalariedHoursPerWeek = 40m;

    private readonly IUsStateWithholdingSource _states = states ?? new UsStateWithholdingRegistry();
    private readonly IUsLocalTaxSource _locals = locals ?? new UsLocalTaxRegistry();

    /// <exception cref="UsPayrollNotSupportedException">The edition lacks a state or local area the pay needs, or the app can't work its tax out yet.</exception>
    public UsPayResult Calculate(UsPayInput input)
    {
        Employee employee = input.Employee;
        UsEmployee us = employee.Us ?? new UsEmployee();
        UsPayrollRateTable rates = input.Rates;
        UsYearToDate yearToDate = input.YearToDate;
        DateTime payDate = input.PayDate;
        int periods = input.PayPeriodsPerYear;
        string work = UsTaxCodes.Normalize(employee.Province);
        string home = UsTaxCodes.Normalize(employee.Address.State);

        if (!rates.Covers(payDate))
        {
            throw new UsPayrollNotSupportedException(
                $"The US payroll tables don't cover a pay date of {payDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.");
        }

        UsStateRates workRates = rates.StateFor(work, payDate) ?? throw NotInEdition(work, payDate);

        decimal regular = Round(input.Amounts.BasePay + input.Amounts.OvertimePay + input.Amounts.SickPay);
        decimal supplemental = Round(input.Amounts.Bonus);
        decimal cardTips = Round(input.Amounts.CardTips);
        decimal cashTips = Round(input.Amounts.CashTips);
        (decimal taxedCard, decimal taxedCash) = UsTips.Taxed(yearToDate.MonthTips, cardTips, cashTips);
        decimal taxedTips = taxedCard + taxedCash;

        // Card tips pass through the business onto the check, while the employee already holds cash tips, so only card tips are paid out.
        decimal paid = regular + supplemental + cardTips;
        decimal gross = paid + cashTips;
        decimal employerHsa = Round(us.EmployerHsaPerPeriod);

        List<UsDeductionLine> deductions = UsDeductionCalculator.Calculate(
            us, paid, rates, yearToDate, employerHsa, input.PriorYearSocialSecurityWages, input.CompanyEmployeeCount);

        // A work state's own nonresident exemption box is the same paper as the home state's certificate.
        bool certificate = ClaimsReciprocity(us, work);
        (UsStateRates? homeRates, bool reciprocity, bool residentCredit) = HomeState(certificate, rates, home, work, payDate);

        decimal federalExtraCut = 0m;
        var lineCuts = new Dictionary<string, decimal>();
        List<UsTaxLine>? noTip = null;
        (List<UsTaxLine> Taxes, decimal FederalRegularTax) worked = Work();
        decimal net = Net();

        // Each deduction gives way, last first, and the taxes it lowered are worked again on the higher wages before net pay is checked.
        for (int i = deductions.Count - 1; i >= 0 && net < 0m; i--)
        {
            UsDeductionLine line = deductions[i];
            while (net < 0m && line.Amount > 0m)
            {
                decimal cut = Math.Min(line.Amount, -net);
                line.Amount -= cut;
                line.ReducedBy += cut;
                worked = Work();
                net = Net();
            }
        }

        // With no deduction left, the employee's extra withholding gives way, the state's before federal's, and flat local fees last.
        if (net < 0m)
        {
            foreach (UsTaxLine line in Floor().Where(t => t.Code.StartsWith("state:", StringComparison.Ordinal)).Reverse())
            {
                Cut(line, StateAdditional(line.Code));
            }

            decimal extra = us.StatutoryEmployee ? 0m : Math.Max(0m, us.W4.ExtraWithholding);
            decimal uncut = FederalLine(worked.Taxes).Employee;
            while (net < 0m && federalExtraCut < extra)
            {
                decimal before = FederalLine(Floor()).Employee;
                federalExtraCut += Math.Min(extra - federalExtraCut, -net);
                worked = Work();
                net = Net();

                // An extra the federal line doesn't carry, such as on an exempt W-4 or a flat-rate bonus, can't give any more.
                if (FederalLine(Floor()).Employee == before)
                {
                    break;
                }
            }

            FederalLine(worked.Taxes).ReducedBy = Math.Max(0m, uncut - FederalLine(worked.Taxes).Employee);

            foreach (UsTaxLine line in Floor().Where(IsFlatFee).Reverse())
            {
                Cut(line, line.Employee);
            }
        }

        if (noTip != null)
        {
            CollectTips(noTip);
        }

        CollectEarlier();

        string? homeWithheld = (reciprocity || residentCredit) && worked.Taxes.Any(t => t.Code == UsTaxCodes.State(home)) ? home : null;
        return new UsPayResult(gross, worked.Taxes, deductions, employerHsa, net, SickHoursEarned(employee, input.Amounts, periods),
            worked.FederalRegularTax, homeWithheld, taxedCard, taxedCash);

        decimal Net() => Round(paid - deductions.Sum(d => d.Amount) - Floor().Sum(t => t.Employee));

        // Taxes on regular wages and the deductions come before any tax on tips (Publication 15 section 6), so take-home pay is held at zero on the pay without tips.
        List<UsTaxLine> Floor() => noTip ?? worked.Taxes;

        static UsTaxLine FederalLine(List<UsTaxLine> taxes) => taxes.Single(t => t.Code == UsTaxCodes.Federal);

        decimal StateAdditional(string code) =>
            code == UsTaxCodes.State(work) ? Additional(us.StateForm)
            : code == UsTaxCodes.State(home) ? Additional(us.HomeStateForm ?? new UsStateForm())
            : 0m;

        bool IsFlatFee(UsTaxLine line) =>
            line.Code.StartsWith("local:", StringComparison.Ordinal) && rates.Area(line.Code["local:".Length..])?.FlatAmount is > 0m;

        void Cut(UsTaxLine line, decimal most)
        {
            decimal cut = Math.Min(Math.Min(most, line.Employee), -net);
            if (cut <= 0m)
            {
                return;
            }

            foreach (UsTaxLine twin in worked.Taxes.Concat(noTip ?? []).Where(t => t.Code == line.Code))
            {
                decimal taken = Math.Min(cut, twin.Employee);
                twin.Employee -= taken;
                twin.ReducedBy += taken;
            }

            lineCuts[line.Code] = lineCuts.GetValueOrDefault(line.Code) + cut;
            net = Net();
        }

        // What the cash pay leaves goes to the tip taxes in the IRS order; Social Security and regular Medicare not taken are carried to later pays, the rest is dropped.
        void CollectTips(List<UsTaxLine> before)
        {
            decimal room = Net();
            var parts = new List<(UsTaxLine Line, decimal Part, bool Carried)>();
            foreach (UsTaxLine line in worked.Taxes)
            {
                UsTaxLine? without = before.FirstOrDefault(t => t.Code == line.Code);
                decimal collected = without?.Employee ?? 0m;
                if (line.Code == UsTaxCodes.Medicare)
                {
                    // The employer's Medicare is the regular rate alone, so the rest of the employee's is Additional Medicare.
                    decimal regularPart = line.Employer - (without?.Employer ?? 0m);
                    parts.Add((line, regularPart, true));
                    parts.Add((line, line.Employee - collected - regularPart, false));
                }
                else
                {
                    parts.Add((line, line.Employee - collected, line.Code == UsTaxCodes.SocialSecurity));
                }

                line.Employee = collected;
            }

            bool coversAll = room >= parts.Sum(p => p.Part);

            // A state line's drop, as a resident credit's, only follows the rise collected on the state lines before it, so it may lend them its cash.
            decimal stateCredit = -parts.Where(p => IsState(p.Line) && p.Part < 0m).Sum(p => p.Part);
            decimal stateTaken = 0m;
            foreach ((UsTaxLine line, decimal part, bool carried) in parts.OrderBy(p => TipOrder(p.Line)).ThenBy(p => IsState(p.Line) && p.Part < 0m))
            {
                bool state = IsState(line);
                decimal cash = Math.Max(0m, room);

                // Any other drop, such as a bonus moving to the flat rate, keeps the regular-wage figure unless the check covers every tip tax.
                decimal take = coversAll ? part
                    : part < 0m ? (state ? Math.Max(part, -stateTaken) : 0m)
                    : Math.Min(part, state ? cash + stateCredit : cash);
                room -= take;
                if (state)
                {
                    stateTaken += take;
                    stateCredit -= Math.Max(0m, take - cash);
                }

                line.Employee += take;
                decimal rest = Math.Max(0m, part - take);
                if (carried)
                {
                    line.TipShortfall += rest;
                }
                else
                {
                    line.Uncollected += rest;
                }
            }

            noTip = null;
            net = Net();
        }

        // Earlier pays' Social Security and Medicare short on tips come after this pay's own, and are given up once the 10th of the next month has passed.
        void CollectEarlier()
        {
            // A shortfall from the same pay date waits for a later pay, since the replay takes a date's collections only from earlier dates.
            foreach (UsTipShortfall open in yearToDate.OpenTipShortfalls.Where(s => s.PaidOn.Date < payDate.Date)
                         .OrderBy(s => s.PaidOn).ThenBy(s => s.Code == UsTaxCodes.SocialSecurity ? 0 : 1))
            {
                UsTaxLine? line = worked.Taxes.FirstOrDefault(t => t.Code == open.Code);
                if (line == null)
                {
                    line = Federal(open.Code, open.Code == UsTaxCodes.SocialSecurity ? "Social Security" : "Medicare", 0m, 0m, 0m);
                    worked.Taxes.Add(line);
                }

                if (UsTips.CollectBy(open.PaidOn) < payDate.Date)
                {
                    line.WrittenOff += open.Amount;
                    continue;
                }

                decimal take = Math.Min(open.Amount, Math.Max(0m, net));
                line.Employee += take;
                line.CollectedForEarlier += take;
                net = Net();
            }
        }

        // A line already cut keeps its cut when the taxes are worked again for a later one.
        (List<UsTaxLine> Taxes, decimal FederalRegularTax) Work()
        {
            // The run without tips goes first, so the last input any state or local class saw is the real pay's.
            noTip = taxedTips > 0m ? WorkTaxes(0m, 0m).Taxes : null;
            (List<UsTaxLine> Taxes, decimal FederalRegularTax) result = WorkTaxes(taxedTips, taxedCash);
            foreach (UsTaxLine line in result.Taxes)
            {
                // The tips are what the wages grow by, so a wage base fills with regular pay before tips.
                if (noTip != null)
                {
                    line.TipWages = line.TaxableWages - (noTip.FirstOrDefault(t => t.Code == line.Code)?.TaxableWages ?? 0m);
                }
            }

            foreach (UsTaxLine line in result.Taxes.Concat(noTip ?? []))
            {
                if (lineCuts.TryGetValue(line.Code, out decimal cut))
                {
                    line.ReducedBy = Math.Min(cut, line.Employee);
                    line.Employee -= line.ReducedBy;
                }
            }

            return result;
        }

        static int TipOrder(UsTaxLine line) => line.Code switch
        {
            UsTaxCodes.SocialSecurity => 0,
            UsTaxCodes.Medicare => 1,
            UsTaxCodes.Federal => 3,
            _ when IsState(line) => 4,
            _ when line.Code.StartsWith("local:", StringComparison.Ordinal) => 5,
            _ => 2,
        };

        static bool IsState(UsTaxLine line) => line.Code.StartsWith("state:", StringComparison.Ordinal);

        (List<UsTaxLine> Taxes, decimal FederalRegularTax) WorkTaxes(decimal tips, decimal cash)
        {
            UsWages Wages(UsTaxKind tax, UsStateRates? state = null) =>
                UsDeductionCalculator.TaxableWages(rates, deductions, regular, supplemental, tax, state, employerHsa, tips);

            // Mississippi and Pennsylvania withhold nothing on cash tips, which are still state wages, so they are added back to the line.
            UsWages WithheldStateWages(UsStateRates state) =>
                UsDeductionCalculator.TaxableWages(rates, deductions, regular, supplemental, UsTaxKind.State, state, employerHsa,
                    tips - NotWithheld(state, cash));

            var taxes = new List<UsTaxLine>();

            UsWages federalWages = Wages(UsTaxKind.Federal);

            // Publication 15-A: no federal income tax is withheld from a statutory employee's wages, which still count for W-2 box 1.
            decimal federalRegularTax = us.StatutoryEmployee
                ? 0m
                : UsFederalWithholding.IncomeTax(rates.Federal, us.W4, federalWages.Regular, periods, us.NonresidentAlien, federalExtraCut);
            // Publication 15 section 7 allows the flat rate only once tax is withheld from regular wages, and the app keeps no record of last year's.
            bool flatRateAllowed = federalRegularTax > 0m || yearToDate.FederalRegularWithholding > 0m;

            // Publication 15 adds a bonus with no regular wages beside it to the regular pay of this period or the one before.
            UsRegularPay aggregateWith = regular + tips <= 0m && input.PeriodRegularPay is { } earlier
                ? earlier
                : new UsRegularPay(federalWages.Regular, federalRegularTax);
            decimal federalSupplementalTax = us.StatutoryEmployee ? 0m
                : flatRateAllowed ? UsFederalWithholding.Supplemental(rates.Federal, federalWages.Supplemental, yearToDate.Supplemental, us.W4.Exempt)
                : UsFederalWithholding.SupplementalAggregate(rates.Federal, us.W4, aggregateWith.FederalWages, aggregateWith.FederalWithholding,
                    federalWages.Supplemental, yearToDate.Supplemental, periods, us.NonresidentAlien, federalExtraCut);
            decimal federalTax = federalRegularTax + federalSupplementalTax;
            taxes.Add(Federal(UsTaxCodes.Federal, "Federal income tax", federalTax, 0m, federalWages.Total));

            decimal regularSocialSecurityAndMedicare = 0m;
            if (!us.ExemptFromSocialSecurityAndMedicare)
            {
                UsTaxAmounts socialSecurity = UsFicaFuta.SocialSecurity(rates.Federal, Wages(UsTaxKind.SocialSecurity).Total,
                    yearToDate.WagesFor(UsTaxCodes.SocialSecurity), yearToDate.EmployeeFor(UsTaxCodes.SocialSecurity));
                taxes.Add(Federal(UsTaxCodes.SocialSecurity, "Social Security", socialSecurity));

                UsTaxAmounts medicare = UsFicaFuta.Medicare(rates.Federal, Wages(UsTaxKind.Medicare).Total,
                    yearToDate.WagesFor(UsTaxCodes.Medicare));
                taxes.Add(Federal(UsTaxCodes.Medicare, "Medicare", medicare));

                // A state that deducts these taxes, as Massachusetts does, takes only those on the regular wages, since a bonus is taxed by its own rule.
                regularSocialSecurityAndMedicare =
                    UsFicaFuta.SocialSecurity(rates.Federal, Wages(UsTaxKind.SocialSecurity).Regular, yearToDate.WagesFor(UsTaxCodes.SocialSecurity),
                        yearToDate.EmployeeFor(UsTaxCodes.SocialSecurity)).Employee
                    + UsFicaFuta.Medicare(rates.Federal, Wages(UsTaxKind.Medicare).Regular, yearToDate.WagesFor(UsTaxCodes.Medicare)).Employee;
            }

            if (!us.ExemptFromFuta)
            {
                UsTaxAmounts futa = UsFicaFuta.Futa(rates.Federal, Wages(UsTaxKind.Futa).Total, yearToDate.WagesFor(UsTaxCodes.Futa), work);
                taxes.Add(Federal(UsTaxCodes.Futa, "Federal unemployment (FUTA)", futa));
            }

            UsStateAccount? workAccount = Account(input.Setup, work);
            taxes.Add(UsUnemployment.Calculate(workRates, Wages(UsTaxKind.Unemployment, workRates).Total, yearToDate, workAccount));
            taxes.AddRange(UsStatePrograms.Calculate(workRates, Wages(UsTaxKind.Programs, workRates).Total, periods, yearToDate, us,
                workAccount, input.CompanyEmployeeCount, tips));

            // Each state's tax before the employee's additional withholding, which a local tax such as Yonkers' is worked out from.
            var stateTax = new Dictionary<string, decimal>();

            // A bonus on its own check is added to each state's wages from the period's regular pay, as federal's is.
            decimal EarlierStateWages(string state) => regular + tips > 0m || input.PeriodRegularPay is not { } earlier ? 0m
                : earlier.StateWages != null && earlier.StateWages.TryGetValue(state, out decimal wages) ? wages : earlier.FederalWages;

            decimal workTax = 0m;
            if (workRates.HasIncomeTax && !reciprocity)
            {
                IUsStateWithholding withholding = Implemented(work);
                UsWages wages = WithheldStateWages(workRates);
                string livesIn = home.Length == 0 ? work : home;
                workTax = Withhold(withholding, workRates, wages, us.StateForm, livesIn, us, federalTax, federalRegularTax,
                    regularSocialSecurityAndMedicare, yearToDate, periods, payDate, EarlierStateWages(work), flatRateAllowed, input.CompanyEmployeeCount);
                stateTax[work] = workTax;
                taxes.Add(StateLine(workRates, us.StateForm, workTax, wages.Total + NotWithheld(workRates, cash)));
            }

            if (homeRates is { HasIncomeTax: true } && (reciprocity || residentCredit))
            {
                IUsStateWithholding withholding = Implemented(home);
                UsWages wages = WithheldStateWages(homeRates);
                UsStateForm form = us.HomeStateForm ?? new UsStateForm();
                decimal homeTax = Withhold(withholding, homeRates, wages, form, home, us, federalTax, federalRegularTax,
                    regularSocialSecurityAndMedicare, yearToDate, periods, payDate, EarlierStateWages(home), flatRateAllowed, input.CompanyEmployeeCount);
                if (residentCredit)
                {
                    homeTax = Math.Max(0m, homeTax - workTax);
                }

                stateTax[home] = homeTax;
                taxes.Add(StateLine(homeRates, form, homeTax, wages.Total + NotWithheld(homeRates, cash)));
            }

            taxes.AddRange(LocalTaxes(input, us, work, home, deductions, regular, supplemental, employerHsa, stateTax, reciprocity, tips, cash));

            return (taxes, federalRegularTax);
        }
    }

    /// <summary>Sick hours earned this pay under the employee's accrual, capped at the accrual's cap.</summary>
    public static decimal SickHoursEarned(Employee employee, UsPayAmounts amounts, int periodsPerYear)
    {
        UsSickLeave? sick = employee.Us?.SickLeave;
        if (sick == null)
        {
            return 0m;
        }

        decimal earned;
        if (sick.Mode == UsSickAccrual.PerPayPeriod)
        {
            earned = sick.HoursEarned;
        }
        else
        {
            // A salaried employee's hours aren't entered, so their sick time accrues on 40 hours a week for the period.
            decimal worked = employee.PayType == PayType.Hourly && employee.PayRate > 0
                ? amounts.BasePay / employee.PayRate + amounts.OvertimeHours
                : SalariedHoursPerWeek * 52m / Math.Max(1, periodsPerYear);
            earned = sick.PerHoursWorked > 0 ? worked / sick.PerHoursWorked * sick.HoursEarned : 0m;
        }

        if (sick.Cap.HasValue)
        {
            earned = Math.Min(earned, sick.Cap.Value);
        }

        return Round(earned);
    }

    /// <summary>Whether the home state withholds: by reciprocity when the employee claimed it, otherwise by the home state's resident credit, whether or not the company has set the state up.</summary>
    /// <param name="certificate">True when the employee claimed reciprocity, as <see cref="ClaimsReciprocity"/> decides.</param>
    public static UsHomeWithholding HomeWithholding(UsPayrollRateTable rates, string home, string work, DateTime payDate, bool certificate)
    {
        home = UsTaxCodes.Normalize(home);
        work = UsTaxCodes.Normalize(work);
        if (home.Length == 0 || home == work || rates.StateFor(home, payDate) is not { HasIncomeTax: true } homeRates)
        {
            return UsHomeWithholding.None;
        }

        if (certificate && HasReciprocity(rates, home, work, payDate))
        {
            return UsHomeWithholding.Reciprocity;
        }

        return homeRates.ResidentCredit ? UsHomeWithholding.ResidentCredit : UsHomeWithholding.None;
    }

    /// <summary>True when the employee gave the home state's certificate or ticked the work state's own box for residents of a reciprocal state.</summary>
    public bool ClaimsReciprocity(UsEmployee us, string work) =>
        us.HomeStateCertificateFiled || _states.For(UsTaxCodes.Normalize(work))?.ClaimsReciprocity(us.StateForm) == true;

    /// <summary>True when the home state's reciprocity list names the work state, so the employee's certificate moves withholding to the home state.</summary>
    public static bool HasReciprocity(UsPayrollRateTable rates, string home, string work, DateTime payDate)
    {
        home = UsTaxCodes.Normalize(home);
        work = UsTaxCodes.Normalize(work);
        return home.Length > 0 && home != work
            && rates.StateFor(home, payDate) is { } homeRates
            && homeRates.Reciprocity.Any(s => UsTaxCodes.Normalize(s) == work);
    }

    /// <summary>Which rule, if any, makes the home state withhold: reciprocity (instead of the work state) or a resident credit (the excess over it).</summary>
    private static (UsStateRates? Rates, bool Reciprocity, bool ResidentCredit) HomeState(bool certificate, UsPayrollRateTable rates,
        string home, string work, DateTime payDate)
    {
        if (home.Length == 0 || home == work)
        {
            return (null, false, false);
        }

        // A home the tables lack is needed only when the work state's own reciprocity list names it, which a territory's never is.
        UsStateRates? homeRates = rates.StateFor(home, payDate);
        if (homeRates == null)
        {
            bool listed = rates.StateFor(work, payDate)?.Reciprocity.Any(s => UsTaxCodes.Normalize(s) == home) == true;
            return certificate && listed ? throw NotInEdition(home, payDate) : (null, false, false);
        }

        UsHomeWithholding rule = HomeWithholding(rates, home, work, payDate, certificate);
        return (homeRates, rule == UsHomeWithholding.Reciprocity, rule == UsHomeWithholding.ResidentCredit);
    }

    private static decimal Withhold(IUsStateWithholding withholding, UsStateRates rates, UsWages wages, UsStateForm form, string homeState,
        UsEmployee us, decimal federalTax, decimal federalRegularTax, decimal regularSocialSecurityAndMedicare, UsYearToDate yearToDate,
        int periods, DateTime payDate, decimal earlierRegularWages, bool flatRateAllowed, int companyEmployeeCount)
    {
        string state = UsTaxCodes.Normalize(rates.State);
        if (form.Exempt)
        {
            return 0m;
        }

        return withholding.Withhold(new UsStateWithholdingInput(
            rates, wages.Regular, wages.Supplemental, periods, payDate, form, us.W4, federalTax, federalRegularTax,
            yearToDate.WagesFor(UsTaxCodes.State(state)), yearToDate.Supplemental, homeState == state, homeState,
            regularSocialSecurityAndMedicare,
            yearToDate.EmployeeFor(UsTaxCodes.SocialSecurity) + yearToDate.EmployeeFor(UsTaxCodes.Medicare),
            earlierRegularWages,
            flatRateAllowed,
            companyEmployeeCount));
    }

    private static UsTaxLine StateLine(UsStateRates rates, UsStateForm form, decimal tax, decimal wages)
    {
        string name = UsUnemployment.StateName(rates);
        string code = UsTaxCodes.State(rates.State);
        decimal additional = Additional(form);

        return new UsTaxLine
        {
            Code = code,
            Name = $"{name} income tax",
            AgencyId = code,
            AgencyName = string.IsNullOrWhiteSpace(rates.WithholdingAgency.Name) ? $"{name} tax agency" : rates.WithholdingAgency.Name,
            Employee = Round(tax + additional),
            TaxableWages = wages,
        };
    }

    /// <summary>The cash tips a state withholds nothing on, out of the cash tips this pay taxes.</summary>
    private static decimal NotWithheld(UsStateRates? state, decimal cash) => state?.CashTipsNotWithheld == true ? cash : 0m;

    /// <summary>The additional amount the employee asked the state to withhold each pay, none when they claim exempt.</summary>
    private static decimal Additional(UsStateForm form) => form.Exempt ? 0m : Math.Max(0m, form.AdditionalWithholding);

    private IEnumerable<UsTaxLine> LocalTaxes(UsPayInput input, UsEmployee us, string work, string home, List<UsDeductionLine> deductions,
        decimal regular, decimal supplemental, decimal employerHsa, Dictionary<string, decimal> stateTax, bool reciprocity, decimal tips,
        decimal cash)
    {
        List<UsLocalAreaRates> homeAreas = Areas(input.Rates, us.HomeLocalAreaIds);
        List<UsLocalAreaRates> workAreas = Areas(input.Rates, us.WorkLocalAreaIds);
        HashSet<string> chosen = homeAreas.Concat(workAreas).Select(a => UsTaxCodes.Normalize(a.State)).ToHashSet();
        var lines = new List<UsTaxLine>();

        foreach (string state in new[] { work, home }.Concat(chosen).Where(s => s.Length > 0).Distinct())
        {
            // A work or home state with no area chosen still runs its class, for statewide taxes, but only once that class is built.
            IUsLocalTax? local = _locals.For(state);
            if (local is not { IsImplemented: true })
            {
                if (chosen.Contains(state))
                {
                    throw new UsPayrollNotSupportedException($"{UsStates.Name(state)} local taxes can't be worked out yet.");
                }

                continue;
            }

            UsStateRates? stateRates = input.Rates.StateFor(state, input.PayDate);

            // Local taxes follow their state on cash tips, which still count toward thresholds on total pay such as the LST's.
            decimal notWithheld = NotWithheld(stateRates, cash);
            UsWages localWages = UsDeductionCalculator.TaxableWages(input.Rates, deductions, regular, supplemental, UsTaxKind.Local, stateRates,
                tips: tips - notWithheld);
            UsWages stateWages = UsDeductionCalculator.TaxableWages(input.Rates, deductions, regular, supplemental, UsTaxKind.State, stateRates,
                employerHsa, tips - notWithheld);

            IReadOnlyList<UsTaxLine> stateLines = local.Calculate(new UsLocalTaxInput(
                input.Rates,
                input.Employee,
                homeAreas.Where(a => UsTaxCodes.Normalize(a.State) == state).ToList(),
                workAreas.Where(a => UsTaxCodes.Normalize(a.State) == state).ToList(),
                localWages.Regular,
                localWages.Supplemental,
                input.PayPeriodsPerYear,
                input.PayDate,
                stateTax.GetValueOrDefault(state),
                stateWages.Total,
                input.YearToDate,
                LocalForm(us, state),
                input.Setup,
                reciprocity,
                regular + supplemental + tips));
            foreach (UsTaxLine line in stateLines)
            {
                line.TaxableWages += notWithheld;
            }

            lines.AddRange(stateLines);
        }

        return lines;
    }

    private static List<UsLocalAreaRates> Areas(UsPayrollRateTable rates, IEnumerable<string> ids)
    {
        var areas = new List<UsLocalAreaRates>();
        foreach (string id in ids.Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            UsLocalAreaRates? area = rates.Area(id);
            if (area is not { Retired: false })
            {
                string name = string.IsNullOrWhiteSpace(area?.Name) ? id : area.Name;
                throw new UsPayrollNotSupportedException($"The local tax area {name} changed. Pick it again.");
            }

            areas.Add(area);
        }

        return areas;
    }

    private static UsStateForm? LocalForm(UsEmployee us, string state) =>
        us.LocalForms.FirstOrDefault(f => UsTaxCodes.Normalize(f.Key) == state).Value;

    private IUsStateWithholding Implemented(string state) =>
        _states.For(state) is { IsImplemented: true } found
            ? found
            : throw new UsPayrollNotSupportedException($"{UsStates.Name(state)} income tax can't be worked out yet.");

    private static UsPayrollNotSupportedException NotInEdition(string state, DateTime payDate) =>
        new(string.IsNullOrEmpty(state)
            ? "The employee has no work state."
            : $"{UsStates.Name(state)} isn't in the US payroll tables for {payDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}.");

    private static UsStateAccount? Account(UsPayrollSetup? setup, string state) =>
        setup?.States.FirstOrDefault(s => UsTaxCodes.Normalize(s.State) == state);

    private static UsTaxLine Federal(string code, string name, UsTaxAmounts amounts) =>
        Federal(code, name, amounts.Employee, amounts.Employer, amounts.TaxableWages);

    private static UsTaxLine Federal(string code, string name, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = name,
        AgencyId = UsTaxCodes.IrsAgency,
        AgencyName = UsTaxCodes.IrsAgencyName,
        Employee = employee,
        Employer = employer,
        TaxableWages = wages,
    };

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
