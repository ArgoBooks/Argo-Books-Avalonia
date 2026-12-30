using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;

namespace ArgoBooks.Core.Services.Payroll.Sg;

/// <summary>Works out one employee's wage month: pay, CPF with the AW ceiling, the funds and SDL on total wages, deductions and net pay, less what earlier runs that month charged.</summary>
public class SgPayrollEngine : ISgPayrollCalculator
{
    public const string CpfName = "CPF";
    public const string CpfAwTopUpName = "CPF on earlier bonuses";
    public const string CdacName = "CDAC";
    public const string EcfName = "ECF";
    public const string MbmfName = "MBMF";
    public const string SindaName = "SINDA";
    public const string CommunityChestName = "Community Chest";
    public const string SdlName = "SDL";
    public const string SdlRoundingName = "SDL rounding";

    public SgPayResult Calculate(SgPayInput input)
    {
        Employee employee = input.Employee;
        SgEmployee sg = employee.Sg ?? new SgEmployee();
        SgPayLine entered = input.Line.Sg ?? new SgPayLine();
        var wageMonth = new DateTime(input.WageMonth.Year, input.WageMonth.Month, 1);
        List<SgPayLine> sameMonth = [.. input.EarlierThisWageMonth.Where(l => l.EmployeeId == employee.Id && l.Sg != null).Select(l => l.Sg!)];

        SgMonthPay pay = SgEarnings.For(input, sameMonth);
        SgPayLine line = Entered(entered);
        line.WageMonth = wageMonth;
        line.WorkingDays = pay.WorkingDays;
        line.HourlyBasic = pay.HourlyBasic;
        line.DailyBasic = pay.DailyBasic;
        line.DailyGross = pay.DailyGross;
        line.Earnings = [.. pay.Earnings];
        line.Ow = pay.Ow;
        line.Aw = pay.Aw;

        decimal monthOw = pay.Ow + sameMonth.Sum(l => l.Ow);
        decimal monthAw = pay.Aw + sameMonth.Sum(l => l.Aw);
        var notes = new List<SgNote>();
        AddCpf(input, sg, line, sameMonth, monthOw, monthAw, notes);
        AddFunds(input, sg, line, sameMonth, monthOw + monthAw, notes);

        decimal sdl = Math.Max(0m, SgSdl.ForEmployee(input.Rates.Sdl, monthOw + monthAw) - sameMonth.Sum(l => Employer(l, SgStatutoryCodes.Sdl)));
        if (sdl != 0m)
            line.Statutory.Add(Statutory(SgStatutoryCodes.Sdl, SdlName, SgAgencies.Cpf, 0m, sdl, line.Ow + line.Aw));

        decimal net = pay.Gross - line.EmployeeShare - entered.Deductions.Sum(d => d.Amount);
        AddReviewNotes(input, sg, line, pay, sameMonth, monthOw + monthAw, net, notes);
        return new SgPayResult(pay.Gross, net, line, notes);
    }

    /// <summary>Gives the run's first line the sdl-rounding amount that brings the month's SDL down to the whole dollars CPF Board takes, and sends the run's SDL to the agency paid by PayNow when nobody this month has CPF.</summary>
    public void SettleRun(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth, SgPayrollRateTable rates)
    {
        List<SgPayLine> lines = [.. run.Lines.Where(l => l.Sg != null).Select(l => l.Sg!)];
        foreach (SgPayLine line in lines)
            line.Statutory.RemoveAll(s => s.Code == SgStatutoryCodes.SdlRounding);
        if (lines.Count == 0)
            return;

        List<SgPayLine> earlier = [.. earlierThisWageMonth.Where(l => l.Sg != null && !run.Lines.Contains(l)).Select(l => l.Sg!)];
        string agency = NobodyHasCpf(lines, earlier) ? SgAgencies.Swda : SgAgencies.Cpf;
        foreach (PayrollStatutoryLine sdl in lines.SelectMany(l => l.Statutory).Where(s => s.Code == SgStatutoryCodes.Sdl))
        {
            sdl.AgencyId = agency;
            sdl.AgencyName = SgAgencies.Name(agency);
        }

        decimal exact = lines.Concat(earlier).Sum(l => Employer(l, SgStatutoryCodes.Sdl));
        decimal rounding = SgSdl.Payable(exact) - exact - earlier.Sum(l => Employer(l, SgStatutoryCodes.SdlRounding));
        if (rounding != 0m)
            lines[0].Statutory.Add(Statutory(SgStatutoryCodes.SdlRounding, SdlRoundingName, agency, 0m, rounding, 0m));
    }

    /// <summary>The review notes about the whole run rather than one employee: SDL rounded down to the dollar, and SDL paid by PayNow when nobody this month has CPF.</summary>
    public static IReadOnlyList<SgNote> RunNotes(PayRun run, IReadOnlyList<PayRunLine> earlierThisWageMonth)
    {
        List<SgPayLine> lines = [.. run.Lines.Where(l => l.Sg != null).Select(l => l.Sg!)];
        List<SgPayLine> earlier = [.. earlierThisWageMonth.Where(l => l.Sg != null && !run.Lines.Contains(l)).Select(l => l.Sg!)];
        List<PayrollStatutoryLine> levies = [.. lines.SelectMany(l => l.Statutory).Where(s => s.Code is SgStatutoryCodes.Sdl or SgStatutoryCodes.SdlRounding)];
        var notes = new List<SgNote>();
        if (levies.Any(s => s.Code == SgStatutoryCodes.SdlRounding))
            notes.Add(new SgNote(SgNoteKind.SdlRounded, string.Empty, false, lines.Concat(earlier).Sum(l => Employer(l, SgStatutoryCodes.Sdl))));
        if (levies.Count > 0 && levies.All(s => s.AgencyId == SgAgencies.Swda))
            notes.Add(new SgNote(SgNoteKind.SdlPaidDirect, string.Empty, false, levies.Sum(s => s.Employer)));
        return notes;
    }

    private static void AddCpf(SgPayInput input, SgEmployee sg, SgPayLine line, List<SgPayLine> sameMonth, decimal monthOw, decimal monthAw, List<SgNote> notes)
    {
        SgCpfRates cpf = input.Rates.Cpf;
        if (SgCpfTables.RateFor(cpf, sg, line.WageMonth) is not { } rate)
            return;

        line.CpfTable = rate.TableId;
        line.CpfBand = rate.Band;
        Employee employee = input.Employee;
        List<SgCpfMonth> earlier = EarlierMonths(input, sg, line.WageMonth);
        decimal owSubjectEarlier = earlier.Sum(m => Math.Min(m.Ow, cpf.OwCeiling));
        decimal owSubject = Math.Min(monthOw, cpf.OwCeiling);
        bool recompute = IsRecomputeMonth(employee, line.WageMonth);

        // In the recompute month every earlier bonus has first claim on the corrected ceiling, so this month's AW only gets what they leave.
        decimal awEarlier = recompute ? earlier.Sum(m => Math.Max(m.Aw, 0m)) : earlier.Sum(m => m.AwSubject);
        decimal left = SgAwCeiling.Estimate(cpf, owSubjectEarlier, owSubject, MonthsLeft(employee, line.WageMonth), awEarlier);
        SgCpfAmount month = SgCpf.Contribution(cpf, rate, monthOw, monthAw, left);

        line.OwSubject = month.OwSubject - sameMonth.Sum(l => l.OwSubject);
        line.AwSubject = month.AwSubject - sameMonth.Sum(l => l.AwSubject);
        line.CpfTotal = Math.Max(0m, month.Total - sameMonth.Sum(l => l.CpfTotal));
        line.CpfEmployee = Math.Clamp(month.Employee - sameMonth.Sum(l => l.CpfEmployee), 0m, line.CpfTotal);
        if (line.CpfTotal != 0m)
            line.Statutory.Add(Statutory(SgStatutoryCodes.Cpf, CpfName, SgAgencies.Cpf, line.CpfEmployee, line.CpfEmployer, line.OwSubject + line.AwSubject));

        if (recompute)
        {
            SgAwRecompute redo = SgAwCeiling.Recompute(cpf, earlier, Math.Max(0m, cpf.AnnualCeiling - owSubjectEarlier - owSubject));
            line.AwTopUp = TopUpsLeft(redo.TopUps, sameMonth);
            line.ExcessCpf = Math.Max(0m, redo.Excess - sameMonth.Sum(l => l.ExcessCpf));
            decimal topUp = line.AwTopUp.Sum(t => t.Total), topUpEmployee = line.AwTopUp.Sum(t => t.Employee);
            if (topUp != 0m)
            {
                line.Statutory.Add(Statutory(SgStatutoryCodes.CpfAwTopUp, CpfAwTopUpName, SgAgencies.Cpf, topUpEmployee, topUp - topUpEmployee, 0m));
                notes.Add(new SgNote(SgNoteKind.AwTopUp, employee.Id, false, topUp));
            }

            if (line.ExcessCpf != 0m)
                notes.Add(new SgNote(SgNoteKind.ExcessCpf, employee.Id, false, line.ExcessCpf));
        }

        if (monthAw > 0m && month.AwSubject < monthAw)
            notes.Add(new SgNote(SgNoteKind.AwCeilingReached, employee.Id, false, month.AwSubject));

        if (SgCpfTables.RateFor(cpf, sg, line.WageMonth.AddMonths(-1)) is { } before && before.TableId == rate.TableId && before.Band != rate.Band)
            notes.Add(new SgNote(SgNoteKind.NewAgeBand, employee.Id, false, SgCpfTables.AgeAbove(sg.DateOfBirth!.Value, line.WageMonth), line.WageMonth, rate.Band));

        if (sg.Citizenship == SgCitizenship.PermanentResident && rate.TableId != "1" && sg.PrSince is { } prSince)
        {
            int year = SgCpfTables.PrYear(prSince, line.WageMonth);
            DateTime anniversary = prSince.AddYears(year);
            notes.Add(new SgNote(SgNoteKind.PrYear, employee.Id, false, year, new DateTime(anniversary.Year, anniversary.Month, 1).AddMonths(1).AddDays(-1), rate.TableId));
        }
    }

    /// <summary>The year's earlier months from earlier lines or the months typed in, each with the AW that has had CPF, counting what an earlier recompute topped up.</summary>
    private static List<SgCpfMonth> EarlierMonths(SgPayInput input, SgEmployee sg, DateTime wageMonth)
    {
        SgCpfRates cpf = input.Rates.Cpf;
        Dictionary<int, List<SgPayLine>> lines = input.EarlierThisYear
            .Where(l => l.EmployeeId == input.Employee.Id && l.Sg is { } s && s.WageMonth.Year == wageMonth.Year && s.WageMonth.Month < wageMonth.Month)
            .GroupBy(l => l.Sg!.WageMonth.Month)
            .ToDictionary(g => g.Key, g => g.Select(l => l.Sg!).ToList());

        var months = new List<SgCpfMonth>();
        int settled = 0;
        decimal owSoFar = 0m, awSoFar = 0m;
        for (int m = 1; m < wageMonth.Month; m++)
        {
            var date = new DateTime(wageMonth.Year, m, 1);
            SgCpfMonth? month;
            if (lines.TryGetValue(m, out List<SgPayLine>? paid))
            {
                SgCpfRate? rate = paid.LastOrDefault(l => l.CpfTable != null) is { } withTable ? StoredRate(cpf, withTable) ?? SgCpfTables.RateFor(cpf, sg, date) : null;
                month = rate is null ? null : new SgCpfMonth(date, paid.Sum(l => l.Ow), paid.Sum(l => l.Aw), paid.Sum(l => l.AwSubject), paid.Sum(l => l.CpfTotal), paid.Sum(l => l.CpfEmployee), rate);
                if (month != null && paid.Any(l => l.AwTopUp.Count > 0 || l.ExcessCpf != 0m))
                    settled = months.Count + 1;
            }
            else
            {
                List<SgEarlierMonth> typed = [.. sg.EarlierMonths.Where(e => e.Month.Year == wageMonth.Year && e.Month.Month == m)];
                SgCpfRate? rate = typed.Count == 0 ? null : SgCpfTables.RateFor(cpf, sg, date);
                decimal ow = typed.Sum(e => e.Ow), aw = typed.Sum(e => e.Aw);
                // The typed months don't say how much AW had CPF, so it is what CPF's estimate would have allowed at the time.
                decimal awSubject = rate is null ? 0m : Math.Min(aw, SgAwCeiling.Estimate(cpf, owSoFar, ow, MonthsLeft(input.Employee, date), awSoFar));
                month = rate is null ? null : new SgCpfMonth(date, ow, aw, awSubject, typed.Sum(e => e.CpfEmployee + e.CpfEmployer), typed.Sum(e => e.CpfEmployee), rate);
            }

            if (month is null)
                continue;
            months.Add(month);
            owSoFar += Math.Min(month.Ow, cpf.OwCeiling);
            awSoFar += month.AwSubject;
        }

        if (settled > 0)
        {
            decimal ceiling = Math.Max(0m, cpf.AnnualCeiling - months.Take(settled).Sum(m => Math.Min(m.Ow, cpf.OwCeiling)));
            for (int i = 0; i < settled; i++)
            {
                decimal share = Math.Min(Math.Max(months[i].Aw, 0m), ceiling);
                ceiling -= share;
                months[i] = months[i] with { AwSubject = share };
            }
        }

        return months;
    }

    /// <summary>December, or the month of the last day when that is earlier in the year, when CPF asks for the AW ceiling to be worked out again.</summary>
    private static bool IsRecomputeMonth(Employee employee, DateTime wageMonth) => SgEarnings.LastDay(employee) switch
    {
        { } last when last.Year == wageMonth.Year => last.Month == wageMonth.Month,
        { } last when last.Year < wageMonth.Year => false,
        _ => wageMonth.Month == 12,
    };

    /// <summary>This month and the rest of the year, or up to the month of the last day; only this month once the employee has left.</summary>
    private static int MonthsLeft(Employee employee, DateTime wageMonth) => SgEarnings.LastDay(employee) switch
    {
        { } last when last.Year == wageMonth.Year => Math.Max(1, last.Month - wageMonth.Month + 1),
        { } last when last.Year < wageMonth.Year => 1,
        _ => 13 - wageMonth.Month,
    };

    private static SgCpfRate? StoredRate(SgCpfRates cpf, SgPayLine line) =>
        cpf.Tables.FirstOrDefault(t => t.Id == line.CpfTable)?.Bands.FirstOrDefault(b => b.Label == line.CpfBand) is { } band
            ? new SgCpfRate(line.CpfTable!, band.Label, band.Employer, band.Employee, band.PhaseIn)
            : null;

    private static List<SgAwTopUpMonth> TopUpsLeft(IReadOnlyList<SgAwTopUpMonth> topUps, List<SgPayLine> sameMonth)
    {
        var left = new List<SgAwTopUpMonth>();
        foreach (SgAwTopUpMonth topUp in topUps)
        {
            List<SgAwTopUpMonth> charged = [.. sameMonth.SelectMany(l => l.AwTopUp).Where(t => t.Month == topUp.Month)];
            decimal total = topUp.Total - charged.Sum(t => t.Total), employee = topUp.Employee - charged.Sum(t => t.Employee);
            if (total != 0m || employee != 0m)
                left.Add(new SgAwTopUpMonth { Month = topUp.Month, Total = total, Employee = employee });
        }

        return left;
    }

    private static void AddFunds(SgPayInput input, SgEmployee sg, SgPayLine line, List<SgPayLine> sameMonth, decimal monthWages, List<SgNote> notes)
    {
        foreach (SgFundAmount fund in SgFunds.For(input.Rates.Funds, sg, monthWages))
        {
            if (fund.Fund == SgFund.CommunityChest && !input.Setup.CommunityChest)
                continue;

            (string code, string name) = fund.Fund switch
            {
                SgFund.Cdac => (SgStatutoryCodes.Cdac, CdacName),
                SgFund.Ecf => (SgStatutoryCodes.Ecf, EcfName),
                SgFund.Mbmf => (SgStatutoryCodes.Mbmf, MbmfName),
                SgFund.Sinda => (SgStatutoryCodes.Sinda, SindaName),
                _ => (SgStatutoryCodes.CommunityChest, CommunityChestName),
            };
            decimal amount = Math.Max(0m, fund.Amount - sameMonth.Sum(l => EmployeeShare(l, code)));
            if (fund.Fund == SgFund.Mbmf)
                line.MbmfMendaki = Math.Clamp(fund.Mendaki - sameMonth.Sum(l => l.MbmfMendaki), 0m, amount);
            if (amount == 0m)
                continue;

            line.Statutory.Add(Statutory(code, name, fund.AgencyId, amount, 0m, line.Ow + line.Aw));
            if (fund.AgencyId != SgAgencies.Cpf)
                notes.Add(new SgNote(SgNoteKind.FundPaidDirect, input.Employee.Id, false, amount, Detail: code));
        }
    }

    private static void AddReviewNotes(SgPayInput input, SgEmployee sg, SgPayLine line, SgMonthPay pay, List<SgPayLine> sameMonth, decimal monthWages, decimal net, List<SgNote> notes)
    {
        string id = input.Employee.Id;
        SgPayrollRateTable rates = input.Rates;
        if (string.IsNullOrWhiteSpace(input.Setup.Uen) || string.IsNullOrWhiteSpace(input.Setup.CpfSubmissionNumber))
            notes.Add(new SgNote(SgNoteKind.MissingSetup, id, true));
        if (SgIds.Check(sg.IdNumber).CheckLetter == false)
            notes.Add(new SgNote(SgNoteKind.BadIdCheckLetter, id, true));

        if (sg.Citizenship == SgCitizenship.Foreigner)
        {
            if (monthWages > 0m)
                notes.Add(new SgNote(SgNoteKind.NoCpfForeigner, id, false));
        }
        else
        {
            if (sg.DateOfBirth is null)
                notes.Add(new SgNote(SgNoteKind.MissingDateOfBirth, id, true));
            if (sg.Citizenship == SgCitizenship.PermanentResident && sg.PrSince is null)
                notes.Add(new SgNote(SgNoteKind.MissingPrSince, id, true));
        }

        decimal overtimeHours = line.OvertimeHours + sameMonth.Sum(l => l.OvertimeHours);
        if (overtimeHours > rates.EmploymentAct.MonthlyOvertimeLimit)
            notes.Add(new SgNote(SgNoteKind.OvertimeOver72, id, false, overtimeHours));

        DateTime monthEnd = line.WageMonth.AddMonths(1).AddDays(-1);
        decimal bonuses = pay.Earnings.Where(e => e.Cpf == SgCpfWage.Additional && e.Role != SgItemRole.LeaveNotTaken).Sum(e => e.Amount);
        if (bonuses > 0m && input.PayDate.Date > monthEnd)
            notes.Add(new SgNote(SgNoteKind.BonusAfterMonth, id, false, bonuses, monthEnd));
        if (input.PayDate.Date > monthEnd.AddDays(rates.EmploymentAct.PayWithinDays))
            notes.Add(new SgNote(SgNoteKind.PayDateLate, id, false, Date: monthEnd.AddDays(rates.EmploymentAct.PayWithinDays)));

        // The 50% limit doesn't apply to a final pay, which is the one made in the month of the last day.
        bool finalPay = SgEarnings.LastDay(input.Employee) is { } last && last.Year == line.WageMonth.Year && last.Month == line.WageMonth.Month;
        if (SgEmploymentAct.DeductionProblems(rates.EmploymentAct, pay.Gross, line.Deductions, finalPay).Count > 0)
            notes.Add(new SgNote(SgNoteKind.DeductionOverLimit, id, false, line.Deductions.Sum(d => d.Amount)));

        if (line.HeldForTaxClearance)
            notes.Add(new SgNote(SgNoteKind.HeldForTaxClearance, id, false, net));
    }

    private static bool NobodyHasCpf(IEnumerable<SgPayLine> lines, IEnumerable<SgPayLine> earlier) =>
        lines.Concat(earlier).SelectMany(l => l.Statutory).Where(s => s.Code is SgStatutoryCodes.Cpf or SgStatutoryCodes.CpfAwTopUp).Sum(s => s.Employee + s.Employer) <= 0m;

    // A fresh line keeps only what was entered for the month, so a recalculation never builds on its own earlier results.
    private static SgPayLine Entered(SgPayLine entered) => new()
    {
        DaysWorked = entered.DaysWorked,
        Hours = entered.Hours,
        OvertimeHours = entered.OvertimeHours,
        RestDays = new SgRestDays
        {
            EmployerFull = entered.RestDays.EmployerFull,
            EmployerHalf = entered.RestDays.EmployerHalf,
            EmployeeFull = entered.RestDays.EmployeeFull,
            EmployeeHalf = entered.RestDays.EmployeeHalf,
        },
        HolidaysWorked = entered.HolidaysWorked,
        LeaveNotTakenDays = entered.LeaveNotTakenDays,
        OneOffs = [.. entered.OneOffs],
        Deductions = [.. entered.Deductions],
        HeldForTaxClearance = entered.HeldForTaxClearance,
    };

    private static decimal EmployeeShare(SgPayLine line, string code) => line.Statutory.Where(s => s.Code == code).Sum(s => s.Employee);

    private static decimal Employer(SgPayLine line, string code) => line.Statutory.Where(s => s.Code == code).Sum(s => s.Employer);

    private static PayrollStatutoryLine Statutory(string code, string name, string agency, decimal employee, decimal employer, decimal wages) => new()
    {
        Code = code,
        Name = name,
        AgencyId = agency,
        AgencyName = SgAgencies.Name(agency),
        Employee = employee,
        Employer = employer,
        Wages = wages,
    };
}
