using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.Tests.Services.Payroll.Za;
using Xunit;

namespace ArgoBooks.Tests.Services.DueDates;

/// <summary>Fynbos Bakery's payroll dues in the Due dates list, as design Z17 shows them.</summary>
[Collection(PayrollReleaseSwitchesCollection.Name)]
public class ZaPayrollDueDatesTests
{
    private static readonly DateTime FourthJanuary = new(2027, 1, 4);
    private static readonly DateTime EndOfMay = new(2027, 5, 31);

    private static List<DueDateItem> Items(CompanyData data, DateTime today, DateTime until) =>
        new ZaPayrollDueDates().DueDates(new DueDateQuery(data, today, until)).ToList();

    private static string Render(DueText text) =>
        text.Args.Length == 0
            ? text.English
            : string.Format(CultureInfo.InvariantCulture, text.English, text.Args.Select(arg => arg switch
            {
                DueText inner => Render(inner),
                DateTime date => date.ToString("d MMM", CultureInfo.InvariantCulture),
                _ => arg,
            }).ToArray());

    [Fact]
    public void OnFourthJanuary_TheRowsAreZ17s()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: false);
        List<DueDateItem> items = Items(ZaSampleYear.Build(FourthJanuary), FourthJanuary, EndOfMay)
            .Where(i => i.Date >= FourthJanuary)
            .OrderBy(i => i.Date)
            .ToList();

        DateTime seventh = new(2027, 1, 7);
        DateTime fifthFebruary = new(2027, 2, 5);
        (DateTime, string, decimal?, string, string?)[] expected =
        [
            (seventh, "EMP201 and payment to SARS for December 2026", 28_392.98m, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Emp201),
            (seventh, "UIF declaration for December 2026", null, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Uif),
            (seventh, "Pay Protea Umbrella Pension Fund for December 2026", 9_750.00m, ZaPayrollDueDates.Opens, null),
            (seventh, "Pay Protea Umbrella Provident Fund for December 2026", 2_800.00m, ZaPayrollDueDates.Opens, null),
            (seventh, "Pay Protea Medical Scheme for December 2026", 10_000.00m, ZaPayrollDueDates.Opens, null),
            (fifthFebruary, "EMP201 and payment to SARS for January 2027", null, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Emp201),
            (fifthFebruary, "UIF declaration for January 2027", null, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Uif),
            (new(2027, 4, 29), "Give employees their 2026/27 IRP5s, once SARS accepts your EMP501", null, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Irp5),
            (EndOfMay, "Annual EMP501 for 2026/27 (opens 1 April)", null, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Emp501),
            (EndOfMay, "COIDA Return of Earnings for 2026/27", null, ZaPayrollDueDates.FilingsOpens, ZaPayrollDueDates.Coida),
        ];
        Assert.Equal(expected, items.Select(i => (i.Date, Render(i.What), i.Amount, i.Opens!, ZaPayrollDueDates.KindOf(i.Id))).ToArray());
        Assert.All(items, i => Assert.Equal(DueDateKind.Payroll, i.Kind));
        Assert.All(items, i => Assert.Null(i.DoneOn));
    }

    [Fact]
    public void AfterAyeshasFinalPay_HerLeavingPapersAreDue14DaysLater()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: false);
        DateTime today = new(2027, 1, 29);

        DueDateItem leaver = Items(ZaSampleYear.Build(today), today, EndOfMay).Single(i => ZaPayrollDueDates.KindOf(i.Id) == ZaPayrollDueDates.Leaver);

        Assert.Equal(
            (new DateTime(2027, 2, 12), "IRP5, UI-19 and certificate of service for Ayesha Patel", "Left 29 Jan", ZaPayrollDueDates.FilingsOpens),
            (leaver.Date, Render(leaver.What), Render(leaver.For), leaver.Opens));
        Assert.Null(leaver.DoneOn);
    }

    [Fact]
    public void InterimEmp501_ShowsFrom21September()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: false);
        DateTime until = new(2026, 12, 31);
        DateTime the20th = new(2026, 9, 20);
        DateTime the21st = new(2026, 9, 21);

        Assert.DoesNotContain(Items(ZaSampleYear.Build(the20th), the20th, until), i => Render(i.What).StartsWith("Interim EMP501", StringComparison.Ordinal));

        DueDateItem interim = Items(ZaSampleYear.Build(the21st), the21st, until).Single(i => Render(i.What).StartsWith("Interim EMP501", StringComparison.Ordinal));
        Assert.Equal((new DateTime(2026, 10, 31), "Interim EMP501 for 2026/27 (March to August)", ZaPayrollDueDates.Emp501), (interim.Date, Render(interim.What), ZaPayrollDueDates.KindOf(interim.Id)));
        Assert.Null(interim.DoneOn);
    }

    [Fact]
    public void ACanadianCompany_OrSouthAfricaSwitchedOff_GetsNoRows()
    {
        using var release = new PayrollReleaseScope(southAfrica: true, singapore: false);
        CompanyData bakery = ZaSampleYear.Build(FourthJanuary);
        var provider = new ZaPayrollDueDates();
        Assert.Empty(provider.DueDates(new DueDateQuery(bakery, FourthJanuary, EndOfMay) { Kind = DueDateKind.Gst }));

        using (new PayrollReleaseScope(southAfrica: false, singapore: false))
        {
            Assert.Empty(Items(bakery, FourthJanuary, EndOfMay));
            Assert.Empty(provider.KindsFor(bakery));
        }

        bakery.Settings.Company.Country = "Canada";
        Assert.Empty(Items(bakery, FourthJanuary, EndOfMay));
        Assert.Empty(provider.KindsFor(bakery));
    }
}
