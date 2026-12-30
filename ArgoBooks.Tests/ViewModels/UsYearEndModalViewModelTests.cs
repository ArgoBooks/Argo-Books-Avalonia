using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Tests.Services.Payroll.Us;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

public class UsYearEndModalViewModelTests : ModalViewModelTestBase
{
    [Fact]
    public void MarkAsFiledUndoesAndRedoes()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "OH", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var rates = UsTestPayroll.Rates();
        var service = UsTestPayroll.Service(rates);
        var run = service.CreateDraft(Company, new DateTime(2027, 2, 5), new DateTime(2027, 1, 23), new DateTime(2027, 2, 5))!;
        Company.PayRuns.Add(run);
        service.ApproveAndRecord(Company, run);
        var window = new UsYearEndModalViewModel(rates);
        window.Open();

        window.Form941!.MarkFiledCommand.Execute(null);

        Assert.True(window.Form941.IsFiled);
        Assert.Equal(UsFormKind.Form941, Assert.Single(Company.UsFiledForms!).Form);

        Undo();
        Assert.Null(Company.UsFiledForms);
        Assert.False(window.Form941.IsFiled);

        Redo();
        Assert.Single(Company.UsFiledForms!);
        Assert.True(window.Form941.IsFiled);
    }

    [Fact]
    public void AStateWithNoIncomeTaxGetsOnlyItsUnemploymentReport()
    {
        Company.Settings.Company.Country = "United States";
        Company.Employees.Add(new Employee
        {
            Id = "EMP-001", Name = "Pat Lee", Province = "OH", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        Company.Employees.Add(new Employee
        {
            Id = "EMP-002", Name = "Sam Cruz", Province = "TX", PayType = PayType.Salary, PayRate = 52_000m,
            PayFrequency = PayFrequency.Biweekly, Us = new UsEmployee(),
        });
        var rates = UsTestPayroll.Rates();
        var service = UsTestPayroll.Service(rates);
        var run = service.CreateDraft(Company, new DateTime(2027, 2, 5), new DateTime(2027, 1, 23), new DateTime(2027, 2, 5))!;
        Company.PayRuns.Add(run);
        service.ApproveAndRecord(Company, run);
        var window = new UsYearEndModalViewModel(rates);
        window.Open();

        Assert.Equal(["Ohio", "Texas"], window.StateSections.Select(s => s.Title));
        Assert.Equal([UsFormKind.StateWithholding, UsFormKind.StateUnemployment],
            window.StateSections[0].Blocks.Select(b => b.Kind));
        Assert.Equal(UsFormKind.StateUnemployment, Assert.Single(window.StateSections[1].Blocks).Kind);
        Assert.Equal("OH", Assert.Single(window.StateYearBlocks).Jurisdiction);
    }

    [Fact]
    public void StateWorksheetRowsNameEachEmployeeAndProgram()
    {
        Efw2TestCompany.Fill(Company);
        Company.PayRuns.Clear();
        Company.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(2026, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 2_000m,
                [
                    new UsTaxLine { Code = "state:CA", AgencyId = "state:CA", TaxableWages = 2_000m, Employee = 60m },
                    new UsTaxLine { Code = "sui:CA", AgencyId = "sui:CA", TaxableWages = 2_000m, Employer = 68m },
                    new UsTaxLine
                    {
                        Code = "program:CA:SDI", Name = "California State Disability Insurance", AgencyId = "state:CA",
                        TaxableWages = 2_000m, Employee = 26m,
                    },
                ],
                [], province: "CA")));
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var california = window.StateSections.Single(s => s.Title == "California");
        var labels = california.Blocks.SelectMany(b => b.Rows).Select(r => r.Label).ToList();

        Assert.Contains("Casey R Jones, SSN ending 6789: Gross wages", labels);
        Assert.Contains("Casey R Jones, SSN ending 6789: State income tax withheld", labels);
        Assert.Contains("California State Disability Insurance: withheld from pay", labels);
        Assert.Contains("California State Disability Insurance: taxable wages", labels);
    }

    [Fact]
    public void ALocalReturnShowsTheEmployersShareOnItsOwnRow()
    {
        Efw2TestCompany.Fill(Company);
        Company.PayRuns.Clear();
        Company.PayRuns.Add(Efw2TestCompany.Run("PR-001", new DateTime(2026, 8, 14),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 2_000m,
                [
                    new UsTaxLine
                    {
                        Code = "local:MO-STL", Name = "St. Louis", AgencyId = "local:MO-STL-COLLECTOR", AgencyName = "St. Louis Collector of Revenue",
                        TaxableWages = 2_000m, Employee = 20m, Employer = 10m,
                    },
                ],
                [], province: "MO")));
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var block = Assert.Single(window.LocalBlocks);
        Assert.Equal(["St. Louis wages", "St. Louis tax withheld", "St. Louis: employer share"], block.Rows.Select(r => r.Label));
    }

    [Fact]
    public void AChangedBox13TickReadsAsTickedOrNot()
    {
        Efw2TestCompany.Fill(Company);
        var dana = Company.Employees.Single(e => e.Id == "EMP-002");
        dana.Us!.StatutoryEmployee = true;
        UsFormFigures.MarkFiled(Company, UsFormKind.W2, Efw2TestCompany.Year, null, null,
            UsFormFigures.W2Lines(UsFormFigures.W2s(Company, Efw2TestCompany.Year, Efw2TestCompany.Rates)));
        dana.Us.StatutoryEmployee = false;
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var change = Assert.Single(window.W2Filing!.Changes);
        Assert.Equal(("Ticked", "Not ticked"), (change.Filed, change.Now));
    }

    [Fact]
    public void AChangedBox14bCodeReadsAsShownOrNot()
    {
        Efw2TestCompany.Fill(Company);
        var dana = Company.Employees.Single(e => e.Id == "EMP-002");
        dana.Us!.TippedOccupationCode = "102";
        var line = Company.PayRuns[0].Lines.Single(l => l.EmployeeId == "EMP-002");
        line.Us!.CashTips = 100m;
        line.Us.TaxedCashTips = 100m;
        UsFormFigures.MarkFiled(Company, UsFormKind.W2, Efw2TestCompany.Year, null, null,
            UsFormFigures.W2Lines(UsFormFigures.W2s(Company, Efw2TestCompany.Year, Efw2TestCompany.Rates)));
        dana.Us.TippedOccupationCode = "103";
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var changes = window.W2Filing!.Changes;
        Assert.NotEmpty(changes);
        Assert.All(changes, c => Assert.DoesNotContain("$", c.Filed + c.Now, StringComparison.Ordinal));
        Assert.Contains(changes, c => c.Label.EndsWith("box 14b 102", StringComparison.Ordinal) && (c.Filed, c.Now) == ("Shown", "Not shown"));
    }

    [Fact]
    public void ASemiweeklyForm944FilerSeesForm945AWithItsDays()
    {
        Efw2TestCompany.Fill(Company);
        Company.Settings.Company.UsPayroll!.FilesForm944 = true;
        Company.PayRuns.Add(Efw2TestCompany.Run("PR-100", new DateTime(2026, 7, 17),
            Efw2TestCompany.Line("EMP-001", "Casey R Jones", 300_000m, [Efw2TestCompany.Tax("federal", 300_000m, 100_000m)], [])));
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();

        var rows = window.Form944!.Rows;
        Assert.Contains(rows, r => r.Number == "945-A" && r.Label == "Form 945-A: tax liability for wages paid 17 July 2026");
        Assert.Contains(rows, r => r.Number == "945-A" && r.Label == "Form 945-A: tax liability for July");
        Assert.Contains(rows, r => r.Number == "945-A" && r.Label == "Form 945-A: total liability for the year");
    }

    [Fact]
    public void Line7BeyondRoundingShowsACheckNote()
    {
        Efw2TestCompany.Fill(Company);
        var window = new UsYearEndModalViewModel(Efw2TestCompany.Rates);
        window.Open();
        Assert.Equal(string.Empty, window.Form941!.Note);

        Company.Employees.Single(e => e.Id == "EMP-002").EarlierThisYear = new EarlierThisYear
        {
            Year = Efw2TestCompany.Year,
            PaidThrough = Company.PayRuns.Max(r => r.PayDate),
            GrossPay = 10_000m,
            UsTaxes =
            [
                new UsTaxAmount { Code = "social-security", TaxableWages = 10_000m, Withheld = 62m },
                new UsTaxAmount { Code = "medicare", TaxableWages = 10_000m, Withheld = 145m },
            ],
        };
        window.Open();

        Assert.True(window.Form941!.HasNote);
        Assert.Contains("line 7", window.Form941.Note, StringComparison.OrdinalIgnoreCase);
    }
}
