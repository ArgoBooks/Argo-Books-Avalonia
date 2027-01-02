using System.Text.Json;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

public class UsTipModelTests
{
    [Fact]
    public void PayLineWithoutTipsWritesNoTipFields()
    {
        var line = new UsPayLine { Taxes = [new UsTaxLine { Code = "federal", Employee = 50m, TaxableWages = 500m }] };

        string json = JsonSerializer.Serialize(line);

        Assert.DoesNotContain("ips", json);
        Assert.DoesNotContain("tipWages", json);
        Assert.DoesNotContain("tipShortfall", json);
        Assert.DoesNotContain("ollected", json);
        Assert.DoesNotContain("rittenOff", json);
    }

    [Fact]
    public void PayRunAndSettingsWithoutTipsWriteNoTipFields()
    {
        var run = new PayRun { Lines = [new PayRunLine { Us = new UsPayLine() }] };

        Assert.DoesNotContain("Tips", JsonSerializer.Serialize(run));
        Assert.DoesNotContain("tips", JsonSerializer.Serialize(new CompanySettings()));
        Assert.DoesNotContain("Tips", JsonSerializer.Serialize(new EarlierThisYear { UsQuarter = new UsEarlierQuarter() }));
        Assert.DoesNotContain("Tip", JsonSerializer.Serialize(new UsEmployee()));
    }

    [Fact]
    public void PayLineSavedBeforeTipsLoadsWithZeroTips()
    {
        const string json = """
            {"overtimeHours":0,"overtimePay":0,"sickHours":0,"sickPay":0,"sickHoursEarned":0,"sickBalanceAfter":0,
             "employerHsa":0,"federalRegularWithholding":50,
             "taxes":[{"code":"federal","name":"Federal income tax","agencyId":"irs","agencyName":"IRS",
                       "employee":50,"employer":0,"taxableWages":500,"reducedBy":0}],
             "deductions":[]}
            """;

        UsPayLine line = JsonSerializer.Deserialize<UsPayLine>(json)!;
        var runLine = new PayRunLine { Us = line };

        Assert.Equal(0m, line.CardTips);
        Assert.Equal(0m, line.CashTips);
        Assert.Equal(0m, line.TaxedCardTips);
        Assert.Equal(0m, line.TaxedCashTips);
        Assert.Equal(0m, line.Taxes[0].TipWages);
        Assert.Equal(50m, line.Taxes[0].Employee);
        Assert.Equal(0m, runLine.CardTips);
        Assert.Equal(0m, runLine.CashTips);
    }

    [Fact]
    public void EmployeeAndRatesWithoutTipFieldsLoadAsWages()
    {
        UsEmployee employee = JsonSerializer.Deserialize<UsEmployee>("{}")!;
        UsStateRates state = JsonSerializer.Deserialize<UsStateRates>("{}")!;
        UsProgramRates program = JsonSerializer.Deserialize<UsProgramRates>("{}")!;

        Assert.False(employee.GetsTips);
        Assert.Null(employee.TippedOccupationCode);
        Assert.False(state.CashTipsNotWithheld);
        Assert.False(state.QuarterlyTipTotals);
        Assert.False(program.ExcludesTips);
    }

    [Fact]
    public void EarlierThisYearCloneCopiesTipFigures()
    {
        var earlier = new EarlierThisYear
        {
            UsTipsReported = 1m,
            UsSocialSecurityTips = 2m,
            UsUncollectedSocialSecurity = 3m,
            UsUncollectedMedicare = 4m,
            UsQuarter = new UsEarlierQuarter
            {
                UsTipsReported = 5m,
                UsSocialSecurityTips = 6m,
                UsUncollectedSocialSecurity = 7m,
                UsUncollectedMedicare = 8m,
            },
        };

        EarlierThisYear copy = earlier.Clone();

        Assert.Equal(1m, copy.UsTipsReported);
        Assert.Equal(2m, copy.UsSocialSecurityTips);
        Assert.Equal(3m, copy.UsUncollectedSocialSecurity);
        Assert.Equal(4m, copy.UsUncollectedMedicare);
        Assert.Equal(5m, copy.UsQuarter!.UsTipsReported);
        Assert.Equal(6m, copy.UsQuarter.UsSocialSecurityTips);
        Assert.Equal(7m, copy.UsQuarter.UsUncollectedSocialSecurity);
        Assert.Equal(8m, copy.UsQuarter.UsUncollectedMedicare);
    }

    [Fact]
    public void OccupationListMatchesTheTreasuryList()
    {
        Assert.Equal(71, UsTippedOccupations.Codes.Count);
        Assert.Equal("Bartenders", UsTippedOccupations.Name("101"));
        Assert.Equal("Wait Staff", UsTippedOccupations.Name("102"));
        Assert.Equal("Gas Pump Attendant", UsTippedOccupations.Name("810"));
        Assert.False(UsTippedOccupations.IsKnown("111"));
        Assert.True(UsTippedOccupations.Codes.All(c => UsTippedOccupations.Name(c) != UsTippedOccupations.Name(UsTippedOccupations.NotListed)));
    }
}
