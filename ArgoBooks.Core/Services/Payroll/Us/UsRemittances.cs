using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.Us.Engine;
using ArgoBooks.Core.Services.Payroll.Us.Federal;
using ArgoBooks.Core.Services.Payroll.Us.Rates;

namespace ArgoBooks.Core.Services.Payroll.Us;

/// <summary>One deposit to a US agency or plan: what its unpaid pay runs owe and when it falls due; NextDayThreshold is set when the IRS's next-day rule set that date.</summary>
public sealed record UsAgencyOwed(string AgencyId, string AgencyName, decimal Amount, DateTime DueDate, IReadOnlyList<PayRun> Runs,
    decimal? NextDayThreshold = null);

/// <summary>What the company owes each US tax agency and each deduction's plan, and recording that it was paid.</summary>
public static class UsRemittances
{
    public const string FutaAgencyId = "irs-futa";

    /// <summary>The year's FUTA credit reduction, owed with the fourth quarter's FUTA deposit but paid apart because no run's employer share carries it.</summary>
    public const string FutaCreditReductionId = "irs-futa-credit-reduction";

    public const string PlanPrefix = "plan:";

    private const string FutaCode = UsTaxCodes.Futa;
    private const string IrsAgencyId = UsTaxCodes.IrsAgency;
    private const string StatePrefix = "state:";
    private const string UnemploymentPrefix = "sui:";
    private const string LocalPrefix = "local:";
    private const string ProgramPrefix = "program:";

    /// <summary>One run's share of what one agency or plan is owed; a reversal's share is a credit.</summary>
    private sealed record Share(PayRun Run, string Key, string Name, decimal Amount);

    /// <summary>The key a tax line is paid under: FUTA is its own payment, apart from the IRS deposit.</summary>
    internal static string KeyOf(UsTaxLine tax) =>
        tax.Code == FutaCode && tax.AgencyId == IrsAgencyId ? FutaAgencyId : tax.AgencyId;

    private static string NameOf(string key, UsTaxLine tax) =>
        key == FutaAgencyId ? "IRS (FUTA)" : tax.AgencyName;

    public static string PlanAgencyId(UsDeductionKind kind) => PlanPrefix + kind;

    public static string PlanName(UsDeductionKind kind) => kind switch
    {
        UsDeductionKind.Traditional401k => "401(k) plan",
        UsDeductionKind.SimpleIra => "SIMPLE IRA plan",
        UsDeductionKind.Section125Health => "Health insurance (Section 125)",
        UsDeductionKind.Hsa => "HSA provider",
        _ => kind.ToString(),
    };

    /// <summary>What a line owes each plan: the deductions taken from pay, and for the HSA provider the employer's contribution too.</summary>
    public static IEnumerable<(string Key, string Name, decimal Amount)> PlanAmounts(UsPayLine us)
    {
        var byKind = us.Deductions.GroupBy(d => d.Kind).ToDictionary(g => g.Key, g => g.Sum(d => d.Amount));
        if (us.EmployerHsa != 0m)
            byKind[UsDeductionKind.Hsa] = byKind.GetValueOrDefault(UsDeductionKind.Hsa) + us.EmployerHsa;
        return byKind.Where(p => p.Value != 0m).Select(p => (PlanAgencyId(p.Key), PlanName(p.Key), p.Value));
    }

    /// <summary>What each tax agency is owed for runs paid by <paramref name="asOf"/>, one entry per deposit, soonest due first.</summary>
    public static IReadOnlyList<UsAgencyOwed> Owed(CompanyData data, DateTime asOf, UsPayrollRateService? rates = null)
    {
        var service = rates ?? UsPayrollRateService.Shared;
        var shares = Shares(data, asOf, TaxShares);
        var schedule = new Schedule(data, asOf, service, shares);
        var quarterlyReturn = data.Settings.Company.UsPayroll?.FilesForm944 != true;

        // EFTPS takes an IRS deposit for one Form 941 quarter, so a semiweekly period across two quarters is two deposits.
        int PeriodOf(Share share) => share.Key == IrsAgencyId && quarterlyReturn
            ? share.Run.PayDate.Year * 10 + UsDueDates.Quarter(share.Run.PayDate)
            : share.Run.PayDate.Year;

        var owed = Group(shares, schedule.For, PeriodOf);
        owed.AddRange(CreditReductions(data, asOf, service, schedule.IrsHolidays));
        return Sorted(owed);
    }

    /// <summary>What each 401(k), SIMPLE IRA, Section 125 plan and HSA provider is owed for runs paid by <paramref name="asOf"/>, due on the pay date.</summary>
    public static IReadOnlyList<UsAgencyOwed> PlansOwed(CompanyData data, DateTime asOf, UsPayrollRateService? rates = null)
    {
        var holidays = Holidays(rates ?? UsPayrollRateService.Shared);
        return Sorted(Group(Shares(data, asOf, PlanShares), s => (UsDueDates.OnOrAfter(s.Run.PayDate, holidays), null),
            s => s.Run.PayDate.Year));
    }

    /// <summary>Records paying <paramref name="owed"/> as an expense and marks each run's share as paid.</summary>
    public static Expense Record(CompanyData data, UsAgencyOwed owed, DateTime paidOn)
    {
        var currency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency) ? "USD" : data.Settings.Localization.Currency;
        var runs = string.Join(", ", owed.Runs.Select(r => r.Id));
        var notes = owed.AgencyId == FutaCreditReductionId
            ? $"FUTA credit reduction on the year's FUTA wages, owed with the fourth quarter's FUTA deposit (pay runs {runs})."
            : owed.AgencyId.StartsWith(PlanPrefix, StringComparison.Ordinal)
                ? $"Deductions from pay and employer contributions for pay runs {runs}."
                : $"Taxes withheld and employer taxes for pay runs {runs}.";
        var expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
            Date: paidOn,
            Description: $"Payroll remittance - {owed.AgencyName}",
            Total: owed.Amount,
            CounterpartyId: null,
            Notes: notes,
            OriginalCurrency: currency));
        UsdConversion.Apply(data, expense, UsdConversion.CachedRate(currency, paidOn));
        data.Expenses.Add(expense);

        foreach (var run in owed.Runs)
            (run.UsRemittanceExpenseIds ??= [])[owed.AgencyId] = expense.Id;
        return expense;
    }

    /// <summary>Takes back what <see cref="Record"/> recorded.</summary>
    public static void Undo(CompanyData data, UsAgencyOwed owed, Expense expense)
    {
        data.Expenses.RemoveRecord(expense);
        UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        foreach (var run in owed.Runs)
        {
            run.UsRemittanceExpenseIds?.Remove(owed.AgencyId);
            if (run.UsRemittanceExpenseIds is { Count: 0 })
                run.UsRemittanceExpenseIds = null;
        }
    }

    /// <summary>Puts back what <see cref="Undo"/> took back.</summary>
    public static void Redo(CompanyData data, UsAgencyOwed owed, Expense expense)
    {
        data.Expenses.RestoreRecord(expense);
        UsdConversion.Requeue(data, expense);
        foreach (var run in owed.Runs)
            (run.UsRemittanceExpenseIds ??= [])[owed.AgencyId] = expense.Id;
    }

    /// <summary>Whether an expense that still exists records paying the run's share to the agency or plan.</summary>
    private static bool IsPaid(CompanyData data, PayRun run, string key) =>
        run.UsRemittanceExpenseIds?.GetValueOrDefault(key) is { Length: > 0 } id && data.Expenses.Any(e => e.Id == id);

    /// <summary>Approved runs other than reversals, which is what was really paid and owed.</summary>
    private static bool Counts(PayRun run) =>
        run.Status == PayRunStatus.Approved && run.VoidsPayRunId is not { Length: > 0 };

    private static IEnumerable<(string Key, string Name, decimal Amount)> TaxShares(PayRun run) =>
        run.Lines.Where(l => l.Us != null).SelectMany(l => l.Us!.Taxes)
            .Select(t => (Key: KeyOf(t), Tax: t))
            .Where(t => t.Key.Length > 0)
            .Select(t => (t.Key, NameOf(t.Key, t.Tax), t.Tax.Employee + t.Tax.Employer));

    private static IEnumerable<(string Key, string Name, decimal Amount)> PlanShares(PayRun run) =>
        run.Lines.Where(l => l.Us != null).SelectMany(l => PlanAmounts(l.Us!));

    /// <summary>Each run's unpaid share per agency or plan, for runs paid by <paramref name="asOf"/>.</summary>
    private static List<Share> Shares(CompanyData data, DateTime asOf, Func<PayRun, IEnumerable<(string Key, string Name, decimal Amount)>> of)
    {
        var shares = new List<Share>();
        foreach (var run in data.PayRuns)
        {
            // A voided original is left out: its unpaid shares cancel against its reversal's, and its paid ones stay paid.
            if (run.Status != PayRunStatus.Approved || run.PayDate.Date > asOf.Date)
                continue;

            var reversal = run.VoidsPayRunId is { Length: > 0 };
            var original = reversal ? data.PayRuns.FirstOrDefault(r => r.Id == run.VoidsPayRunId) : null;
            foreach (var part in of(run).GroupBy(p => p.Key))
            {
                var amount = part.Sum(p => p.Amount);
                if (amount == 0m || IsPaid(data, run, part.Key))
                    continue;

                // A reversal is a credit against the agency's next amount only once its original was paid; until then the two cancel.
                if (reversal && (original == null || !IsPaid(data, original, part.Key)))
                    continue;

                shares.Add(new Share(run, part.Key, part.First().Name, amount));
            }
        }

        return shares;
    }

    /// <summary>One entry per agency, due date and tax period, so each deposit clears only the runs it pays for.</summary>
    private static List<UsAgencyOwed> Group(IEnumerable<Share> shares, Func<Share, (DateTime Due, decimal? NextDay)> dueFor,
        Func<Share, int> periodOf)
    {
        var owed = new List<UsAgencyOwed>();
        foreach (var agency in shares.GroupBy(s => s.Key))
        {
            var deposits = agency
                .Where(s => s.Amount > 0m)
                .Select(s => (Share: s, Due: dueFor(s)))
                .GroupBy(s => (s.Due.Due, Period: periodOf(s.Share)))
                .OrderBy(g => g.Key.Due)
                .ThenBy(g => g.Key.Period);

            // A credit from a voided run comes off the soonest deposit, and one larger than that deposit carries it into the next.
            var held = agency.Where(s => s.Amount < 0m).ToList();
            foreach (var deposit in deposits)
            {
                held.AddRange(deposit.Select(s => s.Share));
                var amount = held.Sum(s => s.Amount);
                if (amount <= 0m)
                    continue;

                // What is left to pay is the deposit that outlasted the credit, so it keeps that deposit's due date.
                var nextDay = deposit.Select(s => s.Due.NextDay).FirstOrDefault(t => t != null);
                owed.Add(new UsAgencyOwed(agency.Key, held.First(s => s.Amount > 0m).Name, amount, deposit.Key.Due,
                    held.Select(s => s.Run).Distinct().ToList(), nextDay));
                held.Clear();
            }
        }

        return owed;
    }

    private static List<UsAgencyOwed> Sorted(IEnumerable<UsAgencyOwed> owed) =>
        owed.OrderBy(o => o.DueDate).ThenBy(o => o.AgencyName, StringComparer.Ordinal).ToList();

    /// <summary>Every legal holiday the editions list, so a date that falls in the next year still rolls past its holidays.</summary>
    private static HashSet<DateTime> Holidays(UsPayrollRateService rates) =>
        rates.GetAll().SelectMany(t => t.Federal.Holidays).Select(d => d.Date).ToHashSet();

    /// <summary>The legal holidays plus those only the IRS deposit rules observe, for IRS and FUTA due dates.</summary>
    private static HashSet<DateTime> IrsHolidays(UsPayrollRateService rates) =>
        rates.GetAll().SelectMany(t => t.Federal.Holidays.Concat(t.Federal.IrsHolidays)).Select(d => d.Date).ToHashSet();

    /// <summary>The edition covering the date, else the year's latest, since the federal figures used here hold for a calendar year.</summary>
    private static UsPayrollRateTable? EditionFor(UsPayrollRateService rates, DateTime date) =>
        rates.GetForDate(date)
        ?? rates.GetAll().Where(t => t.EffectiveFrom.Year == date.Year).OrderByDescending(t => t.EffectiveFrom).FirstOrDefault();

    /// <summary>The year's FUTA credit reduction still owed, figured on each employee's FUTA wages for the year with the year's latest edition.</summary>
    private static IEnumerable<UsAgencyOwed> CreditReductions(CompanyData data, DateTime asOf, UsPayrollRateService rates,
        IReadOnlyCollection<DateTime> holidays)
    {
        var counted = data.PayRuns.Where(r => Counts(r) && r.PayDate.Date <= asOf.Date).ToList();
        foreach (var year in counted.Select(r => r.PayDate.Year).Distinct().Order())
        {
            // Publication 15 records the reduction as owed in the fourth quarter.
            if (asOf.Date < new DateTime(year, 10, 1))
                continue;

            var edition = EditionFor(rates, new DateTime(year, 12, 31));
            var futa = edition?.Federal;
            if (futa == null || futa.Futa.CreditReductions.Count == 0)
                continue;

            var wages = new Dictionary<(string Employee, string State), decimal>();
            var reducedRuns = new List<PayRun>();
            foreach (var run in counted.Where(r => r.PayDate.Year == year))
            {
                var reduced = false;
                foreach (var line in run.Lines.Where(l => l.Us != null))
                {
                    var futaWages = line.Us!.Taxes.Where(t => t.Code == FutaCode).Sum(t => t.TaxableWages);
                    var state = UnemploymentState(line);
                    if (futaWages == 0m || !IsReductionState(futa, state))
                        continue;
                    wages[(line.EmployeeId, state)] = wages.GetValueOrDefault((line.EmployeeId, state)) + futaWages;
                    reduced = true;
                }

                if (reduced)
                    reducedRuns.Add(run);
            }

            foreach (var employee in data.Employees)
            {
                var state = UsTaxCodes.Normalize(employee.Province);
                if (employee.EarlierThisYear is not { } earlier || earlier.Year != year || employee.Us?.ExemptFromFuta == true
                    || !IsReductionState(futa, state))
                    continue;

                // FUTA wages come from what exempts pay, as Form 940 figures them, since the typed figure may be blank or already capped.
                var earlierWages = UsYearToDate.EarlierSubjectWages(earlier, UsTaxKind.Futa, edition);
                wages[(employee.Id, state)] = wages.GetValueOrDefault((employee.Id, state)) + earlierWages;
            }

            var reduction = wages.GroupBy(w => w.Key.State).Sum(g => UsFicaFuta.FutaCreditReduction(futa, g.Select(w => w.Value), g.Key));
            var paid = data.PayRuns
                .Where(r => r.PayDate.Year == year)
                .Select(r => r.UsRemittanceExpenseIds?.GetValueOrDefault(FutaCreditReductionId))
                .OfType<string>()
                .Distinct()
                .Select(id => data.Expenses.FirstOrDefault(e => e.Id == id))
                .OfType<Expense>()
                .Sum(e => e.Total);

            // When the reduction comes only from wages paid before the first run, no run carried them, so the payment is linked to the year's runs.
            var linkedRuns = reducedRuns.Count > 0 ? reducedRuns : counted.Where(r => r.PayDate.Year == year).ToList();

            // A later payment links only runs without one, so an earlier payment's link is never overwritten.
            var unpaidRuns = linkedRuns.Where(r => !IsPaid(data, r, FutaCreditReductionId)).ToList();
            if (reduction - paid <= 0m || unpaidRuns.Count == 0)
                continue;

            yield return new UsAgencyOwed(FutaCreditReductionId, "IRS (FUTA credit reduction)", reduction - paid,
                UsDueDates.WithAnnualReturn(year, holidays), unpaidRuns);
        }
    }

    private static bool IsReductionState(UsFederalRates federal, string state) =>
        federal.Futa.CreditReductions.Any(r => r.Value != 0m && string.Equals(r.Key, state, StringComparison.OrdinalIgnoreCase));

    /// <summary>The state whose unemployment tax the line paid, which is where its FUTA credit comes from.</summary>
    private static string UnemploymentState(PayRunLine line) =>
        line.Us?.Taxes.FirstOrDefault(t => t.Code.StartsWith(UnemploymentPrefix, StringComparison.Ordinal)) is { } unemployment
            ? UsTaxCodes.Normalize(unemployment.Code[UnemploymentPrefix.Length..])
            : UsTaxCodes.Normalize(line.Province);

    /// <summary>The due dates of tax shares: the IRS's from every run's liabilities, FUTA's from what each quarter carries, and the rest from the run's edition.</summary>
    private sealed class Schedule
    {
        private readonly UsPayrollSetup? _setup;
        private readonly UsPayrollRateService _rates;
        private readonly IReadOnlyDictionary<DateTime, UsIrsDue> _irs;
        private readonly IReadOnlyDictionary<(int Year, int Quarter), DateTime> _futa;
        private readonly Dictionary<(string Edition, string Collector), string?> _collectorStates = [];
        private readonly Dictionary<(string Edition, string State), IReadOnlyDictionary<DateTime, DateTime>> _carried = [];
        private readonly CompanyData _data;

        public Schedule(CompanyData data, DateTime asOf, UsPayrollRateService rates, IReadOnlyCollection<Share> shares)
        {
            _data = data;
            _setup = data.Settings.Company.UsPayroll;
            _rates = rates;
            Holidays = UsRemittances.Holidays(rates);
            IrsHolidays = UsRemittances.IrsHolidays(rates);

            var liabilities = data.PayRuns.Where(Counts).SelectMany(run => run.Lines
                .Where(l => l.Us != null)
                .SelectMany(l => l.Us!.Taxes)
                .Where(t => KeyOf(t) == IrsAgencyId)
                .Select(t => new UsIrsLiability(run.PayDate, t.Employee + t.Employer)));
            _irs = UsDueDates.Irs(liabilities, _setup?.IrsDepositSchedule ?? UsIrsDepositSchedule.Monthly, _setup?.FilesForm944 == true,
                RulesFor, IrsHolidays, asOf);

            var futa = shares
                .Where(s => s.Key == FutaAgencyId)
                .GroupBy(s => (s.Run.PayDate.Year, UsDueDates.Quarter(s.Run.PayDate)))
                .ToDictionary(g => g.Key, g => g.Sum(s => s.Amount));
            _futa = UsDueDates.Futa(futa, year => EditionFor(rates, new DateTime(year, 12, 31))?.Federal.Futa.DepositThreshold ?? 0m, IrsHolidays);
        }

        public IReadOnlyCollection<DateTime> Holidays { get; }

        public IReadOnlyCollection<DateTime> IrsHolidays { get; }

        private UsDepositRules RulesFor(DateTime date) => EditionFor(_rates, date)?.Federal.Deposits ?? new UsDepositRules();

        public (DateTime Due, decimal? NextDay) For(Share share)
        {
            var run = share.Run;
            var payDate = run.PayDate.Date;
            var key = share.Key;

            if (key == IrsAgencyId)
            {
                return _irs.TryGetValue(payDate, out var irs)
                    ? (irs.DueDate, irs.NextDay ? RulesFor(payDate).NextDayThreshold : null)
                    : (UsDueDates.Monthly(payDate, IrsHolidays), null);
            }

            if (key == FutaAgencyId)
            {
                return (_futa.TryGetValue((payDate.Year, UsDueDates.Quarter(payDate)), out var futa)
                    ? futa
                    : UsDueDates.WithQuarterlyReturn(payDate, IrsHolidays), null);
            }

            var edition = _rates.GetEdition(run.RateEditionId) ?? _rates.GetForDate(payDate);
            if (key.StartsWith(StatePrefix, StringComparison.Ordinal))
                return (StateDue(edition, key[StatePrefix.Length..], payDate), null);
            if (key.StartsWith(UnemploymentPrefix, StringComparison.Ordinal))
                return (UnemploymentDue(edition, key[UnemploymentPrefix.Length..], payDate), null);
            if (key.StartsWith(LocalPrefix, StringComparison.Ordinal))
            {
                var collectorId = key[LocalPrefix.Length..];
                var collector = edition?.Collectors.FirstOrDefault(c => string.Equals(c.Id, collectorId, StringComparison.OrdinalIgnoreCase));

                // Local tax filed on the state's own withholding return is paid with it, as Indiana's WH-1 and Maryland's MW506 take county tax.
                if (StateFiledWith(edition, collector, payDate) is { } state)
                    return (StateDue(edition, state, payDate), null);

                // Any other collector's first deposit option applies, since Payroll setup keeps no deposit choice for collectors.
                return (UsDueDates.ByRule(collector?.Deposits.FirstOrDefault()?.Due, payDate, Holidays)
                        ?? UsDueDates.WithQuarterlyReturn(payDate, Holidays), null);
            }

            return (ProgramDue(edition, run, key, payDate), null);
        }

        /// <summary>The state withholding deposit for the option Payroll setup shows.</summary>
        private DateTime StateDue(UsPayrollRateTable? edition, string state, DateTime payDate)
        {
            var account = _setup?.States.FirstOrDefault(s => string.Equals(s.State, state, StringComparison.OrdinalIgnoreCase));
            var rates = edition?.StateFor(state, payDate);
            var frequency = UsStateDeposits.Choose(rates, account);
            var option = rates?.Deposits.FirstOrDefault(o => o.Frequency == frequency);
            if (edition != null && option?.MinimumDeposit is { } minimum && minimum > 0m
                && CarriedDue(edition, state, option, minimum).TryGetValue(payDate, out var carried))
                return carried;
            return UsDueDates.ByRule(option?.Due, payDate, Holidays) ?? UsDueDates.ForFrequency(frequency, payDate, Holidays);
        }

        /// <summary>Each pay date's due date for a state option that carries tax until it reaches a minimum, counting the state's own withholding and the local tax filed with it.</summary>
        private IReadOnlyDictionary<DateTime, DateTime> CarriedDue(UsPayrollRateTable edition, string state, UsDepositOption option, decimal minimum)
        {
            var cacheKey = (edition.EditionId, state.ToUpperInvariant());
            if (_carried.TryGetValue(cacheKey, out var cached))
                return cached;

            var liabilities = _data.PayRuns.Where(Counts).SelectMany(run => run.Lines
                .Where(l => l.Us != null)
                .SelectMany(l => l.Us!.Taxes)
                .Where(t => string.Equals(DepositState(run, KeyOf(t)), state, StringComparison.OrdinalIgnoreCase))
                .Select(t => (run.PayDate, t.Employee + t.Employer)));
            var due = UsDueDates.Carried(liabilities, minimum,
                day => UsDueDates.ByRule(option.Due, day, Holidays) ?? UsDueDates.ForFrequency(option.Frequency, day, Holidays), Holidays);
            _carried[cacheKey] = due;
            return due;
        }

        /// <summary>The state whose withholding deposit a tax is paid with, or null when it is paid on its own.</summary>
        private string? DepositState(PayRun run, string key)
        {
            if (key.StartsWith(StatePrefix, StringComparison.Ordinal))
                return key[StatePrefix.Length..];
            if (!key.StartsWith(LocalPrefix, StringComparison.Ordinal))
                return null;

            var edition = _rates.GetEdition(run.RateEditionId) ?? _rates.GetForDate(run.PayDate.Date);
            var collectorId = key[LocalPrefix.Length..];
            var collector = edition?.Collectors.FirstOrDefault(c => string.Equals(c.Id, collectorId, StringComparison.OrdinalIgnoreCase));
            return StateFiledWith(edition, collector, run.PayDate.Date);
        }

        /// <summary>The state whose withholding department is the collector, or null when the collector is a city, county or district office of its own.</summary>
        private string? StateFiledWith(UsPayrollRateTable? edition, UsCollector? collector, DateTime payDate)
        {
            if (edition == null || collector == null)
                return null;

            var cacheKey = (edition.EditionId, collector.Id);
            if (!_collectorStates.TryGetValue(cacheKey, out var state))
            {
                state = edition.LocalAreas.FirstOrDefault(a => string.Equals(a.CollectorId, collector.Id, StringComparison.OrdinalIgnoreCase))?.State;
                _collectorStates[cacheKey] = state;
            }

            var agency = state == null ? null : edition.StateFor(state, payDate)?.WithholdingAgency;
            return agency is { Name.Length: > 0 } && string.Equals(agency.Name, collector.Name, StringComparison.OrdinalIgnoreCase) ? state : null;
        }

        private DateTime UnemploymentDue(UsPayrollRateTable? edition, string state, DateTime payDate) =>
            UsDueDates.ByRule(edition?.StateFor(state, payDate)?.Unemployment.Due, payDate, Holidays)
            ?? UsDueDates.WithQuarterlyReturn(payDate, Holidays);

        /// <summary>A program paid to the state's withholding or unemployment agency is due with that deposit; one with its own agency after the quarter, as paid leave and disability programs are.</summary>
        private DateTime ProgramDue(UsPayrollRateTable? edition, PayRun run, string key, DateTime payDate)
        {
            var program = run.Lines.Where(l => l.Us != null).SelectMany(l => l.Us!.Taxes)
                .FirstOrDefault(t => KeyOf(t) == key && t.Code.StartsWith(ProgramPrefix, StringComparison.Ordinal));
            var parts = program?.Code.Split(':', 3);
            if (parts is { Length: 3 } && edition?.StateFor(parts[1], payDate) is { } state)
            {
                if (SameAgency(key, state.WithholdingAgency.Id))
                    return StateDue(edition, parts[1], payDate);
                if (SameAgency(key, state.UnemploymentAgency.Id))
                    return UnemploymentDue(edition, parts[1], payDate);
            }

            return UsDueDates.WithQuarterlyReturn(payDate, Holidays);
        }

        private static bool SameAgency(string key, string agencyId) =>
            agencyId.Length > 0 && string.Equals(key, agencyId, StringComparison.OrdinalIgnoreCase);
    }
}
