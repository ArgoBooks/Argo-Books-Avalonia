using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Sg;
using Xunit;
using static ArgoBooks.Tests.Services.Payroll.Sg.SgSampleStaff;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The bakery's payroll rows in the Due dates list as of Friday 8 January 2027 (design P11): December's CPF and MUIS payments, Rizal's IR21 and the 2026 IR8A.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class SgPayrollDueDatesTests
{
    private static readonly DateTime Today = new(2027, 1, 8);
    private static readonly DateTime EndOfYear = new(2027, 12, 31);

    /// <summary>October and November paid, December owed, and Rizal working his notice from 4 January to 26 February 2027.</summary>
    private static CompanyData Bakery()
    {
        CompanyData data = SgSampleRuns.Company();
        SgSampleRuns.PayOctoberAndNovember(data);
        SetRizalLeaving(data.Employees.Single(e => e.Id == RizalId));
        return data;
    }

    private static IReadOnlyList<DueDateRow> Rows(CompanyData data, DateTime? today = null) =>
        new DueDatesService(new SgPayrollDueDates(SgSampleRuns.Rates)).Between(data, today ?? Today, EndOfYear);

    private static object? Only(DueText text) => Assert.Single(text.Args);

    [Fact]
    public void On8January_TheListHasDecembersTwoPayments_RizalsIr21_AndThe2026Ir8a()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);

        IReadOnlyList<DueDateRow> rows = Rows(Bakery());

        (DateTime, string, decimal?, DueDateTask, string?)[] expected =
        [
            (new DateTime(2027, 1, 14), "CPF, funds and SDL (CPF Board)", 14_231.50m, DueDateTask.Pay, SgPayrollDueDates.Opens),
            (new DateTime(2027, 1, 14), "MBMF paid directly (MUIS)", 6.50m, DueDateTask.Pay, SgPayrollDueDates.Opens),
            (new DateTime(2027, 1, 26), "Form IR21 (IRAS): tax clearance", null, DueDateTask.File, SgPayrollDueDates.LeavingOpens),
            (new DateTime(2027, 3, 1), "IR8A (IRAS): employment income", null, DueDateTask.File, SgPayrollDueDates.FilingsOpens),
        ];
        Assert.Equal(expected, rows.Select(r => (r.Date, r.What.English, r.Amount, r.Task, r.Opens)).ToArray());

        Assert.Equal(("{0} pay", "payroll-sg:cpf:2026-12", DueDateStatus.Due), (rows[0].For.English, rows[0].Id, rows[0].Status));
        Assert.Equal("December", ((DueText)Only(rows[0].For)!).English);
        Assert.Equal("Rizal bin Hamzah", Only(rows[2].For));
        Assert.Equal(("payroll-sg:ir21:" + RizalId, RizalId), (rows[2].Id, SgPayrollDueDates.EmployeeIdOf(rows[2].Id)));
        Assert.Equal("2026", Only(rows[3].For));
        Assert.Equal("payroll-sg:ir8a:2026", rows[3].Id);
        Assert.All(rows, r => Assert.Equal(DueDateKind.Payroll, r.Kind));
    }

    [Fact]
    public void ARowIsDone_OncePaidFiledOrMarkedSubmitted()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);
        CompanyData data = Bakery();
        SgRemittances.Record(data, SgAgencies.Cpf, December, new DateTime(2027, 1, 8), null, 0m);
        data.Employees.Single(e => e.Id == RizalId).Sg!.Leaving!.Ir21 = new SgIr21 { FiledOn = new DateTime(2027, 1, 8) };
        data.SgPayrollFilings!.Returns.Add(new PayrollFiledReturn { Kind = SgFilingKinds.Ir8a, Key = "2026", FiledOn = new DateTime(2027, 1, 8) });

        IReadOnlyList<DueDateRow> rows = Rows(data);

        Assert.Equal(4, rows.Count);
        Assert.Equal(
            [DueDateStatus.Done, DueDateStatus.Due, DueDateStatus.Done, DueDateStatus.Done],
            rows.OrderBy(r => r.Date).ThenByDescending(r => r.Amount ?? 0m).Select(r => r.Status).ToArray());
        Assert.Equal(new DateTime(2027, 1, 8), rows.Single(r => r.What.English == "Form IR21 (IRAS): tax clearance").DoneOn);
    }

    [Fact]
    public void ADirective_AddsARowToPayItsTax10DaysLater()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);
        CompanyData data = Bakery();
        data.Employees.Single(e => e.Id == RizalId).Sg!.Leaving!.Ir21 = new SgIr21
        {
            FiledOn = new DateTime(2027, 1, 12),
            DirectiveOn = new DateTime(2027, 2, 1),
            TaxToPay = 350m,
        };

        DueDateRow row = Rows(data).Single(r => r.Id.StartsWith(SgPayrollDueDates.DirectivePrefix, StringComparison.Ordinal));

        Assert.Equal((new DateTime(2027, 2, 11), "IR21 directive (IRAS): pay the tax", 350m, DueDateTask.Pay, SgPayrollDueDates.LeavingOpens),
            (row.Date, row.What.English, row.Amount ?? 0m, row.Task, row.Opens ?? ""));
        Assert.Equal("Rizal bin Hamzah", Only(row.For));
        Assert.Equal(RizalId, SgPayrollDueDates.EmployeeIdOf(row.Id));
    }

    [Fact]
    public void NoIr21Row_ForACitizenLeaving_OrAForeignerWithAnExemptionTicked()
    {
        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);
        CompanyData data = Bakery();
        SgEmployee rizal = data.Employees.Single(e => e.Id == RizalId).Sg!;
        rizal.Leaving!.Ir21 = new SgIr21 { Exemptions = [ArgoBooks.Core.Services.Payroll.Sg.SgLeaving.SixtyDays] };
        Employee tan = data.Employees.Single(e => e.Id == TanId);
        tan.Sg!.Leaving = new() { LastDay = new DateTime(2027, 3, 31), Reason = SgLeavingReason.Resigned };

        Assert.DoesNotContain(Rows(data), r => r.What.English == "Form IR21 (IRAS): tax clearance");
    }

    [Fact]
    public void NoRows_ForACanadianCompany_ForAnotherKind_OrBeforeSingaporePayrollIsReleased()
    {
        CompanyData data = Bakery();
        var provider = new SgPayrollDueDates(SgSampleRuns.Rates);

        using (new PayrollReleaseScope(southAfrica: false, singapore: false))
        {
            Assert.Empty(Rows(data));
            Assert.Empty(provider.KindsFor(data));
        }

        using var _ = new PayrollReleaseScope(southAfrica: false, singapore: true);
        Assert.Equal([DueDateKind.Payroll], provider.KindsFor(data));
        Assert.Empty(provider.DueDates(new DueDateQuery(data, Today, EndOfYear) { Kind = DueDateKind.Gst }));

        data.Settings.Company.Country = "Canada";
        Assert.Empty(Rows(data));
        Assert.Empty(provider.KindsFor(data));
    }
}
