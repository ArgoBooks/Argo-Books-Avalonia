using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using SgLeaving = ArgoBooks.Core.Models.Payroll.Sg.SgLeaving;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>The sample company's 2026 IR8A comes out as design 3.5 from its October, November and December runs and the months typed in before them.</summary>
public class SgIr8aTests
{
    [Theory]
    [InlineData("EMP-001", 108_000, 9_000, 0, 20_400, 97, 194)]
    [InlineData("EMP-002", 62_400, 5_200, 0, 13_520, 25, 0)]
    [InlineData("EMP-003", 38_400, 3_200, 1_800, 8_680, 52, 136)]
    [InlineData("EMP-004", 28_988, 2_400, 0, 5_375, 64, 0)]
    [InlineData("EMP-005", 24_000, 0, 0, 2_800, 9, 0)]
    [InlineData("EMP-006", 14_400, 0, 0, 2_880, 48, 0)]
    [InlineData("EMP-007", 22_021, 0, 0, 0, 18, 38)]
    public void For_SampleYear_GivesEveryBoxOfTheDesign(string id, int salary, int bonus, int allowances, int employeeCpf, int donations, int mosqueBuildingFund)
    {
        SgIr8aFigures f = SgIr8a.For(SgIr8aSampleCompany.Build(), 2026).Single(r => r.EmployeeId == id).Rounded();

        Assert.Equal(salary, f.Salary);
        Assert.Equal(bonus, f.Bonus);
        Assert.Equal(allowances, f.Allowances);
        Assert.Equal(employeeCpf, f.EmployeeCpf);
        Assert.Equal(donations, f.Donations);
        Assert.Equal(mosqueBuildingFund, f.MosqueBuildingFund);
        Assert.Equal(0m, f.DirectorFees + f.Commission + f.LumpSum + f.LossOfOffice + f.Pension + f.BenefitsInKind + f.ExcessCpf);
        Assert.False(f.OnIr21);
    }

    [Fact]
    public void For_SampleYear_KeepsTheCentsUntilRounded()
    {
        IReadOnlyList<SgIr8aFigures> rows = SgIr8a.For(SgIr8aSampleCompany.Build(), 2026);
        SgIr8aFigures farah = rows.Single(r => r.EmployeeId == "EMP-001");
        SgIr8aFigures nurul = rows.Single(r => r.EmployeeId == "EMP-003");

        Assert.Equal(28_988.90m, rows.Single(r => r.EmployeeId == "EMP-004").Salary);
        Assert.Equal(22_021.66m, rows.Single(r => r.EmployeeId == "EMP-007").Salary);
        Assert.Equal(96.50m, farah.Donations);
        Assert.Equal(193.50m, farah.MosqueBuildingFund);
        Assert.Equal(51.50m, nurul.Donations);
        Assert.Equal(135.50m, nurul.MosqueBuildingFund);
        Assert.Equal(319_810.56m, rows.Sum(r => r.TotalPay));
    }

    [Fact]
    public void For_SampleYear_ListsEveryoneInOrderWithTheirParticulars()
    {
        IReadOnlyList<SgIr8aFigures> rows = SgIr8a.For(SgIr8aSampleCompany.Build(), 2026);

        Assert.Equal(["EMP-001", "EMP-002", "EMP-003", "EMP-004", "EMP-005", "EMP-006", "EMP-007"], rows.Select(r => r.EmployeeId));
        SgIr8aFigures farah = rows[0];
        Assert.Equal("Farah Rahman", farah.Name);
        Assert.Equal(SgIdType.Nric, farah.IdType);
        Assert.Equal("S7812345A", farah.IdNumber);
        Assert.Equal(SgSex.Female, farah.Sex);
        Assert.Equal(new DateTime(1978, 3, 14), farah.DateOfBirth);
        Assert.Equal("Managing director", farah.Designation);
        Assert.Equal("Blk 5 Jalan Sultan, #04-12", farah.Address);
        Assert.Equal("199005", farah.PostalCode);
        Assert.Equal("DBS/POSB", farah.BankName);
        Assert.Null(farah.Commencement);
        Assert.Null(farah.Cessation);

        SgIr8aFigures chen = rows[4];
        Assert.Equal(new DateTime(2026, 7, 1), chen.Commencement);
        Assert.Equal("OCBC", chen.BankName);
        Assert.Equal(SgIdType.Fin, rows[6].IdType);
        Assert.Equal("G5123456T", rows[6].IdNumber);
    }

    [Theory]
    [InlineData("G5123456T", SgIdType.Nric, SgIdType.Fin)]
    [InlineData("s1234567d", SgIdType.Fin, SgIdType.Nric)]
    [InlineData("K1234567", SgIdType.Passport, SgIdType.Passport)]
    [InlineData("G12345678", SgIdType.Passport, SgIdType.Passport)]
    public void For_IdType_ComesFromAnNricOrFinItselfAndOtherwiseFromTheSavedType(string idNumber, SgIdType saved, SgIdType expected)
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        SgEmployee rizal = data.Employees.Single(e => e.Id == "EMP-007").Sg!;
        rizal.IdNumber = idNumber;
        rizal.IdType = saved;

        Assert.Equal(expected, SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-007").IdType);
    }

    [Fact]
    public void For_Ir21FiledIncludingTheYear_MarksTheEmployeeOnIr21()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        Employee rizal = data.Employees.Single(e => e.Id == "EMP-007");
        rizal.Sg!.Leaving = SgIr8aSampleCompany.RizalLeaving(filedOn: new DateTime(2027, 1, 20), includes: [2026]);

        IReadOnlyList<SgIr8aFigures> rows = SgIr8a.For(data, 2026);

        Assert.True(rows.Single(r => r.EmployeeId == "EMP-007").OnIr21);
        Assert.All(rows.Where(r => r.EmployeeId != "EMP-007"), r => Assert.False(r.OnIr21));
        Assert.Null(rows.Single(r => r.EmployeeId == "EMP-007").Cessation);
    }

    [Theory]
    [InlineData(false, 2026)]
    [InlineData(true, 2027)]
    public void For_Ir21NotFiledOrForAnotherYear_KeepsTheEmployeeOnTheIr8a(bool filed, int includes)
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-007").Sg!.Leaving =
            SgIr8aSampleCompany.RizalLeaving(filedOn: filed ? new DateTime(2027, 1, 20) : null, includes: [includes]);

        Assert.False(SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-007").OnIr21);
    }

    [Fact]
    public void For_LastDayInTheYear_IsTheCessation()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-006").EndDate = new DateTime(2026, 12, 31);

        Assert.Equal(new DateTime(2026, 12, 31), SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-006").Cessation);
    }

    [Fact]
    public void For_VoidedAndDraftRuns_CountForNothing()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        PayRun december = data.PayRuns.Single(r => r.PeriodStart.Month == 12);
        december.Status = PayRunStatus.Void;
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-2026-12-VOID",
            Status = PayRunStatus.Approved,
            VoidsPayRunId = december.Id,
            PeriodStart = december.PeriodStart,
            PeriodEnd = december.PeriodEnd,
            PayDate = december.PayDate,
            Lines = december.Lines.Select(Negated).ToList(),
        });
        PayRun draft = SgIr8aSampleCompany.Build().PayRuns.Single(r => r.PeriodStart.Month == 12);
        draft.Id = "PR-2026-12-DRAFT";
        draft.Status = PayRunStatus.Draft;
        data.PayRuns.Add(draft);

        SgIr8aFigures farah = SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-001");

        Assert.Equal(99_000m, farah.Salary);
        Assert.Equal(0m, farah.Bonus);
        Assert.Equal(17_600m, farah.EmployeeCpf);
    }

    [Fact]
    public void For_DecemberPaidInJanuary_CountsInTheYearItWasEarned()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.PayRuns.Single(r => r.PeriodStart.Month == 12).PayDate = new DateTime(2027, 1, 5);

        Assert.Equal(108_000m, SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-001").Salary);
        Assert.Empty(SgIr8a.For(data, 2027));
    }

    [Fact]
    public void For_EarlierMonthsWithoutIr8aAmounts_ReportsTheirWagesAsSalaryAndBonus()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        SgEmployee tan = data.Employees.Single(e => e.Id == "EMP-002").Sg!;
        tan.EarlierIr8a.Clear();
        tan.EarlierMonths[0].Aw = 1_000m;

        SgIr8aFigures f = SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-002");

        Assert.Equal(62_400m, f.Salary);
        Assert.Equal(6_200m, f.Bonus);
    }

    [Fact]
    public void For_AMonthTypedInAndAlsoRun_CountsOnce()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        SgEmployee tan = data.Employees.Single(e => e.Id == "EMP-002").Sg!;
        tan.EarlierIr8a.Clear();
        tan.EarlierMonths.Add(new SgEarlierMonth { Month = new DateTime(2026, 10, 1), Ow = 5_200m, CpfEmployee = 1_040m, CpfEmployer = 884m, FundAmount = 2m });

        SgIr8aFigures f = SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-002");

        Assert.Equal(13_520m, f.EmployeeCpf);
        Assert.Equal(25m, f.Donations);
        Assert.Equal(62_400m, f.Salary);
    }

    [Fact]
    public void For_BenefitsInKind_GoInD8AndTheBenefitsList()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-002").Sg!.Benefits.Add(SgIr8aSampleCompany.Housing());

        Assert.Equal(19_200m, SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-002").BenefitsInKind);
        Assert.Equal(["EMP-002"], SgIr8a.Benefits(data, 2026).Keys);
    }

    [Fact]
    public void For_ForeignAddress_IsLeftOff()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-001").Address = new Address { Street = "12 Jalan Ampang", City = "Kuala Lumpur", ZipCode = "50450", Country = "Malaysia" };

        SgIr8aFigures farah = SgIr8a.For(data, 2026).Single(r => r.EmployeeId == "EMP-001");

        Assert.Equal(string.Empty, farah.Address);
        Assert.Equal(string.Empty, farah.PostalCode);
        Assert.Empty(SgIr8a.Problems(data, 2026));
    }

    [Fact]
    public void Problems_SampleYear_HasNone() => Assert.Empty(SgIr8a.Problems(SgIr8aSampleCompany.Build(), 2026));

    [Fact]
    public void Problems_MissingDateOfBirthAndASharedId_AreListed()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-002").Sg!.DateOfBirth = null;
        data.Employees.Single(e => e.Id == "EMP-006").Sg!.IdNumber = "s8023456b ";

        IReadOnlyList<SgIr8aProblem> problems = SgIr8a.Problems(data, 2026);

        Assert.Equal(
            [
                new SgIr8aProblem("EMP-002", SgIr8a.NoDateOfBirth),
                new SgIr8aProblem("EMP-002", SgIr8a.DuplicateId),
                new SgIr8aProblem("EMP-006", SgIr8a.DuplicateId),
            ],
            problems);
    }

    [Fact]
    public void Problems_BadPostalCodeAndPayWithoutABox_AreListed()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        data.Employees.Single(e => e.Id == "EMP-001").Address.ZipCode = "1990";
        data.PayRuns[0].Lines.Single(l => l.EmployeeId == "EMP-003").Sg!.Earnings.Add(SgIr8aSampleCompany.Pay("custom-1", SgIr8aBox.Unset, 50m));
        data.Settings.Company.SgPayroll = new SgPayrollSetup { PayItems = [.. SgPayItem.Defaults(), new SgPayItem { Id = "custom-1", Name = "Meal allowance" }] };

        Assert.Equal(
            [
                new SgIr8aProblem(string.Empty, SgIr8a.NoIr8aBox),
                new SgIr8aProblem("EMP-001", SgIr8a.PostalCode),
                new SgIr8aProblem("EMP-003", SgIr8a.NoIr8aBox),
            ],
            SgIr8a.Problems(data, 2026));
    }

    [Fact]
    public void Problems_EmployeeOnIr21_IsLeftOut()
    {
        CompanyData data = SgIr8aSampleCompany.Build();
        SgEmployee rizal = data.Employees.Single(e => e.Id == "EMP-007").Sg!;
        rizal.Leaving = SgIr8aSampleCompany.RizalLeaving(filedOn: new DateTime(2027, 1, 20), includes: [2026]);
        rizal.DateOfBirth = null;

        Assert.Empty(SgIr8a.Problems(data, 2026));
    }

    private static PayRunLine Negated(PayRunLine line) => new()
    {
        EmployeeId = line.EmployeeId,
        EmployeeName = line.EmployeeName,
        GrossPay = -line.GrossPay,
        NetPay = -line.NetPay,
        Sg = new SgPayLine
        {
            WageMonth = line.Sg!.WageMonth,
            Earnings = line.Sg.Earnings.Select(e => SgIr8aSampleCompany.Pay(e.ItemId, e.Ir8aBox, -e.Amount)).ToList(),
            Statutory = line.Sg.Statutory.Select(s => s.Negated()).ToList(),
            MbmfMendaki = -line.Sg.MbmfMendaki,
        },
    };
}

/// <summary>Kampong Glam Bakehouse from design 3.1: seven employees with January to September typed in (3.4) and the October, November and December runs of 3.2 and 3.3.</summary>
internal static class SgIr8aSampleCompany
{
    public static CompanyData Build()
    {
        var data = new CompanyData();
        data.Employees.AddRange(
        [
            Staff("EMP-001", "Farah Rahman", "S7812345A", SgIdType.Nric, SgCitizenship.Citizen, SgRace.Malay, muslim: true, new DateTime(1978, 3, 14), SgSex.Female,
                "Managing director", "DBS/POSB", new DateTime(2019, 12, 2), Months(9, 9_000m, 1_600m, 1_360m, 24m, 8m), Earlier(salary: 81_000m),
                new Address { Street = "Blk 5 Jalan Sultan, #04-12", ZipCode = "199005" }),
            Staff("EMP-002", "Tan Wei Ming", "S8023456B", SgIdType.Nric, SgCitizenship.Citizen, SgRace.Chinese, muslim: false, new DateTime(1980, 6, 2), SgSex.Male,
                "Head baker", "DBS/POSB", new DateTime(2020, 1, 6), Months(9, 5_200m, 1_040m, 884m, 2m, 0m), Earlier(salary: 46_800m)),
            Staff("EMP-003", "Nurul Huda binte Ismail", "S8834567C", SgIdType.Nric, SgCitizenship.Citizen, SgRace.Malay, muslim: true, new DateTime(1988, 9, 21), SgSex.Female,
                "Baker", "OCBC", new DateTime(2021, 4, 1), Months(9, 3_350m, 670m, 570m, 15m, 4m), Earlier(salary: 28_800m, allowances: 1_350m)),
            Staff("EMP-004", "Arjun s/o Ramasamy", "S6612345F", SgIdType.Nric, SgCitizenship.Citizen, SgRace.Indian, muslim: false, new DateTime(1966, 11, 20), SgSex.Male,
                "Delivery driver", "DBS/POSB", new DateTime(2022, 2, 7), Months(9, 2_400m, 432m, 384m, 5m, 0m), Earlier(salary: 21_600m)),
            Staff("EMP-005", "Chen Mei Ling", "T0512345Z", SgIdType.Nric, SgCitizenship.PermanentResident, SgRace.Chinese, muslim: false, new DateTime(1990, 3, 3), SgSex.Female,
                "Pastry chef", "OCBC", new DateTime(2026, 7, 1),
                // July and August are her first year as a permanent resident, at Table 2's 5% from her; September is Table 3's 15%.
                [Month(7, 4_000m, 200m, 160m, 1.50m, 0m), Month(8, 4_000m, 200m, 160m, 1.50m, 0m), Month(9, 4_000m, 600m, 360m, 1.50m, 0m)],
                Earlier(salary: 12_000m), new Address { Street = "Blk 123 Toa Payoh Lorong 1, #08-456", ZipCode = "310123" }),
            Staff("EMP-006", "Daniel Pereira", "T0412345F", SgIdType.Nric, SgCitizenship.Citizen, SgRace.Eurasian, muslim: false, new DateTime(2004, 2, 9), SgSex.Male,
                "Counter staff", "DBS/POSB", new DateTime(2023, 9, 4), Months(9, 1_200m, 240m, 204m, 4m, 0m), Earlier(salary: 10_800m)),
            Staff("EMP-007", "Rizal bin Hamzah", "G5123456T", SgIdType.Fin, SgCitizenship.Foreigner, SgRace.Malay, muslim: true, new DateTime(1995, 5, 5), SgSex.Male,
                "Bakery assistant", "DBS/POSB", new DateTime(2025, 3, 3), Months(9, 1_800m, 0m, 0m, 4.50m, 1.50m), Earlier(salary: 16_200m)),
        ]);
        data.Employees.Single(e => e.Id == "EMP-006").PayType = PayType.Hourly;
        data.Employees.Single(e => e.Id == "EMP-006").PayRate = 12.50m;
        data.Employees.Single(e => e.Id == "EMP-007").Sg!.Pass = SgPass.WorkPermit;

        data.PayRuns.Add(NormalMonth(10, new DateTime(2026, 10, 30), sdlRounding: -0.38m));
        data.PayRuns.Add(NormalMonth(11, new DateTime(2026, 11, 30), sdlRounding: -0.38m));
        data.PayRuns.Add(Run(12, new DateTime(2026, 12, 31),
            Line("EMP-001", 12, 15_174.00m, [Pay("basic", SgIr8aBox.Salary, 9_000m), Pay("aws", SgIr8aBox.Bonus, 9_000m)],
                [Cpf(2_800m, 2_380m), Fund(SgStatutoryCodes.Mbmf, 26.00m), Sdl(11.25m), new PayrollStatutoryLine { Code = SgStatutoryCodes.SdlRounding, AgencyId = SgAgencies.Cpf, Employer = -0.55m }], mendaki: 8.50m),
            Line("EMP-002", 12, 8_317.00m, [Pay("basic", SgIr8aBox.Salary, 5_200m), Pay("aws", SgIr8aBox.Bonus, 5_200m)],
                [Cpf(2_080m, 1_768m), Fund(SgStatutoryCodes.Cdac, 3.00m), Sdl(11.25m)]),
            Line("EMP-003", 12, 5_218.00m, [Pay("basic", SgIr8aBox.Salary, 3_200m), Pay("transport", SgIr8aBox.Allowances, 150m), Pay("aws", SgIr8aBox.Bonus, 3_200m)],
                [Cpf(1_310m, 1_114m), Fund(SgStatutoryCodes.Mbmf, 22.00m), Sdl(11.25m)], mendaki: 7.50m),
            Line("EMP-004", 12, 4_356.90m, [Pay("basic", SgIr8aBox.Salary, 2_400m), Pay("overtime", SgIr8aBox.Salary, 188.90m), Pay("aws", SgIr8aBox.Bonus, 2_400m)],
                [Cpf(623m, 624m), Fund(SgStatutoryCodes.Sinda, 9.00m), Sdl(11.25m)]),
            Line("EMP-005", 12, 3_398.50m, [Pay("basic", SgIr8aBox.Salary, 4_000m)], [Cpf(600m, 360m), Fund(SgStatutoryCodes.Cdac, 1.50m), Sdl(10.00m)]),
            Line("EMP-006", 12, 956.00m, [Pay("basic", SgIr8aBox.Salary, 1_200m)], [Cpf(240m, 204m), Fund(SgStatutoryCodes.Ecf, 4.00m), Sdl(3.00m)]),
            Line("EMP-007", 12, 2_215.16m, [Pay("basic", SgIr8aBox.Salary, 1_800m), Pay("overtime", SgIr8aBox.Salary, 283.20m), Pay("rest-day", SgIr8aBox.Salary, 138.46m)],
                [Fund(SgStatutoryCodes.Mbmf, 6.50m, SgAgencies.Muis), Sdl(5.55m)], mendaki: 1.50m)));
        return data;
    }

    /// <summary>Rizal's notice and last day from design 3.7, with an IR21 filed on the day given.</summary>
    public static SgLeaving RizalLeaving(DateTime? filedOn, List<int> includes) => new()
    {
        NoticeGivenOn = new DateTime(2027, 1, 4),
        LastDay = new DateTime(2027, 2, 26),
        Reason = SgLeavingReason.Resigned,
        Ir21 = new SgIr21 { FiledOn = filedOn, IncludesYears = includes },
    };

    /// <summary>A flat the employer rents for the employee: rent 24,000, 6,000 of it paid back by the employee, utilities 1,200, worth 19,200 on Appendix 8A.</summary>
    public static SgYearBenefits Housing() => new()
    {
        Year = 2026,
        Accommodation =
        [
            new SgAccommodation
            {
                Address = "Blk 88 Tiong Bahru Road, #10-21", From = new DateTime(2026, 1, 1), To = new DateTime(2026, 12, 31), Days = 365,
                EmployeesSharing = 2, RentPaidByEmployer = 24_000m, RentPaidByEmployee = 6_000m, Utilities = 1_200m,
            },
        ],
    };

    public static SgEarning Pay(string itemId, SgIr8aBox box, decimal amount) => new() { ItemId = itemId, Name = itemId, Ir8aBox = box, Amount = amount };

    private static Employee Staff(string id, string name, string idNumber, SgIdType idType, SgCitizenship citizenship, SgRace race, bool muslim, DateTime born, SgSex sex,
        string job, string bank, DateTime started, List<SgEarlierMonth> months, SgEarlierIr8a earlier, Address? address = null) => new()
    {
        Id = id,
        Name = name,
        StartDate = started,
        Address = address ?? new Address(),
        Sg = new SgEmployee
        {
            IdNumber = idNumber,
            IdType = idType,
            BankName = bank,
            Citizenship = citizenship,
            PrSince = citizenship == SgCitizenship.PermanentResident ? new DateTime(2025, 8, 10) : null,
            DateOfBirth = born,
            Sex = sex,
            Race = race,
            Muslim = muslim,
            JobTitle = job,
            EarlierMonths = months,
            EarlierIr8a = [earlier],
        },
    };

    private static List<SgEarlierMonth> Months(int through, decimal ow, decimal cpfEmployee, decimal cpfEmployer, decimal fund, decimal mendaki) =>
        Enumerable.Range(1, through).Select(m => Month(m, ow, cpfEmployee, cpfEmployer, fund, mendaki)).ToList();

    private static SgEarlierMonth Month(int month, decimal ow, decimal cpfEmployee, decimal cpfEmployer, decimal fund, decimal mendaki) => new()
    {
        Month = new DateTime(2026, month, 1), Ow = ow, CpfEmployee = cpfEmployee, CpfEmployer = cpfEmployer, FundAmount = fund, MbmfMendaki = mendaki,
    };

    private static SgEarlierIr8a Earlier(decimal salary, decimal allowances = 0m) => new() { Year = 2026, Salary = salary, Allowances = allowances };

    private static PayRun NormalMonth(int month, DateTime payDate, decimal sdlRounding) => Run(month, payDate,
        Line("EMP-001", month, 7_376.00m, [Pay("basic", SgIr8aBox.Salary, 9_000m)],
            [Cpf(1_600m, 1_360m), Fund(SgStatutoryCodes.Mbmf, 24.00m), Sdl(11.25m), new PayrollStatutoryLine { Code = SgStatutoryCodes.SdlRounding, AgencyId = SgAgencies.Cpf, Employer = sdlRounding }], mendaki: 8.00m),
        Line("EMP-002", month, 4_158.00m, [Pay("basic", SgIr8aBox.Salary, 5_200m)], [Cpf(1_040m, 884m), Fund(SgStatutoryCodes.Cdac, 2.00m), Sdl(11.25m)]),
        Line("EMP-003", month, 2_665.00m, [Pay("basic", SgIr8aBox.Salary, 3_200m), Pay("transport", SgIr8aBox.Allowances, 150m)],
            [Cpf(670m, 570m), Fund(SgStatutoryCodes.Mbmf, 15.00m), Sdl(8.38m)], mendaki: 4.00m),
        Line("EMP-004", month, 1_963.00m, [Pay("basic", SgIr8aBox.Salary, 2_400m)], [Cpf(432m, 384m), Fund(SgStatutoryCodes.Sinda, 5.00m), Sdl(6.00m)]),
        Line("EMP-005", month, 3_398.50m, [Pay("basic", SgIr8aBox.Salary, 4_000m)], [Cpf(600m, 360m), Fund(SgStatutoryCodes.Cdac, 1.50m), Sdl(10.00m)]),
        Line("EMP-006", month, 956.00m, [Pay("basic", SgIr8aBox.Salary, 1_200m)], [Cpf(240m, 204m), Fund(SgStatutoryCodes.Ecf, 4.00m), Sdl(3.00m)]),
        Line("EMP-007", month, 1_795.50m, [Pay("basic", SgIr8aBox.Salary, 1_800m)], [Fund(SgStatutoryCodes.Mbmf, 4.50m, SgAgencies.Muis), Sdl(4.50m)], mendaki: 1.50m));

    private static PayRun Run(int month, DateTime payDate, params PayRunLine[] lines) => new()
    {
        Id = $"PR-2026-{month:00}",
        Status = PayRunStatus.Approved,
        PayDate = payDate,
        PeriodStart = new DateTime(2026, month, 1),
        PeriodEnd = new DateTime(2026, month, 1).AddMonths(1).AddDays(-1),
        RateEditionId = "SG-2026",
        ApprovedAt = payDate,
        Lines = [.. lines],
    };

    private static PayRunLine Line(string employeeId, int month, decimal net, List<SgEarning> earnings, List<PayrollStatutoryLine> statutory, decimal mendaki = 0m) => new()
    {
        EmployeeId = employeeId,
        GrossPay = earnings.Sum(e => e.Amount),
        NetPay = net,
        Sg = new SgPayLine { WageMonth = new DateTime(2026, month, 1), Earnings = earnings, Statutory = statutory, MbmfMendaki = mendaki },
    };

    private static PayrollStatutoryLine Cpf(decimal employee, decimal employer) =>
        new() { Code = SgStatutoryCodes.Cpf, Name = "CPF", AgencyId = SgAgencies.Cpf, AgencyName = SgAgencies.Name(SgAgencies.Cpf), Employee = employee, Employer = employer };

    private static PayrollStatutoryLine Fund(string code, decimal amount, string agency = SgAgencies.Cpf) =>
        new() { Code = code, Name = code.ToUpperInvariant(), AgencyId = agency, AgencyName = SgAgencies.Name(agency), Employee = amount };

    private static PayrollStatutoryLine Sdl(decimal amount) =>
        new() { Code = SgStatutoryCodes.Sdl, Name = "SDL", AgencyId = SgAgencies.Cpf, AgencyName = SgAgencies.Name(SgAgencies.Cpf), Employer = amount };
}
