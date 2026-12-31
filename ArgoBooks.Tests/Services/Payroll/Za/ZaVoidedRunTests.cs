using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Za;

/// <summary>Lerato paid R4,000 every week of the 2027 tax year, 40 hours at R100, where one week was first approved with no hours, voided and paid again.</summary>
public class ZaVoidedRunTests
{
    private static readonly DateTime FirstFriday = new(2026, 3, 6);

    private static readonly DateTime LastFriday = new(2027, 2, 26);

    private static readonly DateTime RedoneFriday = new(2026, 6, 5);

    private static readonly ZaPayrollService Service = ZaPayrollService.Shared;

    private static (CompanyData Data, PayRun LastPay) WeeklyYear(bool voidAWeekWithNoHours)
    {
        CompanyData data = ZaSampleStaff.Company();
        Employee lerato = ZaSampleYear.Find(data, "Lerato");
        lerato.StartDate = new DateTime(2026, 1, 5);
        lerato.PayRate = 100m;

        PayRun last = null!;
        for (DateTime friday = FirstFriday; friday <= LastFriday; friday = friday.AddDays(7))
        {
            DateTime payDate = ZaPayDays.Move(friday, ZaSampleYear.EditionFor(friday)!.HolidayDates, toDayAfter: false);
            if (voidAWeekWithNoHours && friday == RedoneFriday)
            {
                PayRun empty = Service.CreateDraft(data, PayFrequency.Weekly, friday.AddDays(-6), friday, payDate);
                empty.Lines.Single().Za!.Entries.OrdinaryHours = 0m;
                Service.Recalculate(data, empty);
                Service.ApproveAndRecord(data, empty);
                Assert.Equal(0m, empty.Lines.Single().GrossPay);
                Assert.NotNull(Service.Void(data, empty));
            }

            last = Service.CreateDraft(data, PayFrequency.Weekly, friday.AddDays(-6), friday, payDate);
            Service.ApproveAndRecord(data, last);
        }

        return (data, last);
    }

    private static decimal Paye(PayRunLine line) => line.Za!.Statutory.Where(s => s.Code == ZaStatutoryCodes.Paye).Sum(s => s.Employee);

    [Fact]
    public void AVoidedWeekWithNoPayAndItsReversalAddNoPeriods()
    {
        (CompanyData data, PayRun lastPay) = WeeklyYear(voidAWeekWithNoHours: true);
        PayRunLine line = lastPay.Lines.Single();

        Assert.Equal(52, line.Za!.Period);
        Assert.True(line.Za.Tax.FinalPeriod);
        Assert.Equal(208_000.00m, line.Za.Tax.AnnualEquivalent);
        Assert.Equal(19_620.00m, line.Za.Tax.AnnualTax);
        Assert.Equal(19_620.00m, data.PayRuns.Where(ZaPayrollService.Stands).SelectMany(r => r.Lines).Sum(Paye));
    }

    [Fact]
    public void TheLastPayTakesTheSamePayeAsAYearWithNoVoid()
    {
        PayRunLine voided = WeeklyYear(voidAWeekWithNoHours: true).LastPay.Lines.Single();
        PayRunLine plain = WeeklyYear(voidAWeekWithNoHours: false).LastPay.Lines.Single();

        Assert.Equal(Paye(plain), Paye(voided));
        Assert.Equal(52, plain.Za!.Period);
    }
}
