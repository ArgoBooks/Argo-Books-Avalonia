using System.Globalization;
using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Tests.Services.DueDates;
using ArgoBooks.Tests.Services.Payroll;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The Due dates window runs its longest span to the end of the company's tax year and offers only the kinds of date its country has.</summary>
public class DueDatesByCountryTests : ModalViewModelTestBase
{
    private DueDatesModalViewModel OpenFor(string country, DateTime today, DueDatesService? service = null, DueDateKind? kind = null)
    {
        Company.Settings.Company.Country = country;
        var window = new DueDatesModalViewModel(service ?? new DueDatesService(), () => today);
        window.Open(kind);
        return window;
    }

    [Theory]
    [InlineData("South Africa", "2027-01-15", "2027-02-28", "Rest of the 2027 tax year")]
    [InlineData("South Africa", "2026-03-01", "2027-02-28", "Rest of the 2027 tax year")]
    [InlineData("South Africa", "2027-03-01", "2028-02-29", "Rest of the 2028 tax year")]
    [InlineData("South Africa", "2028-02-29", "2028-02-29", "Rest of the 2028 tax year")]
    [InlineData("Singapore", "2026-12-30", "2026-12-31", "Rest of 2026")]
    [InlineData("Singapore", "2027-01-15", "2027-12-31", "Rest of 2027")]
    [InlineData("Ireland", "2027-04-01", "2027-12-31", "Rest of 2027")]
    [InlineData("India", "2027-01-15", "2027-03-31", "Rest of 2026-27")]
    [InlineData("India", "2027-04-01", "2028-03-31", "Rest of 2027-28")]
    public void TheRestOfTheYear_EndsAndIsNamedByTheCountrysTaxYear(string country, string today, string end, string name)
    {
        var day = DateTime.Parse(today, CultureInfo.InvariantCulture);

        var window = OpenFor(country, day);

        Assert.Equal(name, window.Spans[3]);
        Assert.Equal(DateTime.Parse(end, CultureInfo.InvariantCulture), DueDatesModalViewModel.Until(day, 3, country));
    }

    [Fact]
    public void TheRestOfTheSouthAfricanTaxYear_ShowsTheLastDayOfFebruaryButNotTheFirstOfMarch()
    {
        var service = new DueDatesService(new S23DueDates.Provider("payroll-za",
            S23DueDates.Item("payroll:sars:2027-01", new DateTime(2027, 2, 28), DueDateKind.Payroll, new("EMP201"), new("January")),
            S23DueDates.Item("payroll:sars:2027-02", new DateTime(2027, 3, 1), DueDateKind.Payroll, new("EMP201"), new("February"))));
        var window = OpenFor("South Africa", new DateTime(2027, 1, 15), service);

        window.SpanIndex = 3;

        Assert.Equal(["Sun 28 Feb"], window.DueDates.Select(r => r.DateText));
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void ACountrysCompany_IsOfferedOnlyPayroll(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: country == "South Africa", singapore: country == "Singapore", ireland: country == "Ireland");

        var window = OpenFor(country, new DateTime(2027, 1, 15), DueDatesService.Shared, DueDateKind.Payroll);

        Assert.Equal(["All", "Payroll"], window.Kinds);
        Assert.Equal("Payroll", window.Kinds[window.KindIndex]);
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void ACountrysCompany_OpenedForAKindItHasNot_ShowsAll(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: country == "South Africa", singapore: country == "Singapore", ireland: country == "Ireland");

        var window = OpenFor(country, new DateTime(2027, 1, 15), DueDatesService.Shared, DueDateKind.Gst);

        Assert.Equal(0, window.KindIndex);
    }

    [Theory]
    [InlineData("South Africa")]
    [InlineData("Singapore")]
    [InlineData("Ireland")]
    public void ACountrysCompany_WithItsPayrollSwitchedOff_IsOfferedNoKind(string country)
    {
        using var release = new PayrollReleaseScope(southAfrica: false, singapore: false, ireland: false);

        var window = OpenFor(country, new DateTime(2027, 1, 15), DueDatesService.Shared);

        Assert.Equal(["All"], window.Kinds);
    }

    [Fact]
    public void AnIndianCompany_IsOfferedEveryKindIndiaHas()
    {
        Company.Settings.Company.Country = "India";

        Assert.Equal([DueDateKind.Gst, DueDateKind.Payroll, DueDateKind.Tds, DueDateKind.IncomeTax], DueDatesService.Shared.KindsFor(Company));
    }
}
