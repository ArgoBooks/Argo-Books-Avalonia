using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Tests.Services.Czech;
using Xunit;
using static ArgoBooks.Tests.Services.Czech.CzechFlatTaxTests;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>The flat tax rows in the Due dates list: each month's payment, the January notice, and the notices when income passes the band's limit or the owner becomes a VAT payer.</summary>
[Collection("ModalViewModels")]
public sealed class CzechFlatTaxDueDatesTests : IDisposable
{
    private readonly bool _ready = CzechPack.Ready;

    public CzechFlatTaxDueDatesTests() => CzechPack.Ready = true;

    public void Dispose() => CzechPack.Ready = _ready;

    private static IReadOnlyList<DueDateRow> Rows(CompanyData data, DateTime today, DateTime until) =>
        new DueDatesService(new CzechFlatTaxDueDates()).Between(data, today, until);

    [Fact]
    public void InNovember_TheListHasTheLastTwoPaymentsTheJanuaryNotice_AndJanuarysPaymentWithoutAnAmountYet()
    {
        var data = Company((2027, 1));
        for (var month = 1; month <= 10; month++)
            CzechFlatTaxPayments.MarkPaid(data, 2027, month, 9_661m, CzechFlatTax.Due(2027, month).AddDays(-2), "Flat tax");

        var rows = Rows(data, new DateTime(2027, 11, 15), new DateTime(2028, 1, 31));

        (DateTime, string, decimal?, DueDateTask, DueDateStatus)[] expected =
        [
            (new DateTime(2027, 11, 22), "Flat tax payment", 9_661m, DueDateTask.Pay, DueDateStatus.Due),
            (new DateTime(2027, 12, 20), "Flat tax payment", 9_661m, DueDateTask.Pay, DueDateStatus.Ready),
            (new DateTime(2028, 1, 10), "Last day to change your flat tax band or leave the flat tax", null, DueDateTask.File, DueDateStatus.Ready),
            (new DateTime(2028, 1, 20), "Flat tax payment", null, DueDateTask.Pay, DueDateStatus.Ready),
        ];
        Assert.Equal(expected, rows.Select(r => (r.Date, r.What.English, r.Amount, r.Task, r.Status)).ToArray());
        Assert.Equal(["cz-flat-tax:payment:2027-11", "cz-flat-tax:payment:2027-12", "cz-flat-tax:notice:2028", "cz-flat-tax:payment:2028-01"], rows.Select(r => r.Id));
        Assert.Equal("November", rows[0].For.English);
        Assert.Equal("2028", Assert.Single(rows[2].For.Args));
        Assert.All(rows, r => Assert.Equal((DueDateKind.IncomeTax, CzechFlatTaxDueDates.Opens), (r.Kind, r.Opens)));
    }

    [Fact]
    public void AnUnpaidMonth_IsOverdue_AndAPaidOneIsDone()
    {
        var data = Company((2027, 2));
        CzechFlatTaxPayments.MarkPaid(data, 2027, 2, 16_745m, new DateTime(2027, 2, 19), "Flat tax");

        var rows = Rows(data, new DateTime(2027, 2, 19), new DateTime(2027, 2, 28));

        Assert.Equal(
            [(new DateTime(2027, 1, 20), DueDateStatus.Overdue), (new DateTime(2027, 2, 22), DueDateStatus.Done)],
            rows.Select(r => (r.Date, r.Status)).ToArray());
        Assert.Equal(new DateTime(2027, 2, 19), rows[1].DoneOn);
    }

    [Fact]
    public void TheDatesMovePastEasterAndWeekendsAcrossYears()
    {
        var data = Company((2025, 1));

        var rows = Rows(data, new DateTime(2025, 1, 1), new DateTime(2026, 12, 31));
        var payments = rows.Where(r => r.Id.Contains(":payment:", StringComparison.Ordinal)).ToList();

        Assert.Equal(24, payments.Count);
        Assert.Equal(new DateTime(2025, 4, 22), payments[3].Date);
        Assert.Equal(8_716m, payments[3].Amount);
        Assert.Equal(new DateTime(2026, 6, 22), payments[17].Date);
        Assert.Equal(9_162m, payments[17].Amount);
        Assert.Contains(rows, r => r.Id == "cz-flat-tax:notice:2026" && r.Date == new DateTime(2026, 1, 12));
    }

    [Fact]
    public void IncomeOverTheBandLimit_AsksWhichBandItFits_ByTheJanuaryDeadline()
    {
        var data = Company((2027, 1));
        AddIncome(data, new DateTime(2027, 6, 1), 1_700_000m);

        var notice = Rows(data, new DateTime(2027, 12, 30), new DateTime(2028, 1, 31)).Single(r => r.Id == "cz-flat-tax:notice:2028");

        Assert.Equal("Tell the tax office which band your income fits, or the flat tax ends", notice.What.English);
        Assert.Equal("2027", Assert.Single(notice.For.Args));
        Assert.Equal(new DateTime(2028, 1, 10), notice.Date);
    }

    [Fact]
    public void ANoticePastItsLastDay_HasNothingLeftToDo()
    {
        var data = Company((2026, 1));

        var rows = Rows(data, new DateTime(2027, 1, 12), new DateTime(2027, 1, 31));

        Assert.DoesNotContain(rows, r => r.Id == "cz-flat-tax:notice:2027");
    }

    [Fact]
    public void BecomingAVatPayer_AddsTheNotice15DaysOn_AndEndsThePaymentsWithTheYear()
    {
        var data = Company((2027, 1));
        MakeVatPayer(data, new DateTime(2027, 3, 11));

        var rows = Rows(data, new DateTime(2027, 3, 25), new DateTime(2028, 3, 31));

        var vat = rows.Single(r => r.Id == "cz-flat-tax:vat-payer:2027");
        Assert.Equal((new DateTime(2027, 3, 30), DueDateTask.File, DueDateStatus.Due), (vat.Date, vat.Task, vat.Status));
        Assert.Equal("Tell the tax office your flat tax ends: you are now a VAT payer", vat.What.English);
        Assert.DoesNotContain(rows, r => r.Date.Year == 2028);
        Assert.Equal(new DateTime(2027, 12, 20), rows.Where(r => r.Task == DueDateTask.Pay).Max(r => r.Date));
    }

    [Fact]
    public void AVatPayerWhoHasNotSaidWhen_IsRemindedToday()
    {
        var data = Company((2027, 1));
        MakeVatPayer(data);
        var today = new DateTime(2027, 8, 2);

        var vat = Rows(data, today, today.AddDays(30)).Single(r => r.Id == "cz-flat-tax:vat-payer:2027");

        Assert.Equal((today, DueDateStatus.DueToday), (vat.Date, vat.Status));
        Assert.Contains(DueDatesService.Shared.Providers, p => p is CzechFlatTaxDueDates);
    }

    [Fact]
    public void NothingShows_WithThePackOff_OrWithoutAFlatTax()
    {
        var data = Company((2027, 1));
        var provider = new CzechFlatTaxDueDates();

        Assert.Equal([DueDateKind.IncomeTax], provider.KindsFor(data));
        Assert.Empty(provider.KindsFor(new CompanyData()));

        CzechPack.Ready = false;
        Assert.Empty(provider.KindsFor(data));
        Assert.Empty(Rows(data, new DateTime(2027, 1, 5), new DateTime(2027, 12, 31)));
    }

    [Theory]
    [InlineData("cz-flat-tax:payment:2027-11", 2027)]
    [InlineData("cz-flat-tax:notice:2028", 2027)]
    [InlineData("cz-flat-tax:vat-payer:2027", 2027)]
    [InlineData("payroll-ie:statement:2027-01", null)]
    public void YearOf_GivesTheYearTheRowIsAbout(string id, int? year)
    {
        Assert.Equal(year, CzechFlatTaxDueDates.YearOf(id));
    }
}
