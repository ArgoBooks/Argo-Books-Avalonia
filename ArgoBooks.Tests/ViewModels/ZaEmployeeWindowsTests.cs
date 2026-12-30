using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Tests.Services.Payroll.Za;
using ArgoBooks.ViewModels;
using Xunit;

namespace ArgoBooks.Tests.ViewModels;

/// <summary>The South African employee window on the sample bakery's staff.</summary>
[Collection("ModalViewModels")]
public class ZaEmployeeWindowsTests : ModalViewModelTestBase
{
    private static readonly DateTime MidDecember = new(2026, 12, 15);

    public ZaEmployeeWindowsTests()
    {
        var sample = ZaSampleStaff.Company();
        Company.Settings.Company.Name = sample.Settings.Company.Name;
        Company.Settings.Company.Country = "South Africa";
        Company.Settings.Company.Phone = sample.Settings.Company.Phone;
        Company.Settings.Localization.Currency = "ZAR";
        Company.Settings.Localization.DateFormat = "YYYY-MM-DD";
        Company.Settings.Company.ZaPayroll = sample.Settings.Company.ZaPayroll;
        Company.Employees.AddRange(sample.Employees);
    }

    private Employee Staff(string firstNames) => Company.Employees.Single(e => e.Za!.FirstNames == firstNames);

    private static ZaEmployeeModalViewModel Window()
    {
        ZaPayrollRateService.Shared.GetAll();
        return new ZaEmployeeModalViewModel(ZaPayrollRateService.Shared, MidDecember);
    }

    private static int Identity(ZaEmployeeModalViewModel window, ZaIdentityKind kind) => window.Identities.ToList().FindIndex(i => i.Value == kind);

    private static void FillNewPerson(ZaEmployeeModalViewModel window)
    {
        window.FirstNames = "Ayanda";
        window.Surname = "Zulu";
        window.DateJoined = new DateTimeOffset(new DateTime(2026, 12, 1));
        window.PayAmount = "12,000.00";
        window.HoursPerWeek = "40";
        window.TaxNumber = "1044567897";
    }

    /// <summary>Thabo's monthly lines from March to December 2026: R7,200 for 195 hours, and in December R7,532.31 with his overtime.</summary>
    private void PayThaboMarchToDecember()
    {
        Employee thabo = Staff("Thabo");
        for (int month = 3; month <= 12; month++)
        {
            decimal pay = month == 12 ? 7_532.31m : 7_200m;
            var payDate = new DateTime(2026, month, month == 12 ? 24 : 25);
            ZaTestRuns.Add(Company, payDate,
                ZaTestRuns.Line(thabo, 12, 195m, [ZaTestRuns.Item(ZaIrp5Codes.Salary, ZaPayItemKind.Salary, pay)], []));
        }
    }

    [Fact]
    public void AValidIdNumberFillsTheDateOfBirth()
    {
        var window = Window();
        window.OpenAdd();

        window.IdNumber = "9509020449089";

        Assert.Equal(new DateTime(1995, 9, 2), window.DateOfBirth?.Date);
        Assert.Equal("Born 1995-09-02 (from the ID number)", window.IdNumberHelp);
        Assert.Equal(string.Empty, window.IdNumberError);
    }

    [Fact]
    public void AnIdNumberThatDoesNotCheckOutKeepsSaveDisabled()
    {
        var window = Window();
        window.OpenAdd();
        FillNewPerson(window);

        window.IdNumber = "9509020449088";

        Assert.Equal("This ID number doesn't check out. Check the 13 digits.", window.IdNumberError);
        Assert.False(window.SaveCommand.CanExecute(null));

        window.IdNumber = "9509020449089";

        Assert.Equal(string.Empty, window.IdNumberError);
        Assert.True(window.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ATypedBirthDateThatDiffersFromTheIdNumberIsShown()
    {
        var window = Window();
        window.OpenAdd();
        window.IdNumber = "9509020449089";

        window.DateOfBirth = new DateTimeOffset(new DateTime(1995, 9, 3));

        Assert.Equal("This ID number says born 1995-09-02.", window.IdNumberError);
        Assert.False(window.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ATaxNumberThatDoesNotCheckOutShowsTheError()
    {
        var window = Window();
        window.OpenAdd();

        window.TaxNumber = "1044567898";

        Assert.Equal("This tax number doesn't check out.", window.TaxNumberError);
        Assert.False(window.SaveCommand.CanExecute(null));
        Assert.Equal("10 digits starting with 0, 1, 2 or 3. Needed on the IRP5 for anyone who pays tax.", window.TaxNumberHelp);

        window.TaxNumber = "1044567897";

        Assert.Equal(string.Empty, window.TaxNumberError);
    }

    [Fact]
    public void APassportNeedsACountry()
    {
        var window = Window();
        window.OpenAdd();
        FillNewPerson(window);
        window.IdentityIndex = Identity(window, ZaIdentityKind.Passport);
        window.PassportNumber = "A01234567";
        window.DateOfBirth = new DateTimeOffset(new DateTime(1990, 4, 1));

        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal("Choose the country that issued the passport.", window.PassportCountryError);
        Assert.DoesNotContain(Company.Employees, e => e.Name == "Ayanda Zulu");

        window.PassportCountry = window.Countries.First(c => c.Code == "ZWE");
        window.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single(e => e.Name == "Ayanda Zulu");
        Assert.Equal(ZaIdentityKind.Passport, saved.Za!.Identity);
        Assert.Equal("A01234567", saved.Za.PassportNumber);
        Assert.Equal("ZWE", saved.Za.PassportCountry);
        Assert.Equal(new DateTime(1990, 4, 1), saved.Za.DateOfBirth);
    }

    [Fact]
    public void ASouthAfricanPassportAlsoNeedsTheIdNumber()
    {
        var window = Window();
        window.OpenAdd();
        FillNewPerson(window);
        window.IdentityIndex = Identity(window, ZaIdentityKind.Passport);
        window.PassportNumber = "A01234567";
        window.PassportCountry = window.Countries.First(c => c.Code == "ZAF");

        Assert.True(window.IsSouthAfricanPassport);
        Assert.False(window.IdBesideIdentity);
        window.SaveCommand.Execute(null);

        Assert.True(window.IsOpen);
        Assert.Equal("Enter their ID number.", window.IdNumberError);

        window.IdNumber = "9509020449089";
        window.SaveCommand.Execute(null);

        Employee saved = Company.Employees.Single(e => e.Name == "Ayanda Zulu");
        Assert.Equal((ZaIdentityKind.Passport, "A01234567", "ZAF"), (saved.Za!.Identity, saved.Za.PassportNumber, saved.Za.PassportCountry));
        Assert.Equal("9509020449089", saved.Za.IdNumber);
        Assert.Equal(new DateTime(1995, 9, 2), saved.Za.DateOfBirth);
    }

    [Fact]
    public void NaledisTaxCardShowsTheDesignsDecemberFigures()
    {
        var window = Window();
        window.OpenEdit(Staff("Naledi"));

        Assert.Equal("Edit employee: Naledi Mokoena", window.Title);
        Assert.Equal("Tax for December 2026", window.TaxCardTitle);
        Assert.Equal(
            [
                ("Pay and benefits that count for tax", "78,125.00"),
                ("Retirement funds", "-9,750.00"),
                ("Taxable", "68,375.00"),
                ("For the year (x 12)", "820,500.00"),
                ("Tax on that", "233,848.00"),
                ("Less the primary rebate", "-17,820.00"),
                ("Tax for the year", "216,028.00"),
                ("Tax for the month", "18,002.33"),
                ("Medical tax credit (3 people)", "-1,006.00"),
                ("PAYE for the month", "16,996.33"),
            ],
            window.TaxCardLines.Select(l => (l.Name, l.Amount)).ToList());
        Assert.Equal("Extra tax she asked for", window.ExtraTaxLabel);
    }

    [Fact]
    public void NaledisFundsTabShowsTheDesignsSentences()
    {
        var window = Window();
        window.OpenEdit(Staff("Naledi"));

        ZaFundRow pension = Assert.Single(window.RetirementFunds);
        Assert.Equal("Protea Umbrella Pension Fund", pension.Funds[pension.FundIndex].Label);
        Assert.Equal("7.5", pension.Employee);
        Assert.Equal("7.5", pension.Employer);
        Assert.Equal("This month: R4,875.00 from Naledi, R4,875.00 from the company", pension.ThisPay);
        Assert.Equal("Naledi and 2 dependants", window.MedicalPeopleNote);
        Assert.Equal("Medical tax credit R1,006.00 a month. The company's R3,450.00 is a taxable benefit and counts as paid by Naledi.", window.MedicalNote);
        Assert.Equal("The company's R4,875.00 pension contribution is a taxable benefit, and both contributions come off her taxable pay, up to 27.5% of it.",
            window.RetirementNote);
    }

    [Fact]
    public void PietersPayTabShowsHisEarlierPayAndLoan()
    {
        var window = Window();
        window.OpenEdit(Staff("Pieter"));

        Assert.Equal("28,000.00", window.PayAmount);
        Assert.Equal("(R336,000.00 a year)", window.PayYearly);
        Assert.Equal("Earlier pay: 2025-03-01 R26,500.00 a month", window.EarlierPay);
        ZaLoanRow loan = Assert.Single(window.Loans);
        Assert.Equal("Lent 2026-03-01  R27,000.00  Interest 0%  Repaid R1,000.00 a pay", loan.Summary);
        Assert.Equal("Owing now R27,000.00", loan.Owing);
        Assert.Equal("Loans of R3,000 or less are ignored. On bigger loans, interest below the official rate (8.25% now) is a taxable benefit.", window.LoanHelp);
    }

    [Fact]
    public void ThabosUifAndEtiCardCountsHisMonths()
    {
        PayThaboMarchToDecember();
        var window = Window();
        window.OpenEdit(Staff("Thabo"));

        Assert.Equal("1% from Thabo and 1% from the company, up to R177.12 each", window.UifNote);
        Assert.Equal("16 of 24 months used.", window.EtiMonthsUsed);
        Assert.Equal("Thabo turns 30 on 2029-11-05.", window.EtiTurns30);
        Assert.Equal(
            [
                "December 2026: none. His pay was R7,532.31, which is R7,500 or more, so the month doesn't count.",
                "November 2026: R112.50 (month 16, second year rate).",
            ],
            window.EtiMonths);
        Assert.Equal(string.Empty, window.EtiNone);
    }

    [Fact]
    public void SomeoneOver29GetsOneEtiLine()
    {
        var window = Window();
        window.OpenEdit(Staff("Ayesha"));

        Assert.Equal("No ETI: Ayesha is over 29.", window.EtiNone);
        Assert.Empty(window.EtiMonths);
    }

    [Fact]
    public void ThabosLeaveShowsWhatIsUnusedAndWhatEachMonthBuilds()
    {
        var window = Window();
        window.OpenEdit(Staff("Thabo"));

        Assert.Equal("6.00 days unused. Builds 1.25 days a month.", window.LeaveNote);
    }

    [Fact]
    public void SavingAnEditRecordsOneUndoStep()
    {
        Employee ayesha = Staff("Ayesha");
        var window = Window();
        int saved = 0;
        window.Saved += (_, _) => saved++;
        window.OpenEdit(ayesha);

        window.JobTitle = "Café and shop manager";
        window.SaveCommand.Execute(null);

        Assert.False(window.IsOpen);
        Assert.Equal(1, saved);
        Assert.Equal("Café and shop manager", ayesha.Za!.JobTitle);
        Assert.Equal(22_000m * 12, ayesha.PayRate);
        Assert.Equal("1044567897", ayesha.Za.IncomeTaxNumber);

        Undo();

        Assert.Equal("Café manager", ayesha.Za!.JobTitle);
    }

    [Fact]
    public void AddingWritesTheEmployeeAndTheirSouthAfricanDetails()
    {
        var window = Window();
        window.OpenAdd();
        FillNewPerson(window);
        window.IdNumber = "9509020449089";

        window.SaveCommand.Execute(null);

        Employee added = Company.Employees.Single(e => e.Name == "Ayanda Zulu");
        Assert.Equal(PayType.Salary, added.PayType);
        Assert.Equal(PayFrequency.Monthly, added.PayFrequency);
        Assert.Equal(144_000m, added.PayRate);
        Assert.Equal(40m, added.StandardHoursPerWeek);
        Assert.Equal(string.Empty, added.Province);
        Assert.Equal("Ayanda", added.Za!.FirstNames);
        Assert.Equal("Zulu", added.Za.Surname);
        Assert.Equal("A", added.Za.Initials);
        Assert.Equal("9509020449089", added.Za.IdNumber);
        Assert.Equal(new DateTime(1995, 9, 2), added.Za.DateOfBirth);

        Undo();

        Assert.DoesNotContain(Company.Employees, e => e.Name == "Ayanda Zulu");
    }
}
