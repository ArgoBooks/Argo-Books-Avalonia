using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>What the bakery owes CPF Board and MUIS for each month of design 3.2 and 3.3, and recording that it paid them (design P8 and 4.9).</summary>
public class SgRemittancesTests
{
    private static readonly DateTime January14 = new(2027, 1, 14);
    private static readonly DateTime January20 = new(2027, 1, 20);

    private static (string Code, decimal Amount)[] Codes(SgDue due) => [.. due.ByPaymentCode.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (c.Key, c.Value))];

    private static SgDue Owed(CompanyData data, string agencyId, DateTime month) =>
        SgRemittances.Dues(data, month.Year, SgSampleRuns.Rates).Single(d => d.AgencyId == agencyId && d.WageMonth == month && !d.IsPaid);

    private static CompanyData PaidToNovember()
    {
        CompanyData data = SgSampleRuns.Company();
        SgSampleRuns.PayOctoberAndNovember(data);
        return data;
    }

    [Fact]
    public void December_OwesCpfBoardByPaymentCode_AndMuis_On14January()
    {
        CompanyData data = PaidToNovember();

        IReadOnlyList<SgDue> dues = SgRemittances.Dues(data, 2026, SgSampleRuns.Rates);

        Assert.Equal(
            [(October, "cpf", true), (October, "muis", true), (November, "cpf", true), (November, "muis", true), (December, "cpf", false), (December, "muis", false)],
            dues.Select(d => (d.WageMonth, d.AgencyId, d.IsPaid)).ToArray());

        SgDue cpf = Owed(data, SgAgencies.Cpf, December);
        Assert.Equal(("CPF Board", 14_231.50m, January14), (cpf.AgencyName, cpf.Amount, cpf.DueOn));
        Assert.Equal([("01", 14_103.00m), ("02", 48.00m), ("03", 9.00m), ("04", 4.50m), ("05", 4.00m), ("11", 63.00m)], Codes(cpf));
        Assert.Equal("PR-0003", Assert.Single(cpf.Runs).Id);

        SgDue muis = Owed(data, SgAgencies.Muis, December);
        Assert.Equal(("MUIS", 6.50m, January14), (muis.AgencyName, muis.Amount, muis.DueOn));
        Assert.Equal([("02", 6.50m)], Codes(muis));

        // October's 14 November was a Saturday, so it was due on Monday 16 November and paid early on the 13th.
        SgDue october = dues[0];
        Assert.Equal((8_449.50m, new DateTime(2026, 11, 16), new DateTime(2026, 11, 13)), (october.Amount, october.DueOn, october.Paid!.PaidOn));
        Assert.Equal((4.50m, new DateTime(2026, 12, 14)), (dues[3].Amount, dues[3].Paid!.PaidOn));
    }

    [Fact]
    public void RecordingCpfOn14January_MakesOneExpense_AndClearsItFromWhatIsOwed()
    {
        CompanyData data = PaidToNovember();
        PayRun december = data.PayRuns.Single(r => r.Id == "PR-0003");
        Assert.Equal(14_238.00m, PayrollBooks.OwingAsOf(data, DecemberPayDate).Sum(o => o.Amount));

        IReadOnlyList<Expense> expenses = SgRemittances.Record(data, SgAgencies.Cpf, December, January14, " EZPAY-0114 ", 0m);

        Expense expense = Assert.Single(expenses);
        Assert.Equal((14_231.50m, January14, "Payroll remittance - CPF Board", "EZPAY-0114"), (expense.Total, expense.Date, expense.Description, expense.ReferenceNumber));
        Assert.Contains(expense, data.Expenses);
        Assert.Contains(expense.Id, PayrollBooks.ExpenseIds(data));
        Assert.Equal(expense.Id, december.SgRemittanceExpenseIds![SgAgencies.Cpf]);
        Assert.Equal(6.50m, PayrollBooks.OwingAsOf(data, January14).Sum(o => o.Amount));

        PayrollPayment payment = data.SgPayrollFilings!.Payments.Single(p => p.ExpenseId == expense.Id);
        Assert.Equal((SgAgencies.Cpf, December, DecemberPayDate, January14, 14_231.50m, "EZPAY-0114", 0m, (string?)null),
            (payment.AgencyId, payment.PeriodStart, payment.PeriodEnd, payment.PaidOn, payment.Amount, payment.Reference, payment.Interest, payment.InterestExpenseId));
        SgDue paid = SgRemittances.Dues(data, 2026, SgSampleRuns.Rates).Single(d => d.AgencyId == SgAgencies.Cpf && d.WageMonth == December);
        Assert.Equal(payment, paid.Paid);

        SgRemittances.Record(data, SgAgencies.Muis, December, January14, null, 0m);
        Assert.Equal(0m, PayrollBooks.OwingAsOf(data, January14).Sum(o => o.Amount));
    }

    [Fact]
    public void PayingOn20January_AddsTheLateInterestAsAnOrdinaryExpense()
    {
        CompanyData data = PaidToNovember();
        SgDue cpf = Owed(data, SgAgencies.Cpf, December);

        // 14,103 of CPF for 19 days of January's 31 at 1.5% a month is 129.65, rounded down; nothing is charged on the due date, and MUIS charges none.
        Assert.Equal(0m, SgRemittances.LateInterest(cpf, January14, SgSampleRuns.Rates));
        Assert.Equal(129m, SgRemittances.LateInterest(cpf, January20, SgSampleRuns.Rates));
        Assert.Equal(0m, SgRemittances.LateInterest(Owed(data, SgAgencies.Muis, December), January20, SgSampleRuns.Rates));

        IReadOnlyList<Expense> expenses = SgRemittances.Record(data, SgAgencies.Cpf, December, January20, null, 129m);

        Assert.Equal(2, expenses.Count);
        Assert.Equal((14_231.50m, 129m), (expenses[0].Total, expenses[1].Total));
        Assert.Equal(("CPF Board late payment interest", January20), (expenses[1].Description, expenses[1].Date));
        HashSet<string> payroll = PayrollBooks.ExpenseIds(data);
        Assert.Contains(expenses[0].Id, payroll);
        Assert.DoesNotContain(expenses[1].Id, payroll);
        PayrollPayment payment = data.SgPayrollFilings!.Payments.Single(p => p.ExpenseId == expenses[0].Id);
        Assert.Equal((129m, expenses[1].Id), (payment.Interest, payment.InterestExpenseId));
    }

    [Fact]
    public void Undo_TakesThePaymentBack_AndRedoPutsItBack()
    {
        CompanyData data = PaidToNovember();
        PayRun december = data.PayRuns.Single(r => r.Id == "PR-0003");
        int expensesBefore = data.Expenses.Count, paymentsBefore = data.SgPayrollFilings!.Payments.Count;

        SgRemittanceRecorded recorded = SgRemittances.RecordPayment(data, SgAgencies.Cpf, December, January20, null, 129m)!;
        SgRemittances.Undo(data, recorded);

        Assert.Equal((expensesBefore, paymentsBefore), (data.Expenses.Count, data.SgPayrollFilings!.Payments.Count));
        Assert.Null(december.SgRemittanceExpenseIds);
        Assert.Equal(14_231.50m, Owed(data, SgAgencies.Cpf, December).Amount);

        SgRemittances.Redo(data, recorded);

        Assert.Equal(expensesBefore + 2, data.Expenses.Count);
        Assert.Equal(recorded.Expense.Id, december.SgRemittanceExpenseIds![SgAgencies.Cpf]);
        Assert.Contains(recorded.Payment, data.SgPayrollFilings.Payments);
        Assert.DoesNotContain(SgRemittances.Dues(data, 2026, SgSampleRuns.Rates), d => d.WageMonth == December && d.AgencyId == SgAgencies.Cpf && !d.IsPaid);
    }

    [Fact]
    public void ASecondDecemberRunAfterPaying_OwesOnlyItsOwnCpf_AndRecordingItLinksOnlyThatRun()
    {
        CompanyData data = PaidToNovember();
        Expense first = Assert.Single(SgRemittances.Record(data, SgAgencies.Cpf, December, January14, null, 0m));

        // Design 10.1: Tan's further 1,000 bonus in a second December run adds CPF of 370, 200 of it his.
        PayRun second = SgSampleRuns.Run("PR-0004", December, DecemberPayDate,
            SgSampleRuns.Line(TanId, "Tan Wei Ming", December, 1_000m, 800m, SgSampleRuns.Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, 200m, 170m)));
        data.PayRuns.Add(second);

        List<SgDue> december = [.. SgRemittances.Dues(data, 2026, SgSampleRuns.Rates).Where(d => d.WageMonth == December && d.AgencyId == SgAgencies.Cpf)];
        Assert.Equal([(14_231.50m, true), (370m, false)], december.Select(d => (d.Amount, d.IsPaid)).ToArray());

        Expense extra = Assert.Single(SgRemittances.Record(data, SgAgencies.Cpf, December, January14, null, 0m));
        Assert.Equal(370m, extra.Total);
        Assert.Equal(extra.Id, second.SgRemittanceExpenseIds![SgAgencies.Cpf]);
        Assert.Equal(first.Id, data.PayRuns.Single(r => r.Id == "PR-0003").SgRemittanceExpenseIds![SgAgencies.Cpf]);
        Assert.Empty(SgRemittances.Record(data, SgAgencies.Cpf, December, January14, null, 0m));
    }

    [Fact]
    public void AVoidedRun_CancelsAgainstItsReversal_UnlessItWasPaid()
    {
        CompanyData unpaid = PaidToNovember();
        SgSampleRuns.VoidDecemberAndRunItAgain(unpaid);

        Assert.Equal(14_231.50m, Owed(unpaid, SgAgencies.Cpf, December).Amount);
        Assert.Equal("PR-0005", Assert.Single(Owed(unpaid, SgAgencies.Cpf, December).Runs).Id);

        // Once the voided run was paid, its reversal's credit nets the replacement to nothing, so nothing more is owed.
        CompanyData paid = PaidToNovember();
        SgRemittances.Record(paid, SgAgencies.Cpf, December, January14, null, 0m);
        SgSampleRuns.VoidDecemberAndRunItAgain(paid);

        List<SgDue> december = [.. SgRemittances.Dues(paid, 2026, SgSampleRuns.Rates).Where(d => d.WageMonth == December && d.AgencyId == SgAgencies.Cpf)];
        Assert.Equal([(14_231.50m, true)], december.Select(d => (d.Amount, d.IsPaid)).ToArray());
        Assert.Equal(6.50m, PayrollBooks.OwingAsOf(paid, January14).Sum(o => o.Amount));
    }
}

/// <summary>The bakery's October, November and December 2026 pay runs typed in from design 3.2 and 3.3: each line's gross, net and statutory amounts, with the SDL rounding on Farah's line.</summary>
internal static class SgSampleRuns
{
    // An empty cache folder, so only the editions built into the app are read.
    private static readonly Lazy<SgPayrollRateService> BuiltIn = new(() =>
        new SgPayrollRateService(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-sg-runs-" + Guid.NewGuid().ToString("N")))));

    public static SgPayrollRateService Rates => BuiltIn.Value;

    /// <summary>The bakery from <see cref="SgSampleStaff.Company"/> with October (PR-0001), November (PR-0002) and December (PR-0003) approved and nothing paid.</summary>
    public static CompanyData Company()
    {
        CompanyData data = SgSampleStaff.Company();
        data.PayRuns.Add(NormalMonth("PR-0001", October, OctoberPayDate));
        data.PayRuns.Add(NormalMonth("PR-0002", November, NovemberPayDate));
        data.PayRuns.Add(DecemberRun("PR-0003"));
        return data;
    }

    /// <summary>October's CPF and MUIS paid on Friday 13 November and November's on Monday 14 December, as design 3.2 says.</summary>
    public static void PayOctoberAndNovember(CompanyData data)
    {
        foreach ((DateTime month, DateTime paidOn) in new[] { (October, new DateTime(2026, 11, 13)), (November, new DateTime(2026, 12, 14)) })
        {
            SgRemittances.Record(data, SgAgencies.Cpf, month, paidOn, null, 0m);
            SgRemittances.Record(data, SgAgencies.Muis, month, paidOn, null, 0m);
        }
    }

    /// <summary>Voids December's run with a reversal (PR-0004) and runs the month again (PR-0005).</summary>
    public static void VoidDecemberAndRunItAgain(CompanyData data)
    {
        PayRun december = data.PayRuns.Single(r => r.Id == "PR-0003");
        december.Status = PayRunStatus.Void;
        PayRun reversal = DecemberRun("PR-0004");
        reversal.VoidsPayRunId = december.Id;
        foreach (PayRunLine line in reversal.Lines)
        {
            line.GrossPay = -line.GrossPay;
            line.NetPay = -line.NetPay;
            line.Sg!.Statutory = [.. line.Sg.Statutory.Select(s => s.Negated())];
        }

        data.PayRuns.Add(reversal);
        data.PayRuns.Add(DecemberRun("PR-0005"));
    }

    /// <summary>October or November from design 3.2: total CPF 8,344, funds 56.00, SDL 54.38 rounded to 54.</summary>
    public static PayRun NormalMonth(string id, DateTime month, DateTime payDate) => Run(id, month, payDate,
        Line(FarahId, "Farah Rahman", month, 9_000m, 7_376m, Cpf(1_600m, 1_360m), Fund(SgStatutoryCodes.Mbmf, 24.00m), Sdl(11.25m), SdlRounding(-0.38m)),
        Line(TanId, "Tan Wei Ming", month, 5_200m, 4_158m, Cpf(1_040m, 884m), Fund(SgStatutoryCodes.Cdac, 2.00m), Sdl(11.25m)),
        Line(NurulId, "Nurul Huda binte Ismail", month, 3_350m, 2_665m, Cpf(670m, 570m), Fund(SgStatutoryCodes.Mbmf, 15.00m), Sdl(8.38m)),
        Line(ArjunId, "Arjun s/o Ramasamy", month, 2_400m, 1_963m, Cpf(432m, 384m), Fund(SgStatutoryCodes.Sinda, 5.00m), Sdl(6.00m)),
        Line(ChenId, "Chen Mei Ling", month, 4_000m, 3_398.50m, Cpf(600m, 360m), Fund(SgStatutoryCodes.Cdac, 1.50m), Sdl(10.00m)),
        Line(DanielId, "Daniel Pereira", month, 1_200m, 956m, Cpf(240m, 204m), Fund(SgStatutoryCodes.Ecf, 4.00m), Sdl(3.00m)),
        Line(RizalId, "Rizal bin Hamzah", month, 1_800m, 1_795.50m, Fund(SgStatutoryCodes.Mbmf, 4.50m, SgAgencies.Muis), Sdl(4.50m)));

    /// <summary>December from design 3.3: total CPF 14,103, funds 72.00, SDL 63.55 rounded to 63.</summary>
    public static PayRun DecemberRun(string id) => Run(id, December, DecemberPayDate,
        Line(FarahId, "Farah Rahman", December, 18_000m, 15_174m, Cpf(2_800m, 2_380m), Fund(SgStatutoryCodes.Mbmf, 26.00m), Sdl(11.25m), SdlRounding(-0.55m)),
        Line(TanId, "Tan Wei Ming", December, 10_400m, 8_317m, Cpf(2_080m, 1_768m), Fund(SgStatutoryCodes.Cdac, 3.00m), Sdl(11.25m)),
        Line(NurulId, "Nurul Huda binte Ismail", December, 6_550m, 5_218m, Cpf(1_310m, 1_114m), Fund(SgStatutoryCodes.Mbmf, 22.00m), Sdl(11.25m)),
        Line(ArjunId, "Arjun s/o Ramasamy", December, 4_988.90m, 4_356.90m, Cpf(623m, 624m), Fund(SgStatutoryCodes.Sinda, 9.00m), Sdl(11.25m)),
        Line(ChenId, "Chen Mei Ling", December, 4_000m, 3_398.50m, Cpf(600m, 360m), Fund(SgStatutoryCodes.Cdac, 1.50m), Sdl(10.00m)),
        Line(DanielId, "Daniel Pereira", December, 1_200m, 956m, Cpf(240m, 204m), Fund(SgStatutoryCodes.Ecf, 4.00m), Sdl(3.00m)),
        Line(RizalId, "Rizal bin Hamzah", December, 2_221.66m, 2_215.16m, Fund(SgStatutoryCodes.Mbmf, 6.50m, SgAgencies.Muis), Sdl(5.55m)));

    public static PayRun Run(string id, DateTime month, DateTime payDate, params PayRunLine[] lines) => new()
    {
        Id = id,
        PayDate = payDate,
        PeriodStart = month,
        PeriodEnd = month.AddMonths(1).AddDays(-1),
        Status = PayRunStatus.Approved,
        RateEditionId = $"SG-{month.Year}",
        ApprovedAt = payDate,
        Lines = [.. lines],
    };

    public static PayRunLine Line(string employeeId, string name, DateTime month, decimal gross, decimal net, params PayrollStatutoryLine[] statutory) => new()
    {
        EmployeeId = employeeId,
        EmployeeName = name,
        PayPeriodsPerYear = 12,
        GrossPay = gross,
        NetPay = net,
        Sg = new SgPayLine { WageMonth = month, Statutory = [.. statutory] },
    };

    public static PayrollStatutoryLine Statutory(string code, string agencyId, decimal employee, decimal employer) => new()
    {
        Code = code,
        Name = code switch
        {
            SgStatutoryCodes.Cpf => SgPayrollEngine.CpfName,
            SgStatutoryCodes.Cdac => SgPayrollEngine.CdacName,
            SgStatutoryCodes.Ecf => SgPayrollEngine.EcfName,
            SgStatutoryCodes.Mbmf => SgPayrollEngine.MbmfName,
            SgStatutoryCodes.Sinda => SgPayrollEngine.SindaName,
            SgStatutoryCodes.Sdl => SgPayrollEngine.SdlName,
            _ => SgPayrollEngine.SdlRoundingName,
        },
        AgencyId = agencyId,
        AgencyName = SgAgencies.Name(agencyId),
        Employee = employee,
        Employer = employer,
    };

    private static PayrollStatutoryLine Cpf(decimal employee, decimal employer) => Statutory(SgStatutoryCodes.Cpf, SgAgencies.Cpf, employee, employer);

    private static PayrollStatutoryLine Fund(string code, decimal amount, string agencyId = SgAgencies.Cpf) => Statutory(code, agencyId, amount, 0m);

    private static PayrollStatutoryLine Sdl(decimal amount) => Statutory(SgStatutoryCodes.Sdl, SgAgencies.Cpf, 0m, amount);

    private static PayrollStatutoryLine SdlRounding(decimal amount) => Statutory(SgStatutoryCodes.SdlRounding, SgAgencies.Cpf, 0m, amount);
}
