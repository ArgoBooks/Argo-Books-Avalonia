using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Mileage;

namespace ArgoBooks.Core.Services;

/// <summary>
/// Puts a pay run together: works out year-to-date figures, calls the calculator for each
/// employee, and applies the results.
///
/// The calculator itself is pure and knows nothing about company data. This is the layer that
/// feeds it, which keeps the part that must be provably correct free of dependencies.
/// </summary>
public class PayrollService(PayrollRateService? rateService = null)
{
    private readonly PayrollRateService _rates = rateService ?? new PayrollRateService();

    /// <summary>
    /// Builds a draft run for the given pay date. Returns null when no CRA edition covers that
    /// date, which callers must surface rather than working around: calculating with the wrong
    /// edition produces figures that look plausible and are wrong.
    /// </summary>
    public PayRun? CreateDraft(CompanyData data, DateTime payDate, DateTime periodStart, DateTime periodEnd,
                               IEnumerable<string>? employeeIds = null)
    {
        PayrollRateTable? rates = _rates.GetForDate(payDate);
        if (rates == null)
        {
            return null;
        }

        HashSet<string>? only = employeeIds == null ? null : [.. employeeIds];

        var run = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = payDate,
            PeriodStart = periodStart,
            PeriodEnd = periodEnd,
            RateEditionId = rates.EditionId,
            Status = PayRunStatus.Draft,
        };

        foreach (Employee employee in data.Employees.Where(e => !e.IsArchived))
        {
            if (only != null && !only.Contains(employee.Id))
            {
                continue;
            }

            run.Lines.Add(new PayRunLine
            {
                EmployeeId = employee.Id,
                EmployeeName = employee.Name,
                Province = employee.Province,
                PayPeriodsPerYear = employee.PayFrequency.PeriodsPerYear(),
                BasePay = employee.GrossPerPeriod(),
            });
        }

        Recalculate(data, run);
        MileagePayback.FillPayRun(data, run);
        return run;
    }

    /// <summary>
    /// Whether a pay run for this date can be calculated for this province at all.
    ///
    /// The calculator throws for a province it has no table for, which is the right answer for a
    /// pure function and the wrong thing to discover halfway through building a draft. Callers
    /// ask first so they can say whose province is the problem.
    ///
    /// Quebec is supported when the edition carries Quebec data, and is deliberately not looked
    /// for in the provinces dictionary: it is not in there, and checking that dictionary alone
    /// reports a fully supported jurisdiction as missing.
    /// </summary>
    public bool Supports(DateTime payDate, string? province)
    {
        PayrollRateTable? rates = _rates.GetForDate(payDate);
        if (rates == null || string.IsNullOrWhiteSpace(province))
        {
            return false;
        }

        return Payroll.CraFormat.IsQuebec(province)
            ? rates.Quebec != null
            : rates.Provinces.ContainsKey(province);
    }

    /// <summary>
    /// Recomputes every line from its inputs. Only ever called on a draft: an approved run's
    /// figures are frozen so they keep agreeing with the stub the employee was given.
    /// </summary>
    public void Recalculate(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
        {
            return;
        }

        PayrollRateTable? rates = _rates.GetForDate(run.PayDate);
        if (rates == null)
        {
            return;
        }

        foreach (PayRunLine line in run.Lines)
        {
            Employee? employee = data.Employees.FirstOrDefault(e => e.Id == line.EmployeeId);
            if (employee == null)
            {
                continue;
            }

            // An hourly employee's base pay comes from their hours but still has to be stored, because a stub shows the earnings lines adding up to gross.
            if (employee.PayType == PayType.Hourly)
            {
                line.BasePay = Math.Round(line.HoursWorked * employee.PayRate, 2, MidpointRounding.AwayFromZero);
            }

            decimal gross = line.BasePay + line.Bonus + line.VacationPay;

            PayrollYearToDate ytd = YearToDateFor(data, employee.Id, run, includeLaterRuns: true);

            PayrollDeductions d = PayrollCalculator.Calculate(
                new PayrollInput
                {
                    GrossPay = gross,

                    NonPeriodicPay = line.NonPeriodicPay,
                    RegularPayPerPeriod = RegularPayPerPeriod(data, employee, run),
                    Province = employee.Province,
                    PayPeriodsPerYear = employee.PayFrequency.PeriodsPerYear(),
                    FederalClaimAmount = employee.FederalClaimAmount,
                    ProvincialClaimAmount = employee.ProvincialClaimAmount,
                    FederalClaimIsZero = employee.FederalClaimIsZero,
                    ProvincialClaimIsZero = employee.ProvincialClaimIsZero,

                    // Ontario's tax reduction is the only one that reads this. Everywhere else
                    // the term is absent from the formula, so it costs nothing to pass through.
                    Dependants = employee.OntarioDependants,
                    IsCppExempt = employee.IsCppExempt,
                    IsEiExempt = employee.IsEiExempt,
                },
                ytd,
                rates);

            line.CppExempt = employee.IsCppExempt;
            line.EiExempt = employee.IsEiExempt;
            line.GrossPay = d.GrossPay;
            line.CppEmployee = d.CppEmployee;
            line.CppEmployer = d.CppEmployer;
            line.Cpp2Employee = d.Cpp2Employee;
            line.Cpp2Employer = d.Cpp2Employer;
            line.EiEmployee = d.EiEmployee;
            line.EiEmployer = d.EiEmployer;
            line.QpipEmployee = d.QpipEmployee;
            line.QpipEmployer = d.QpipEmployer;
            line.FederalTax = d.FederalTax;
            line.ProvincialTax = d.ProvincialTax;
            line.NetPay = d.NetPay;
        }

        // The rate depends on the whole run's pay, so it is applied once every line's gross pay is known.
        decimal hsfRate = rates.Quebec?.HealthServicesFund is { } hsf ? HealthServicesFundRate(data, run, hsf) : 0m;
        foreach (PayRunLine line in run.Lines)
        {
            line.HsfEmployer = Payroll.CraFormat.IsQuebec(line.Province)
                ? Math.Round(line.GrossPay * hsfRate, 2, MidpointRounding.AwayFromZero)
                : 0m;
        }
    }

    /// <summary>
    /// The health services fund rate for a run (TP-1015.G-V sections 6.1 and 6.6): from the previous
    /// year's total payroll once the company paid Quebec wages in each of the two years before, and
    /// in its first two years from the payroll paid so far this year, including this run.
    /// </summary>
    public static decimal HealthServicesFundRate(CompanyData data, PayRun run, HealthServicesFundRates hsf)
    {
        int year = run.PayDate.Year;
        List<PayRun> counted = data.PayRuns
            .Where(r => r.Status != PayRunStatus.Draft || r.Id == run.Id)
            .ToList();

        bool PaidQuebecWagesIn(int y) => counted.Any(r => r.PayDate.Year == y && r.Lines.Any(l => Payroll.CraFormat.IsQuebec(l.Province) && l.GrossPay > 0));
        decimal PayrollIn(IEnumerable<PayRun> runs) => runs.Sum(r => r.Lines.Sum(l => l.GrossPay));

        decimal total = PaidQuebecWagesIn(year - 1) && PaidQuebecWagesIn(year - 2)
            ? PayrollIn(counted.Where(r => r.PayDate.Year == year - 1))
            : PayrollIn(counted.Where(r => r.PayDate.Year == year && r.PayDate <= run.PayDate));

        bool primaryOrManufacturing = data.Settings.Company.Industry == Models.IndustryNames.Manufacturing;
        return hsf.RateFor(total, primaryOrManufacturing);
    }

    /// <summary>
    /// What the employee is normally paid for a period, which a bonus paid on its own is taxed on
    /// top of.
    ///
    /// A salaried employee's is their salary for the period, which is the regular pay by
    /// definition. An hourly employee has no fixed figure, so it is the regular part of the last
    /// run that actually paid them: their most recent real pay is the best evidence of what the
    /// year's income will look like. With no such run there is nothing to go on, and zero keeps
    /// the old behaviour rather than inventing an income.
    /// </summary>
    private static decimal RegularPayPerPeriod(CompanyData data, Employee employee, PayRun run)
    {
        if (employee.PayType == PayType.Salary)
        {
            return employee.GrossPerPeriod();
        }

        return data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved
                        && r.VoidsPayRunId is not { Length: > 0 }
                        && r.Id != run.Id
                        && r.PayDate <= run.PayDate)
            .OrderByDescending(r => r.PayDate)
            .SelectMany(r => r.Lines.Where(l => l.EmployeeId == employee.Id))
            .Select(l => l.GrossPay - l.NonPeriodicPay)
            .FirstOrDefault(regular => regular > 0);
    }

    /// <summary>
    /// What an employee has already had deducted this calendar year.
    ///
    /// Required rather than optional, because CPP, CPP2 and EI all stop at annual maximums and
    /// cannot be worked out from one period in isolation.
    ///
    /// Everything except drafts counts. A draft has not happened, so counting it would make
    /// the next run under-deduct. A VOIDED run does count, which reads oddly until you notice
    /// that its reversal is also counted: the two cancel to zero, which is the whole point of
    /// writing a reversal. Skipping the voided run as well would subtract it twice and push
    /// the year-to-date below where it was before the run ever existed, so every later run
    /// would over-deduct against a ceiling that had already moved.
    /// </summary>
    /// <param name="includeLaterRuns">
    /// False gives the figures as they stood at <paramref name="excluding"/>'s pay date, which is
    /// what a pay stub prints. True counts the whole year, which is what a calculation needs: the
    /// CPP, EI and QPIP maximums are annual, so a run added late with an earlier pay date still
    /// has to see what later runs already withheld, or the year goes over the maximum.
    /// </param>
    public PayrollYearToDate YearToDateFor(
        CompanyData data, string employeeId, PayRun? excluding = null, bool includeLaterRuns = false)
    {
        var ytd = new PayrollYearToDate { EiEmployeeQuebec = 0m };
        int year = (excluding?.PayDate ?? DateTime.Today).Year;

        foreach (PayRun run in data.PayRuns)
        {
            if (run.Status == PayRunStatus.Draft
                || run.PayDate.Year != year
                || (excluding != null && run.Id == excluding.Id)
                || (excluding != null && !includeLaterRuns && run.PayDate > excluding.PayDate))
            {
                continue;
            }

            foreach (PayRunLine line in run.Lines.Where(l => l.EmployeeId == employeeId))
            {
                ytd.GrossPay += line.GrossPay;
                if (!line.CppExempt)
                    ytd.PensionableEarnings += line.GrossPay;
                ytd.InsurableEarnings += line.GrossPay;
                ytd.CppEmployee += line.CppEmployee;
                ytd.Cpp2Employee += line.Cpp2Employee;
                ytd.EiEmployee += line.EiEmployee;
                if (Payroll.CraFormat.IsQuebec(line.Province))
                    ytd.EiEmployeeQuebec += line.EiEmployee;
                ytd.QpipEmployee += line.QpipEmployee;
                ytd.QpipEmployer += line.QpipEmployer;

                // T4127's B1. A second bonus has to be taxed on top of the first rather than as
                // though it were the only one this year.
                ytd.NonPeriodicPay += line.NonPeriodicPay;
            }
        }

        if (data.Employees.FirstOrDefault(e => e.Id == employeeId) is { } employee
            && employee.EarlierThisYear is { } earlier && earlier.Year == year)
        {
            ytd.GrossPay += earlier.GrossPay;
            ytd.PensionableEarnings += earlier.PensionableEarnings;
            ytd.InsurableEarnings += earlier.InsurableEarnings;
            ytd.CppEmployee += earlier.Cpp;
            ytd.Cpp2Employee += earlier.Cpp2;
            ytd.EiEmployee += earlier.Ei;

            // Earlier pay has no recorded province, so it is read at the rate of where the employee works.
            if (Payroll.CraFormat.IsQuebec(employee.Province))
                ytd.EiEmployeeQuebec += earlier.Ei;
            ytd.QpipEmployee += earlier.Qpip;
        }

        return ytd;
    }

    /// <summary>Whether the review asks for earlier pay: the employee could have been paid this year before the period, yet has no pay this year and no earlier amounts.</summary>
    public bool NeedsEarlierPayReminder(CompanyData data, Employee employee, DateTime periodStart, DateTime payDate)
    {
        if (employee.StartDate is not { } start)
            return false;

        var firstDay = start.Date > new DateTime(payDate.Year, 1, 1) ? start.Date : new DateTime(payDate.Year, 1, 1);
        if (firstDay >= periodStart.Date)
            return false;

        if (employee.EarlierThisYear is { } earlier && earlier.Year == payDate.Year && earlier.GrossPay != 0m)
            return false;

        // A voided run and its reversal paid nothing between them, so only a run that stands counts.
        return !data.PayRuns.Any(r => r.Status == PayRunStatus.Approved
                                      && string.IsNullOrEmpty(r.VoidsPayRunId)
                                      && r.PayDate.Year == payDate.Year
                                      && r.Lines.Any(l => l.EmployeeId == employee.Id));
    }

    /// <summary>
    /// What has to reach CRA next, and by when.
    ///
    /// The deadline is never for the money withheld right now. A regular remitter sends what they
    /// withheld during a month by the 15th of the FOLLOWING month, so in the middle of September
    /// the deadline that has not passed is 15 September and what it covers is AUGUST. Naming
    /// September's figure there would show an amount that is not yet due while hiding the one
    /// that is.
    ///
    /// The due date itself counts as not yet passed. It is the day this matters most: the payment
    /// is due today rather than overdue, and rolling on would tell somebody they had nothing to
    /// pay on the morning they had to pay it.
    ///
    /// Everything except drafts counts, so a voided run and its reversal both appear and cancel,
    /// matching how the year-to-date figures are built.
    /// </summary>
    /// <param name="today">Injected so the boundary can be tested rather than waited for.</param>
    /// <param name="remitterType">
    /// CRA's assigned frequency. Defaults to regular, which is where most small employers sit,
    /// but an accelerated remitter's deadline is up to five weeks earlier and assuming regular
    /// for them reports a date that has already gone by.
    /// </param>
    public static (decimal Amount, DateTime DueDate) NextRemittance(
        IEnumerable<PayRun> runs, DateTime today, RemitterType remitterType = RemitterType.Regular)
    {
        (decimal cra, _, DateTime due) = NextRemittanceByAgency(runs, today, remitterType);
        return (cra, due);
    }

    /// <summary>
    /// <see cref="NextRemittance"/> with the Revenu Quebec share of the same pay dates beside it.
    ///
    /// Two payments to two agencies: Quebec income tax, QPP and QPIP go to Revenu Quebec, and
    /// counting them in CRA's figure asked for money CRA is not owed. The deadline is CRA's.
    /// Revenu Quebec assigns its own schedule, which this app does not record.
    /// </summary>
    public static (decimal Cra, decimal Quebec, DateTime DueDate) NextRemittanceByAgency(
        IEnumerable<PayRun> runs, DateTime today, RemitterType remitterType = RemitterType.Regular,
        IEnumerable<Expense>? expenses = null)
    {
        ArgumentNullException.ThrowIfNull(runs);

        (DateTime start, DateTime end, DateTime dueDate) = NextRemittancePeriod(today.Date, remitterType);

        List<PayRun> recorded = runs.Where(r => r.Status != PayRunStatus.Draft && r.PayDate.Date <= end).ToList();

        // A remittance is paid while the expense that recorded it is in the books, so deleting that expense makes it due again.
        var expenseIds = expenses?.Select(e => e.Id).ToHashSet();
        bool Paid(string? expenseId) => !string.IsNullOrEmpty(expenseId) && (expenseIds == null || expenseIds.Contains(expenseId));

        decimal Due(Func<PayRun, string?> expenseId, Func<PayRun, decimal> amount)
        {
            var unpaid = recorded.Where(r => !Paid(expenseId(r))).ToList();
            var thisPeriod = unpaid.Where(r => r.PayDate.Date >= start).Sum(amount);
            // A run voided after its remittance was paid leaves a credit that comes off the next remittance, as recording one takes it off.
            var earlierCredit = Math.Min(0m, unpaid.Where(r => r.PayDate.Date < start).Sum(amount));
            return Math.Max(0m, thisPeriod + earlierCredit);
        }

        return (Due(r => r.CraRemittanceExpenseId, r => r.CraRemittance),
            Due(r => r.QuebecRemittanceExpenseId, r => r.QuebecRemittance),
            dueDate);
    }

    /// <summary>
    /// The first remitting period whose deadline has not passed, with that deadline.
    ///
    /// Walks forward from well before today rather than computing the period from today's date
    /// directly, because the four schedules divide the calendar differently and only one of them
    /// has a period per month. Scanning keeps the rule for each schedule in one place and the
    /// selection identical across all of them.
    /// </summary>
    internal static (DateTime Start, DateTime End, DateTime Due) NextRemittancePeriod(
        DateTime today, RemitterType remitterType)
    {
        DateTime cursor = new DateTime(today.Year, today.Month, 1).AddMonths(-6);

        // Eighteen months of lookahead. A quarterly period is the longest, so this cannot run out
        // before it finds one, and the bound stops a mistake here becoming an infinite loop.
        for (int i = 0; i < 18; i++)
        {
            foreach ((DateTime start, DateTime end, DateTime due) in PeriodsStartingIn(cursor, remitterType))
            {
                if (due >= today)
                {
                    return (start, end, due);
                }
            }

            cursor = cursor.AddMonths(1);
        }

        DateTime fallback = new DateTime(today.Year, today.Month, 15).AddMonths(1);
        return (fallback.AddMonths(-2), fallback.AddMonths(-1).AddDays(-1), fallback);
    }

    /// <summary>
    /// When the deductions withheld on a given pay date are due.
    ///
    /// Not the same question as <see cref="NextRemittance"/>, which asks which deadline has not
    /// yet passed as of a date. Asking that with a pay date returns the deadline for the PREVIOUS
    /// period whenever the pay date falls before it: a regular remitter paid on 10 August would be
    /// told 15 August, which is July's deadline, when August's deductions are due 15 September.
    /// </summary>
    public static DateTime RemittanceDueFor(DateTime payDate, RemitterType remitterType)
    {
        DateTime date = payDate.Date;
        DateTime cursor = new DateTime(date.Year, date.Month, 1).AddMonths(-1);

        for (int i = 0; i < 4; i++)
        {
            foreach ((DateTime start, DateTime end, DateTime due) in PeriodsStartingIn(cursor, remitterType))
            {
                if (date >= start && date <= end)
                {
                    return due;
                }
            }

            cursor = cursor.AddMonths(1);
        }

        // Unreachable for the four schedules, which tile the calendar without gaps. The regular
        // remitter's rule is the safe answer if one ever does not.
        return new DateTime(date.Year, date.Month, 15).AddMonths(1);
    }

    /// <summary>
    /// The remitting periods that BEGIN in the given month, in deadline order.
    ///
    /// Read from CRA's own table of remitter types. The quarterly dates are the same for both
    /// quarterly categories; only the threshold that puts an employer in one differs.
    /// </summary>
    private static IEnumerable<(DateTime Start, DateTime End, DateTime Due)> PeriodsStartingIn(
        DateTime monthStart, RemitterType remitterType)
    {
        DateTime monthEnd = monthStart.AddMonths(1).AddDays(-1);

        switch (remitterType)
        {
            case RemitterType.Quarterly:
                // Only the first month of a quarter opens one.
                if (monthStart.Month % 3 == 1)
                {
                    DateTime quarterEnd = monthStart.AddMonths(3).AddDays(-1);
                    yield return (monthStart, quarterEnd, new DateTime(quarterEnd.Year, quarterEnd.Month, 15).AddMonths(1));
                }

                break;

            case RemitterType.AcceleratedThreshold1:
                yield return (monthStart, monthStart.AddDays(14), new DateTime(monthStart.Year, monthStart.Month, 25));
                yield return (monthStart.AddDays(15), monthEnd, new DateTime(monthStart.Year, monthStart.Month, 10).AddMonths(1));
                break;

            case RemitterType.AcceleratedThreshold2:
                yield return (monthStart, monthStart.AddDays(6), ThirdWorkingDayAfter(monthStart.AddDays(6)));
                yield return (monthStart.AddDays(7), monthStart.AddDays(13), ThirdWorkingDayAfter(monthStart.AddDays(13)));
                yield return (monthStart.AddDays(14), monthStart.AddDays(20), ThirdWorkingDayAfter(monthStart.AddDays(20)));
                yield return (monthStart.AddDays(21), monthEnd, ThirdWorkingDayAfter(monthEnd));
                break;

            default:
                yield return (monthStart, monthEnd, new DateTime(monthStart.Year, monthStart.Month, 15).AddMonths(1));
                break;
        }
    }

    /// <summary>
    /// Three working days on from a date, counting only weekdays.
    ///
    /// Statutory holidays are NOT skipped, because CRA's list of the ones it recognises varies by
    /// province and is not something this app carries. That makes the date it returns the same or
    /// earlier than the real deadline, never later, which is the safe direction for a figure whose
    /// only job is to stop somebody paying late.
    /// </summary>
    private static DateTime ThirdWorkingDayAfter(DateTime date)
    {
        DateTime result = date;

        for (int counted = 0; counted < 3;)
        {
            result = result.AddDays(1);

            if (result.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                counted++;
            }
        }

        return result;
    }

    /// <summary>
    /// Locks a run without touching the books. Use <see cref="ApproveAndRecord"/> for the
    /// normal path; this exists so the lock and the bookkeeping can be reasoned about apart.
    /// </summary>
    public void Approve(PayRun run)
    {
        if (run.Status != PayRunStatus.Draft)
        {
            return;
        }

        run.Status = PayRunStatus.Approved;
        run.ApprovedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Locks a run and records the wages in the books.
    ///
    /// One expense per employee at NET pay plus any mileage paid back, not gross. The employer makes two separate
    /// withdrawals, the net pay now and the CRA remittance later, and both need somewhere to
    /// land. Recording gross here and the remittance again later would count the deductions
    /// twice. Separate rather than combined because a small employer e-transfers each person
    /// individually, so the bank statement shows separate lines and bank matching has to line
    /// up with them.
    /// </summary>
    /// <returns>The expenses that were created, in line order.</returns>
    public List<Expense> ApproveAndRecord(CompanyData data, PayRun run)
    {
        var created = new List<Expense>();

        if (run.Status != PayRunStatus.Draft)
        {
            return created;
        }

        Approve(run);

        string companyCurrency = string.IsNullOrWhiteSpace(data.Settings.Localization.Currency)
            ? "USD"
            : data.Settings.Localization.Currency;

        // The profit and loss report puts each run's mileage under this category, since it leaves wages expenses out.
        if (run.TotalMileage > 0)
        {
            MileagePayback.EnsureMileageProduct(data);
        }

        // Card tips are paid out with the wages but reported under their own category, so labour cost is not overstated.
        if (run.TotalCardTips != 0)
        {
            PayrollBooks.EnsureTipsCategory(data);
        }

        string symbol = CurrencyInfo.GetSymbol(companyCurrency);
        foreach (PayRunLine line in run.Lines)
        {
            if (line.TotalPaid == 0)
            {
                continue;
            }

            List<string> included = [];
            if (line.CardTips != 0)
            {
                included.Add($"{MoneyFormat.Format(line.CardTips, symbol, 2)} card tips");
            }
            if (line.Mileage != 0)
            {
                included.Add($"{MoneyFormat.Format(line.Mileage, symbol, 2)} mileage");
            }

            string notes = $"Net pay for {run.PeriodStart:yyyy-MM-dd} to {run.PeriodEnd:yyyy-MM-dd} ({run.Id})";
            notes += included.Count > 0 ? $", including {string.Join(" and ", included)}." : ".";

            // Mileage rides in the wages expense because the employee gets it in the same bank transfer.
            Expense expense = TransactionFactory.CreateExpense(data, new TransactionDraft(
                Date: run.PayDate,
                Description: $"Wages - {line.EmployeeName}",
                Total: line.TotalPaid,
                CounterpartyId: null,
                Notes: notes,
                OriginalCurrency: companyCurrency));

            // Pay is worked out in the company's currency.
            UsdConversion.Apply(data, expense, UsdConversion.CachedRate(companyCurrency, run.PayDate));

            data.Expenses.Add(expense);
            line.ExpenseId = expense.Id;
            created.Add(expense);
        }

        MileagePayback.MarkPaidByPayRun(data, run);
        return created;
    }

    /// <summary>
    /// Cancels an approved run by writing a reversing one, rather than deleting. A pay stub may
    /// already be in someone's hands, so the history has to survive the correction.
    /// </summary>
    public PayRun? Void(CompanyData data, PayRun run)
    {
        if (run.Status != PayRunStatus.Approved)
        {
            return null;
        }

        var reversal = new PayRun
        {
            Id = new IdGenerator(data).NextPayRunId(),
            PayDate = run.PayDate,
            PeriodStart = run.PeriodStart,
            PeriodEnd = run.PeriodEnd,
            RateEditionId = run.RateEditionId,
            Status = PayRunStatus.Approved,
            VoidsPayRunId = run.Id,
            ApprovedAt = DateTime.UtcNow,
        };

        foreach (PayRunLine line in run.Lines)
        {
            reversal.Lines.Add(new PayRunLine
            {
                EmployeeId = line.EmployeeId,
                EmployeeName = line.EmployeeName,
                Province = line.Province,
                PayPeriodsPerYear = line.PayPeriodsPerYear,
                CppExempt = line.CppExempt,
                EiExempt = line.EiExempt,
                HoursWorked = -line.HoursWorked,
                BasePay = -line.BasePay,
                Bonus = -line.Bonus,
                VacationPay = -line.VacationPay,
                VacationPaidOut = line.VacationPaidOut,
                GrossPay = -line.GrossPay,
                CppEmployee = -line.CppEmployee,
                CppEmployer = -line.CppEmployer,
                Cpp2Employee = -line.Cpp2Employee,
                Cpp2Employer = -line.Cpp2Employer,
                EiEmployee = -line.EiEmployee,
                EiEmployer = -line.EiEmployer,
                QpipEmployee = -line.QpipEmployee,
                QpipEmployer = -line.QpipEmployer,
                HsfEmployer = -line.HsfEmployer,
                FederalTax = -line.FederalTax,
                ProvincialTax = -line.ProvincialTax,
                NetPay = -line.NetPay,
                Mileage = -line.Mileage,
            });
        }

        // The wage expenses are removed rather than reversed. They were written by this app, not observed in the world, and a voided run is one whose money never left.
        List<Expense> wages = run.Lines
            .Where(l => l.ExpenseId is { Length: > 0 })
            .SelectMany(l => data.Expenses.Where(e => e.Id == l.ExpenseId))
            .ToList();
        RemoveWageExpenses(data, wages);
        foreach (PayRunLine line in run.Lines)
        {
            line.ExpenseId = null;
        }

        run.Status = PayRunStatus.Void;
        data.PayRuns.Add(reversal);
        return reversal;
    }

    /// <summary>
    /// Takes a run's wage expenses out of the books, with any conversion still queued for them,
    /// for a void and for undoing an approval.
    /// </summary>
    public static void RemoveWageExpenses(CompanyData data, IReadOnlyCollection<Expense> expenses)
    {
        foreach (Expense expense in expenses)
        {
            data.Expenses.RemoveRecord(expense);
            UsdConversion.Set(data, UsdConversion.KeyOf(expense), null);
        }
    }

    /// <summary>
    /// Puts wage expenses back into the books, queued again while one still waits for its rate,
    /// for undoing a void and redoing an approval.
    /// </summary>
    public static void RestoreWageExpenses(CompanyData data, IReadOnlyCollection<Expense> expenses)
    {
        foreach (Expense expense in expenses)
        {
            data.Expenses.RestoreRecord(expense);
            UsdConversion.Requeue(data, expense);
        }
    }
}
