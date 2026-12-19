using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using Xunit;

namespace ArgoBooks.Tests.Services.Payroll.Us;

/// <summary>The state quarterly worksheets and year reconciliation, on hand-made 2026 pay runs.</summary>
public class UsStateWorksheetTests
{
    private const int Year = Efw2TestCompany.Year;

    private static UsTaxLine Tax(string code, decimal wages, decimal employee, decimal employer, string agency, string name = "") => new()
    {
        Code = code,
        Name = name,
        AgencyId = agency,
        TaxableWages = wages,
        Employee = employee,
        Employer = employer,
    };

    private static UsTaxLine Sdi(decimal wages, decimal employee) =>
        Tax("program:CA:SDI", wages, employee, 0m, "state:CA", "California State Disability Insurance");

    private static UsTaxLine Ett(decimal wages, decimal employer) =>
        Tax("program:CA:ETT", wages, 0m, employer, "sui:CA", "California Employment Training Tax");

    /// <summary>Casey past most of the $7,000 base with a 401(k), and Dana with a Section 125 deduction, both paid in California on 14 August.</summary>
    private static CompanyData California()
    {
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 2_000m,
                [Tax("state:CA", 1_900m, 57m, 0m, "state:CA"), Tax("sui:CA", 1_000m, 0m, 34m, "sui:CA"), Sdi(2_000m, 26m), Ett(1_000m, 1m)],
                [new UsDeductionLine { Kind = UsDeductionKind.Traditional401k, Amount = 100m }], province: "CA"),
            Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 3_000.50m,
                [Tax("state:CA", 2_900m, 87m, 0m, "state:CA"), Tax("sui:CA", 2_900m, 0m, 98.60m, "sui:CA"), Sdi(2_900m, 37.70m), Ett(2_900m, 2.90m)],
                [new UsDeductionLine { Kind = UsDeductionKind.Section125Health, Amount = 100.50m }], province: "CA")));
        return data;
    }

    private static (string Line, string Label, decimal Amount)[] Lines(IReadOnlyList<UsFormLine> lines) =>
        lines.Select(l => (l.Line, l.Label, l.Amount)).ToArray();

    [Fact]
    public void TheWithholdingReturnListsEachEmployeeUnderTheTotalsAndTheProgramsPaidWithIt()
    {
        var lines = UsFormFigures.StateQuarter(California(), "CA", Year, 3, UsFormKind.StateWithholding, Efw2TestCompany.Rates);

        Assert.Equal(
        [
            ("withholding gross", "Gross wages", 5_000.50m),
            ("withholding wages", "Wages subject to state income tax", 4_800m),
            ("withholding tax", "State income tax withheld", 144m),
            ("EMP-001|withholding gross", "Gross wages", 2_000m),
            ("EMP-001|withholding wages", "Wages subject to state income tax", 1_900m),
            ("EMP-001|withholding tax", "State income tax withheld", 57m),
            ("EMP-002|withholding gross", "Gross wages", 3_000.50m),
            ("EMP-002|withholding wages", "Wages subject to state income tax", 2_900m),
            ("EMP-002|withholding tax", "State income tax withheld", 87m),
            ("program:CA:SDI wages", "California State Disability Insurance", 4_900m),
            ("program:CA:SDI employee", "California State Disability Insurance", 63.70m),
        ], Lines(lines));
    }

    [Fact]
    public void TheUnemploymentReportShowsTotalAndTaxableWagesAndTheProgramsFiledWithIt()
    {
        var lines = UsFormFigures.StateQuarter(California(), "CA", Year, 3, UsFormKind.StateUnemployment, Efw2TestCompany.Rates);

        // Section 125 pay is not subject to unemployment tax and a 401(k) deferral is, so subject wages are 2,000.00 + 2,900.00.
        Assert.Equal(
        [
            ("unemployment gross", "Total subject wages, before the wage base", 4_900m),
            ("unemployment wages", "Wages subject to unemployment tax", 3_900m),
            ("unemployment tax", "Unemployment tax", 132.60m),
            ("EMP-001|unemployment gross", "Total subject wages, before the wage base", 2_000m),
            ("EMP-001|unemployment wages", "Wages subject to unemployment tax", 1_000m),
            ("EMP-002|unemployment gross", "Total subject wages, before the wage base", 2_900m),
            ("EMP-002|unemployment wages", "Wages subject to unemployment tax", 2_900m),
            ("program:CA:ETT wages", "California Employment Training Tax", 3_900m),
            ("program:CA:ETT employer", "California Employment Training Tax", 3.90m),
        ], Lines(lines));
    }

    [Fact]
    public void EmployeeUnemploymentTaxIsShownAndAProgramWithItsOwnAgencyIsLeftToItsOwnReturn()
    {
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 1_000m,
                [Tax("sui:NJ", 1_000m, 4.25m, 30m, "sui:NJ"), Tax("program:NJ:FLI", 1_000m, 2.30m, 0m, "sui:NJ", "NJ Family Leave Insurance")],
                [], province: "NJ"),
            Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 1_000m,
                [Tax("sui:CO", 1_000m, 0m, 17m, "sui:CO"), Tax("program:CO:famli", 1_000m, 4.40m, 4.40m, "famli:CO", "Colorado FAMLI")],
                [], province: "CO")));

        var nj = UsFormFigures.StateQuarter(data, "NJ", Year, 3, UsFormKind.StateUnemployment, Efw2TestCompany.Rates);
        var co = UsFormFigures.StateQuarter(data, "CO", Year, 3, UsFormKind.StateUnemployment, Efw2TestCompany.Rates);

        Assert.Equal(4.25m, nj.Single(l => l.Line == "unemployment employee tax").Amount);
        Assert.Equal(30m, nj.Single(l => l.Line == "unemployment tax").Amount);
        Assert.Equal(2.30m, nj.Single(l => l.Line == "program:NJ:FLI employee").Amount);
        Assert.DoesNotContain(co, l => l.Line.StartsWith("program:", StringComparison.Ordinal) || l.Line == "unemployment employee tax");
    }

    [Fact]
    public void AProgramPaidWithTheWithholdingReturnIsListedOnItUnlessTheStateHasNoIncomeTax()
    {
        var rates = UsTestPayroll.Rates(UsTestPayroll.Edition("2026-07", Engine.UsEngineTestData.State("VT"), Engine.UsEngineTestData.State("WA", hasIncomeTax: false)));
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 1_000m,
                [Tax("state:VT", 1_000m, 30m, 0m, "state:VT"), Tax("sui:VT", 1_000m, 0m, 10m, "sui:VT"),
                    Tax("program:VT:child-care", 1_000m, 1.10m, 3.30m, "state:VT", "Vermont Child Care Contribution")],
                [], province: "VT"),
            Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 1_000m,
                [Tax("sui:WA", 1_000m, 0m, 12m, "sui:WA"), Tax("program:WA:PFML", 1_000m, 7.20m, 2.80m, "state:WA", "Washington Paid Family and Medical Leave")],
                [], province: "WA")));

        var vtWithholding = UsFormFigures.StateQuarter(data, "VT", Year, 3, UsFormKind.StateWithholding, rates);
        var vtUnemployment = UsFormFigures.StateQuarter(data, "VT", Year, 3, UsFormKind.StateUnemployment, rates);
        var waUnemployment = UsFormFigures.StateQuarter(data, "WA", Year, 3, UsFormKind.StateUnemployment, rates);

        // Vermont's child care contribution goes to the Department of Taxes on the WHT-436, not to the Department of Labor.
        Assert.Equal(1.10m, vtWithholding.Single(l => l.Line == "program:VT:child-care employee").Amount);
        Assert.Equal(3.30m, vtWithholding.Single(l => l.Line == "program:VT:child-care employer").Amount);
        Assert.DoesNotContain(vtUnemployment, l => l.Line.StartsWith("program:", StringComparison.Ordinal));

        // Washington has no withholding return, so its programs stay with the report it does have.
        Assert.Equal(7.20m, waUnemployment.Single(l => l.Line == "program:WA:PFML employee").Amount);
    }

    [Fact]
    public void TheYearsPaidFigureCountsOnlyTheIncomeTaxPaidWithIt()
    {
        var data = California();
        var state = UsRemittances.Owed(data, new DateTime(Year, 8, 20)).Single(o => o.AgencyId == "state:CA");
        var expense = UsRemittances.Record(data, state, new DateTime(Year, 8, 20));

        var lines = UsFormFigures.StateYear(data, "CA", Year, Efw2TestCompany.Rates);

        // One payment of 144.00 income tax and 63.70 SDI went to the EDD together.
        Assert.Equal(207.70m, expense.Total);
        Assert.Equal(144m, lines.Single(l => l.Line == "withholding tax").Amount);
        Assert.Equal(144m, lines.Single(l => l.Line == "withholding paid").Amount);
    }

    [Fact]
    public void MarylandsWorksheetsCountCountyTaxWithTheStateTaxAsBox17Does()
    {
        // Maryland's Employer Withholding Guide counts withholding as state and local tax together, on the MW506 and MW508 as in box 17.
        var data = Efw2TestCompany.Create();
        data.PayRuns.Clear();
        data.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(Year, 8, 14),
            Efw2TestCompany.Line("EMP-002", "Dana Smith Jr.", 1_000m,
                [Tax("state:MD", 1_000m, 40m, 0m, "state:MD"), Tax("local:MD-03", 1_000m, 32m, 0m, "local:MD-COMPTROLLER", "Baltimore County")],
                [], province: "MD")));
        foreach (var owed in UsRemittances.Owed(data, new DateTime(Year, 9, 30)).Where(o => o.AgencyId is "state:MD" or "local:MD-COMPTROLLER"))
            UsRemittances.Record(data, owed, new DateTime(Year, 9, 10));

        var box17 = Assert.Single(Assert.Single(UsFormFigures.W2s(data, Year, Efw2TestCompany.Rates)).States).Tax;
        var quarter = UsFormFigures.StateQuarter(data, "MD", Year, 3, UsFormKind.StateWithholding, Efw2TestCompany.Rates);
        var year = UsFormFigures.StateYear(data, "MD", Year, Efw2TestCompany.Rates);

        Assert.Equal(72m, box17);
        Assert.Equal(box17, quarter.Single(l => l.Line == "withholding tax").Amount);
        Assert.Equal(box17, quarter.Single(l => l.Line == "EMP-002|withholding tax").Amount);
        Assert.Equal(1_000m, quarter.Single(l => l.Line == "withholding wages").Amount);
        Assert.Equal(box17, year.Single(l => l.Line == "withholding tax").Amount);
        Assert.Equal(box17, year.Single(l => l.Line == "withholding paid").Amount);
        Assert.DoesNotContain(UsFormFigures.Collectors(data, Year, Efw2TestCompany.Rates), c => c.Id == "MD-COMPTROLLER");
    }
}
