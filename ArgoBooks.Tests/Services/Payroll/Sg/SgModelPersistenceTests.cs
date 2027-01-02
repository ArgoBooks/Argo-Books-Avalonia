using System.Collections;
using System.Reflection;
using System.Text.Json.Serialization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Sg;
using Xunit;
using SgLeaving = ArgoBooks.Core.Models.Payroll.Sg.SgLeaving;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>Singapore employees, pay run lines and payroll setup survive a save and a reopen, and the fixed tables the other parts build on hold the design's values.</summary>
public class SgModelPersistenceTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"argo-sg-payroll-{Guid.NewGuid():N}.argo");

    private readonly List<string> _temps = [];

    private static FileService Service() => new(new CompressionService(), new FooterService(), new EncryptionService());

    private async Task<string> Open(FileService service)
    {
        string temp = await service.OpenCompanyAsync(_file);
        _temps.Add(temp);
        return temp;
    }

    public void Dispose()
    {
        foreach (string temp in _temps.Where(Directory.Exists))
        {
            Directory.Delete(temp, recursive: true);
        }

        if (File.Exists(_file))
        {
            File.Delete(_file);
        }

        GC.SuppressFinalize(this);
    }

    // Chen Mei Ling from the design's sample company, with her September 2026 as an earlier month and a leaving with an IR21.
    private static Employee ChenMeiLing() => new()
    {
        Id = "EMP-005",
        Name = "Chen Mei Ling",
        StartDate = new DateTime(2026, 7, 1),
        Address = new Address { Street = "Blk 123 Toa Payoh Lorong 1, #08-456", ZipCode = "310123" },
        Sg = new SgEmployee
        {
            IdNumber = "T0512345Z",
            IdType = SgIdType.Nric,
            BankAccountNumber = "601234567001",
            BankName = "OCBC",
            Citizenship = SgCitizenship.PermanentResident,
            PrSince = new DateTime(2025, 8, 10),
            PrRates = SgPrRates.Graduated,
            Pass = SgPass.None,
            DateOfBirth = new DateTime(1990, 3, 3),
            Sex = SgSex.Female,
            Race = SgRace.Chinese,
            Muslim = false,
            Funds = [new SgFundChoice { Fund = SgFund.Cdac, Mode = SgFundMode.Fixed, FixedAmount = 2m }],
            JobTitle = "Pastry chef",
            Workman = true,
            ManagerOrExecutive = false,
            WorkWeek = SgWorkWeek.FiveDays,
            RestDay = DayOfWeek.Sunday,
            Salaries = [new SgSalary { From = new DateTime(2026, 7, 1), Items = [new SgSalaryItem { ItemId = "basic", MonthlyAmount = 4_000m }] }],
            Email = "meiling.chen@example.sg",
            Mobile = "+65 9123 4567",
            UnusedLeaveDays = 7m,
            EarlierMonths =
            [
                new SgEarlierMonth { Month = new DateTime(2026, 9, 1), Ow = 4_000m, Aw = 0m, CpfEmployee = 600m, CpfEmployer = 360m, FundAmount = 1.50m, MbmfMendaki = 0m },
            ],
            EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 12_000m, Bonus = 100m, DirectorFees = 200m, Allowances = 300m, Commission = 400m, LumpSum = 500m }],
            Benefits =
            [
                new SgYearBenefits
                {
                    Year = 2026,
                    Accommodation =
                    [
                        new SgAccommodation
                        {
                            Address = "Blk 123 Toa Payoh Lorong 1, #08-456",
                            From = new DateTime(2026, 7, 1),
                            To = new DateTime(2026, 12, 31),
                            Days = 184,
                            EmployeesSharing = 2,
                            RentPaidByEmployer = 9_000m,
                            RentPaidByEmployee = 1_200m,
                            Utilities = 600m,
                            Driver = 10m,
                            Servant = 20m,
                        },
                    ],
                    HotelCost = 1_000m,
                    HotelPaidByEmployee = 200m,
                    LeavePassages = 1m,
                    InterestPaid = 2m,
                    InsurancePremiums = 3m,
                    Holidays = 4m,
                    Education = 5m,
                    ClubFees = 6m,
                    AssetGains = 7m,
                    MotorVehicle = 8m,
                    CarBenefit = 9m,
                    OtherBenefits = 10m,
                },
            ],
            Leaving = new SgLeaving
            {
                NoticeGivenOn = new DateTime(2027, 1, 4),
                LastDay = new DateTime(2027, 2, 26),
                Reason = SgLeavingReason.Resigned,
                Ir21 = new SgIr21
                {
                    Exemptions = ["short-stay"],
                    FiledOn = new DateTime(2027, 1, 20),
                    Reference = "IR21-2027-0001",
                    IncludesYears = [2026, 2027],
                    DirectiveOn = new DateTime(2027, 2, 1),
                    TaxToPay = 812.40m,
                    TaxPaidOn = new DateTime(2027, 2, 10),
                    ReleasedOn = new DateTime(2027, 2, 12),
                },
            },
        },
    };

    // Farah's MBMF fixed by its three parts, which Chen's CDAC choice has no use for.
    private static Employee FarahRahman() => new()
    {
        Id = "EMP-001",
        Name = "Farah Rahman",
        Sg = new SgEmployee
        {
            IdNumber = "S7812345A",
            Muslim = true,
            Race = SgRace.Malay,
            Funds = [new SgFundChoice { Fund = SgFund.Mbmf, Mode = SgFundMode.Fixed, FixedAmount = 24m, MbmfParts = new SgMbmfParts { MosqueBuilding = 10m, ReligiousEducation = 6m, Mendaki = 8m } }],
        },
    };

    // Arjun's December 2026 with every entry box filled in as well.
    private static SgPayLine EveryField() => new()
    {
        Statutory =
        [
            new PayrollStatutoryLine { Code = SgStatutoryCodes.Cpf, Name = "CPF", AgencyId = SgAgencies.Cpf, AgencyName = "CPF Board", Employee = 623m, Employer = 624m, Wages = 4_988.90m },
            new PayrollStatutoryLine { Code = SgStatutoryCodes.Sinda, Name = "SINDA", AgencyId = SgAgencies.Cpf, AgencyName = "CPF Board", Employee = 9m, Wages = 4_988.90m },
            new PayrollStatutoryLine { Code = SgStatutoryCodes.Sdl, Name = "SDL", AgencyId = SgAgencies.Cpf, AgencyName = "CPF Board", Employer = 11.25m, Wages = 4_500m },
        ],
        DaysWorked = 20m,
        Hours = 4m,
        OvertimeHours = 10m,
        RestDays = new SgRestDays { EmployerFull = 1m, EmployerHalf = 0.5m, EmployeeFull = 2m, EmployeeHalf = 1.5m },
        HolidaysWorked = 1m,
        LeaveNotTakenDays = 3m,
        OneOffs = [new SgEarning { ItemId = "aws", Name = "Annual wage supplement", Role = SgItemRole.Aws, Cpf = SgCpfWage.Additional, Ir8aBox = SgIr8aBox.Bonus, Amount = 2_400m }],
        Deductions = [new SgDeduction { Kind = SgDeductionKind.Loan, Name = "Staff loan", Amount = 100m }],
        HeldForTaxClearance = true,
        WageMonth = new DateTime(2026, 12, 1),
        WorkingDays = 23m,
        HourlyBasic = 12.59m,
        DailyBasic = 110.77m,
        DailyGross = 110.77m,
        Earnings =
        [
            new SgEarning { ItemId = "overtime", Name = "Overtime", Role = SgItemRole.Overtime, Cpf = SgCpfWage.Ordinary, Ir8aBox = SgIr8aBox.Salary, Quantity = 10m, Rate = 18.89m, Amount = 188.90m },
        ],
        Ow = 2_588.90m,
        Aw = 2_400m,
        OwSubject = 2_588.90m,
        AwSubject = 2_400m,
        CpfTable = "1",
        CpfBand = "Above 60 to 65",
        CpfTotal = 1_247m,
        CpfEmployee = 623m,
        AwTopUp = [new SgAwTopUpMonth { Month = new DateTime(2026, 6, 1), Total = 11_702m, Employee = 6_325m }],
        ExcessCpf = 12.34m,
        MbmfMendaki = 1.50m,
    };

    private static SgPayrollSetup Setup() => new()
    {
        Uen = "201912345K",
        CpfSubmissionNumber = "201912345KPTE01",
        WorkWeek = SgWorkWeek.SixDays,
        RestDay = DayOfWeek.Saturday,
        PayDay = SgPayDay.LastDay,
        CommunityChest = true,
        AisRegistered = true,
        DeclarantName = "Farah Rahman",
        DeclarantDesignation = "Managing director",
        DeclarantPhone = "6291 4455",
        DeclarantEmail = "farah.rahman@example.sg",
        PayItems =
        [
            .. SgPayItem.Defaults(),
            new SgPayItem { Id = "uniform", Name = "Uniform", Role = SgItemRole.Custom, PaidAs = SgPaidAs.OneOff, Cpf = SgCpfWage.None, Ir8aBox = SgIr8aBox.NotTaxable, NotTaxableReason = "Reimbursement of work expenses" },
        ],
    };

    [Fact]
    public async Task EmployeesLineAndSetup_SurviveASaveAndReopen()
    {
        FileService service = Service();
        await service.CreateCompanyAsync(_file, "Kampong Glam Bakehouse Pte. Ltd.");
        string temp = await Open(service);
        CompanyData data = await service.LoadCompanyDataAsync(temp);

        data.Employees.Add(FarahRahman());
        data.Employees.Add(ChenMeiLing());
        data.PayRuns.Add(new PayRun
        {
            Id = "PR-0003",
            PayDate = new DateTime(2026, 12, 31),
            PeriodStart = new DateTime(2026, 12, 1),
            PeriodEnd = new DateTime(2026, 12, 31),
            Status = PayRunStatus.Approved,
            Lines = [new PayRunLine { EmployeeId = "EMP-004", EmployeeName = "Arjun s/o Ramasamy", GrossPay = 4_988.90m, NetPay = 4_356.90m, Sg = EveryField() }],
        });
        data.Settings.Company.SgPayroll = Setup();

        await service.SaveCompanyDataAsync(temp, data);
        await service.SaveCompanyAsync(_file, temp);

        FileService reopened = Service();
        CompanyData loaded = await reopened.LoadCompanyDataAsync(await Open(reopened));

        Employee chen = loaded.Employees.Single(e => e.Id == "EMP-005");
        AssertSame(ChenMeiLing().Sg, chen.Sg, "Chen");
        Assert.Equal("Blk 123 Toa Payoh Lorong 1, #08-456", chen.Address.Street);
        Assert.Equal("310123", chen.Address.ZipCode);
        Assert.Equal(new DateTime(2026, 7, 1), chen.StartDate);
        AssertSame(FarahRahman().Sg, loaded.Employees.Single(e => e.Id == "EMP-001").Sg, "Farah");
        AssertSame(EveryField(), Assert.Single(Assert.Single(loaded.PayRuns).Lines).Sg, "Line");
        AssertSame(Setup(), loaded.Settings.Company.SgPayroll, "Setup");
    }

    [Fact]
    public void ComputedTotals_AddTheirParts()
    {
        Assert.Equal(624m, EveryField().CpfEmployer);
        Assert.Equal(24m, FarahRahman().Sg!.Funds[0].MbmfParts!.Total);

        // Rent 9,000 less 1,200, utilities and housekeeping 630, hotel 800, items 4a to 4j 55.
        Assert.Equal(9_285m, ChenMeiLing().Sg!.Benefits[0].Total);
    }

    [Fact]
    public void EveryStoredMember_IsAPropertyWithItsJsonName()
    {
        Type[] types = typeof(SgEmployee).Assembly.GetTypes()
            .Where(t => t.Namespace is "ArgoBooks.Core.Models.Payroll.Sg" or "ArgoBooks.Core.Models.Payroll.Sg.Rates" && t.IsClass && !t.IsAbstract && t.IsPublic)
            .ToArray();
        Assert.Contains(typeof(SgPayLine), types);
        Assert.Contains(typeof(SgPayrollRateTable), types);

        foreach (Type type in types)
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance));
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite))
            {
                Assert.True(property.GetCustomAttribute<JsonPropertyNameAttribute>() != null, $"{type.Name}.{property.Name} has no JSON name.");
            }
        }
    }

    [Fact]
    public void DefaultPayItems_AreTheThirteenOfTheDesign()
    {
        List<SgPayItem> items = SgPayItem.Defaults();

        Assert.Equal(
            ["basic", "fixed-allowance", "transport", "overtime", "rest-day", "public-holiday", "commission", "aws", "bonus", "leave-not-taken", "director-fees", "notice-pay", "retrenchment"],
            items.Select(i => i.Id));
        Assert.All(items, i => Assert.True(i.BuiltIn));
        Assert.All(items, i => Assert.Null(i.NotTaxableReason));
        Assert.Equal(items.Count, items.Select(i => i.Role).Distinct().Count());
    }

    [Theory]
    [InlineData("basic", "Basic salary", SgItemRole.Basic, SgPaidAs.MonthlyAmount, SgCpfWage.Ordinary, SgIr8aBox.Salary, true)]
    [InlineData("fixed-allowance", "Fixed allowance", SgItemRole.FixedAllowance, SgPaidAs.MonthlyAmount, SgCpfWage.Ordinary, SgIr8aBox.Allowances, true)]
    [InlineData("transport", "Transport allowance", SgItemRole.TransportAllowance, SgPaidAs.MonthlyAmount, SgCpfWage.Ordinary, SgIr8aBox.Allowances, false)]
    [InlineData("overtime", "Overtime", SgItemRole.Overtime, SgPaidAs.OvertimeHours, SgCpfWage.Ordinary, SgIr8aBox.Salary, false)]
    [InlineData("rest-day", "Rest day pay", SgItemRole.RestDay, SgPaidAs.DaysDailyBasic, SgCpfWage.Ordinary, SgIr8aBox.Salary, false)]
    [InlineData("public-holiday", "Public holiday pay", SgItemRole.PublicHoliday, SgPaidAs.DaysDailyBasic, SgCpfWage.Ordinary, SgIr8aBox.Salary, false)]
    [InlineData("commission", "Commission", SgItemRole.Commission, SgPaidAs.OneOff, SgCpfWage.Ordinary, SgIr8aBox.Commission, false)]
    [InlineData("aws", "Annual wage supplement", SgItemRole.Aws, SgPaidAs.OneOff, SgCpfWage.Additional, SgIr8aBox.Bonus, false)]
    [InlineData("bonus", "Bonus", SgItemRole.Bonus, SgPaidAs.OneOff, SgCpfWage.Additional, SgIr8aBox.Bonus, false)]
    [InlineData("leave-not-taken", "Leave not taken", SgItemRole.LeaveNotTaken, SgPaidAs.DaysDailyGross, SgCpfWage.Additional, SgIr8aBox.Salary, false)]
    [InlineData("director-fees", "Director's fees", SgItemRole.DirectorFees, SgPaidAs.OneOff, SgCpfWage.None, SgIr8aBox.DirectorFees, false)]
    [InlineData("notice-pay", "Salary in lieu of notice", SgItemRole.NoticePay, SgPaidAs.OneOff, SgCpfWage.None, SgIr8aBox.LumpSum, false)]
    [InlineData("retrenchment", "Retrenchment benefit", SgItemRole.Retrenchment, SgPaidAs.OneOff, SgCpfWage.None, SgIr8aBox.LossOfOffice, false)]
    public void DefaultPayItem_HasTheDesignsTreatment(string id, string name, SgItemRole role, SgPaidAs paidAs, SgCpfWage cpf, SgIr8aBox box, bool inGrossRate)
    {
        SgPayItem item = SgPayItem.Defaults().Single(i => i.Id == id);

        Assert.Equal(name, item.Name);
        Assert.Equal(role, item.Role);
        Assert.Equal(paidAs, item.PaidAs);
        Assert.Equal(cpf, item.Cpf);
        Assert.Equal(box, item.Ir8aBox);
        Assert.Equal(inGrossRate, item.InGrossRate);
    }

    [Theory]
    [InlineData(SgStatutoryCodes.Cpf, "01")]
    [InlineData(SgStatutoryCodes.CpfAwTopUp, "01")]
    [InlineData(SgStatutoryCodes.Mbmf, "02")]
    [InlineData(SgStatutoryCodes.Sinda, "03")]
    [InlineData(SgStatutoryCodes.Cdac, "04")]
    [InlineData(SgStatutoryCodes.Ecf, "05")]
    [InlineData(SgStatutoryCodes.CommunityChest, "10")]
    [InlineData(SgStatutoryCodes.Sdl, "11")]
    [InlineData(SgStatutoryCodes.SdlRounding, "11")]
    [InlineData("paye", null)]
    public void PaymentCode_IsTheCpfSubmissionsCode(string code, string? expected)
    {
        Assert.Equal(expected, SgStatutoryCodes.PaymentCode(code));
    }

    [Fact]
    public void StatutoryCodesAndAgencies_HaveTheirFixedValues()
    {
        Assert.Equal(
            ["cpf", "cdac", "ecf", "mbmf", "sinda", "community-chest", "sdl", "sdl-rounding", "cpf-aw-topup"],
            new[] { SgStatutoryCodes.Cpf, SgStatutoryCodes.Cdac, SgStatutoryCodes.Ecf, SgStatutoryCodes.Mbmf, SgStatutoryCodes.Sinda, SgStatutoryCodes.CommunityChest, SgStatutoryCodes.Sdl, SgStatutoryCodes.SdlRounding, SgStatutoryCodes.CpfAwTopUp });
        Assert.Equal("CPF Board", SgAgencies.Name(SgAgencies.Cpf));
        Assert.Equal("MUIS", SgAgencies.Name(SgAgencies.Muis));
        Assert.Equal("SINDA", SgAgencies.Name(SgAgencies.Sinda));
        Assert.Equal("Skills and Workforce Development Agency", SgAgencies.Name(SgAgencies.Swda));
        Assert.Equal("ezpay", SgFilingKinds.EzPay);
        Assert.Equal("ir8a", SgFilingKinds.Ir8a);
    }

    private static SgIr8aFigures Ir8a(decimal salary, decimal bonus, decimal employeeCpf, decimal donations, decimal mosqueBuildingFund, decimal lossOfOffice = 0m) => new(
        "EMP-001", "Farah Rahman", SgIdType.Nric, "S7812345A", SgSex.Female, new DateTime(1978, 3, 14), "Managing director",
        "45 Bussorah Street", "199463", "DBS/POSB", null, null,
        salary, bonus, 0m, 0m, 0m, 0m, lossOfOffice, 0m,
        0m, employeeCpf, donations, mosqueBuildingFund, 0m, false);

    [Fact]
    public void Rounded_DropsIncomeCentsAndRoundsDeductionsUp()
    {
        SgIr8aFigures farah = Ir8a(108_000m, 9_000m, 20_400m, 96.50m, 193.50m).Rounded();

        Assert.Equal(108_000m, farah.Salary);
        Assert.Equal(9_000m, farah.Bonus);
        Assert.Equal(20_400m, farah.EmployeeCpf);
        Assert.Equal(97m, farah.Donations);
        Assert.Equal(194m, farah.MosqueBuildingFund);

        Assert.Equal(28_988m, Ir8a(28_988.90m, 2_400m, 5_375m, 64m, 0m).Rounded().Salary);
    }

    [Fact]
    public void TotalPay_LeavesOutCompensationForLossOfOffice()
    {
        Assert.Equal(117_000m, Ir8a(108_000m, 9_000m, 20_400m, 96.50m, 193.50m, lossOfOffice: 30_000m).TotalPay);
    }

    // Compares every stored property, so a member the file leaves out fails here even where a JSON comparison of both sides would agree.
    private static void AssertSame(object? expected, object? actual, string path)
    {
        if (expected is null || actual is null)
        {
            Assert.True(expected is null && actual is null, $"{path}: expected {expected ?? "null"}, got {actual ?? "null"}.");
            return;
        }

        Type type = expected.GetType();
        if (type.IsPrimitive || type.IsEnum || expected is string or decimal or DateTime)
        {
            Assert.True(expected.Equals(actual), $"{path}: expected {expected}, got {actual}.");
            return;
        }

        if (expected is IList expectedList)
        {
            var actualList = (IList)actual;
            Assert.True(expectedList.Count == actualList.Count, $"{path}: expected {expectedList.Count} entries, got {actualList.Count}.");
            for (int i = 0; i < expectedList.Count; i++)
            {
                AssertSame(expectedList[i], actualList[i], $"{path}[{i}]");
            }

            return;
        }

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.GetCustomAttribute<JsonIgnoreAttribute>()?.Condition != JsonIgnoreCondition.Always))
        {
            AssertSame(property.GetValue(expected), property.GetValue(actual), $"{path}.{property.Name}");
        }
    }
}
