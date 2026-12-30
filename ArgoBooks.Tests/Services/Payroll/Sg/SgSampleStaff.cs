using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Tests.Services.Payroll.Us.Rates;

namespace ArgoBooks.Tests.Services.Payroll.Sg;

/// <summary>Kampong Glam Bakehouse's seven employees and payroll setup from design section 3.1, with the months of 2026 paid before Argo Books from 3.4.</summary>
internal static class SgSampleStaff
{
    public const string FarahId = "EMP-001";
    public const string TanId = "EMP-002";
    public const string NurulId = "EMP-003";
    public const string ArjunId = "EMP-004";
    public const string ChenId = "EMP-005";
    public const string DanielId = "EMP-006";
    public const string RizalId = "EMP-007";

    public static readonly DateTime October = new(2026, 10, 1);
    public static readonly DateTime November = new(2026, 11, 1);
    public static readonly DateTime December = new(2026, 12, 1);

    /// <summary>The last working day of each month on the bakery's 5-day week, its pay day.</summary>
    public static readonly DateTime OctoberPayDate = new(2026, 10, 30);
    public static readonly DateTime NovemberPayDate = new(2026, 11, 30);
    public static readonly DateTime DecemberPayDate = new(2026, 12, 31);

    // An empty cache folder, so only the editions built into the app are read.
    private static readonly Lazy<SgPayrollRateService> BuiltIn = new(() =>
        new SgPayrollRateService(new UsCachePlatformService(Path.Combine(Path.GetTempPath(), "argo-sg-built-in-" + Guid.NewGuid().ToString("N")))));

    /// <summary>The edition built into the app for the year, SG-2026 or SG-2027.</summary>
    public static SgPayrollRateTable Rates(int year) =>
        BuiltIn.Value.GetEmbedded($"SG-{year}") ?? throw new InvalidOperationException($"No built-in SG-{year} edition.");

    public static SgPayrollSetup Setup() => new()
    {
        Uen = "201912345K",
        CpfSubmissionNumber = "201912345KPTE01",
        WorkWeek = SgWorkWeek.FiveDays,
        RestDay = DayOfWeek.Sunday,
        PayDay = SgPayDay.LastWorkingDay,
        CommunityChest = false,
        AisRegistered = true,
        DeclarantName = "Farah Rahman",
        DeclarantDesignation = "Managing director",
        DeclarantPhone = "6291 4455",
        DeclarantEmail = "farah@kgbakehouse.sg",
        PayItems = SgPayItem.Defaults(),
    };

    /// <summary>The bakery as a company, with its setup and staff and no pay runs yet.</summary>
    public static CompanyData Company()
    {
        var data = new CompanyData();
        data.Settings.Company.Name = "Kampong Glam Bakehouse Pte. Ltd.";
        data.Settings.Company.Address = "45 Bussorah Street";
        data.Settings.Company.City = "Singapore";
        data.Settings.Company.PostalCode = "199463";
        data.Settings.Company.Country = "Singapore";
        data.Settings.Company.Phone = "6291 4455";
        data.Settings.Localization.Currency = "SGD";
        data.Settings.Company.SgPayroll = Setup();
        data.Employees.AddRange(Staff());
        return data;
    }

    public static List<Employee> Staff() =>
    [
        Farah(),
        Tan(),
        Nurul(),
        Arjun(),
        Chen(),
        Daniel(),
        Rizal(),
    ];

    /// <summary>A line for a normal month: the whole month worked and Daniel's 96 hours.</summary>
    public static PayRunLine Line(Employee employee) => new()
    {
        EmployeeId = employee.Id,
        EmployeeName = employee.Name,
        PayPeriodsPerYear = 12,
        Sg = new SgPayLine { Hours = employee.Id == DanielId ? 96m : 0m },
    };

    /// <summary>December's entries from design 3.3: the AWS of one month's basic, Arjun's 10 and Rizal's 20 overtime hours, and Rizal's rest day worked at the bakery's request.</summary>
    public static void EnterDecember(PayRunLine line)
    {
        SgPayLine sg = line.Sg ??= new SgPayLine();
        switch (line.EmployeeId)
        {
            case FarahId:
                sg.OneOffs.Add(Aws(9_000m));
                break;
            case TanId:
                sg.OneOffs.Add(Aws(5_200m));
                break;
            case NurulId:
                sg.OneOffs.Add(Aws(3_200m));
                break;
            case ArjunId:
                sg.OneOffs.Add(Aws(2_400m));
                sg.OvertimeHours = 10m;
                break;
            case RizalId:
                sg.OvertimeHours = 20m;
                sg.RestDays.EmployerFull = 1m;
                break;
        }
    }

    /// <summary>Rizal's leaving from design 3.7: notice on Monday 4 January 2027, last day Friday 26 February 2027, resigned and working his notice.</summary>
    public static void SetRizalLeaving(Employee rizal)
    {
        rizal.EndDate = new DateTime(2027, 2, 26);
        rizal.Sg!.Leaving = new SgLeaving
        {
            NoticeGivenOn = new DateTime(2027, 1, 4),
            LastDay = new DateTime(2027, 2, 26),
            Reason = SgLeavingReason.Resigned,
        };
    }

    public static SgEarning Aws(decimal amount) => new() { ItemId = "aws", Amount = amount };

    public static Employee Farah() => Person(FarahId, "Farah Rahman", new DateTime(2019, 11, 1), "12 Kandahar Street, #03-01", "198887", new SgEmployee
    {
        IdNumber = "S7812345A",
        Citizenship = SgCitizenship.Citizen,
        DateOfBirth = new DateTime(1978, 3, 14),
        Sex = SgSex.Female,
        Race = SgRace.Malay,
        Muslim = true,
        JobTitle = "Managing director",
        ManagerOrExecutive = true,
        Email = "farah@kgbakehouse.sg",
        BankName = "DBS/POSB",
        BankAccountNumber = "0271234567",
        Salaries = [Salary(new DateTime(2019, 11, 1), ("basic", 9_000m))],
        EarlierMonths = Months(1, 9_000m, 1_600m, 1_360m, 24.00m, 8.00m),
        EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 81_000m }],
    });

    public static Employee Tan() => Person(TanId, "Tan Wei Ming", new DateTime(2020, 2, 3), "Blk 52 Upper Cross Street, #11-24", "050052", new SgEmployee
    {
        IdNumber = "S8023456B",
        Citizenship = SgCitizenship.Citizen,
        DateOfBirth = new DateTime(1980, 6, 2),
        Sex = SgSex.Male,
        Race = SgRace.Chinese,
        JobTitle = "Head baker",
        Email = "weiming.tan@example.sg",
        BankName = "DBS/POSB",
        BankAccountNumber = "0281234568",
        Salaries = [Salary(new DateTime(2020, 2, 3), ("basic", 5_200m))],
        EarlierMonths = Months(1, 5_200m, 1_040m, 884m, 2.00m),
        EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 46_800m }],
    });

    public static Employee Nurul() => Person(NurulId, "Nurul Huda binte Ismail", new DateTime(2021, 6, 1), "Blk 18 Jalan Membina, #07-112", "160018", new SgEmployee
    {
        IdNumber = "S8834567C",
        Citizenship = SgCitizenship.Citizen,
        DateOfBirth = new DateTime(1988, 9, 21),
        Sex = SgSex.Female,
        Race = SgRace.Malay,
        Muslim = true,
        JobTitle = "Baker",
        Workman = true,
        Email = "nurul.huda@example.sg",
        BankName = "OCBC",
        BankAccountNumber = "501234564501",
        Salaries = [Salary(new DateTime(2021, 6, 1), ("basic", 3_200m), ("transport", 150m))],
        EarlierMonths = Months(1, 3_350m, 670m, 570m, 15.00m, 4.00m),
        EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 28_800m, Allowances = 1_350m }],
    });

    public static Employee Arjun() => Person(ArjunId, "Arjun s/o Ramasamy", new DateTime(2020, 8, 3), "Blk 667 Jalan Damai, #04-308", "410667", new SgEmployee
    {
        IdNumber = "S6612345F",
        Citizenship = SgCitizenship.Citizen,
        DateOfBirth = new DateTime(1966, 11, 20),
        Sex = SgSex.Male,
        Race = SgRace.Indian,
        JobTitle = "Delivery driver",
        Workman = true,
        Email = "arjun.r@example.sg",
        BankName = "DBS/POSB",
        BankAccountNumber = "0291234569",
        Salaries = [Salary(new DateTime(2020, 8, 3), ("basic", 2_400m))],
        EarlierMonths = Months(1, 2_400m, 432m, 384m, 5.00m),
        EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 21_600m }],
    });

    /// <summary>Chen's July and August 2026 are her 1st year as a permanent resident, so Table 2 (360 / 200 / 160); September is her 2nd year, Table 3 (960 / 600 / 360).</summary>
    public static Employee Chen() => Person(ChenId, "Chen Mei Ling", new DateTime(2026, 7, 1), "Blk 123 Toa Payoh Lorong 1, #08-456", "310123", new SgEmployee
    {
        IdNumber = "T0512345Z",
        Citizenship = SgCitizenship.PermanentResident,
        PrSince = new DateTime(2025, 8, 10),
        PrRates = SgPrRates.Graduated,
        DateOfBirth = new DateTime(1990, 3, 3),
        Sex = SgSex.Female,
        Race = SgRace.Chinese,
        JobTitle = "Pastry chef",
        Workman = true,
        Email = "meiling.chen@example.sg",
        Mobile = "+65 9123 4567",
        UnusedLeaveDays = 7m,
        BankName = "OCBC",
        BankAccountNumber = "601234567001",
        Salaries = [Salary(new DateTime(2026, 7, 1), ("basic", 4_000m))],
        EarlierMonths =
        [
            Month(7, 4_000m, 200m, 160m, 1.50m),
            Month(8, 4_000m, 200m, 160m, 1.50m),
            Month(9, 4_000m, 600m, 360m, 1.50m),
        ],
        EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 12_000m }],
    });

    /// <summary>Daniel is paid by the hour: 12.50 an hour, 22 usual hours a week, 96 hours a month in the sample.</summary>
    public static Employee Daniel()
    {
        Employee daniel = Person(DanielId, "Daniel Pereira", new DateTime(2024, 3, 1), "Blk 401 Bedok North Avenue 3, #02-15", "460401", new SgEmployee
        {
            IdNumber = "T0412345F",
            Citizenship = SgCitizenship.Citizen,
            DateOfBirth = new DateTime(2004, 2, 9),
            Sex = SgSex.Male,
            Race = SgRace.Eurasian,
            JobTitle = "Counter staff",
            Email = "daniel.pereira@example.sg",
            BankName = "DBS/POSB",
            BankAccountNumber = "0301234560",
            EarlierMonths = Months(1, 1_200m, 240m, 204m, 4.00m),
            EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 10_800m }],
        });
        daniel.PayType = PayType.Hourly;
        daniel.PayRate = 12.50m;
        daniel.StandardHoursPerWeek = 22m;
        return daniel;
    }

    /// <summary>Rizal is a Malaysian on a Work Permit with no CPF, on a 6-day week, whose MBMF goes to MUIS because he has no NRIC.</summary>
    public static Employee Rizal() => Person(RizalId, "Rizal bin Hamzah", new DateTime(2025, 3, 3), "Blk 9 Woodlands Avenue 9, #10-21", "738964", new SgEmployee
    {
        IdNumber = "G5123456T",
        IdType = SgIdType.Fin,
        Citizenship = SgCitizenship.Foreigner,
        Pass = SgPass.WorkPermit,
        DateOfBirth = new DateTime(1995, 5, 5),
        Sex = SgSex.Male,
        Race = SgRace.Malay,
        Muslim = true,
        JobTitle = "Bakery assistant",
        Workman = true,
        WorkWeek = SgWorkWeek.SixDays,
        UnusedLeaveDays = 3m,
        BankName = "DBS/POSB",
        BankAccountNumber = "0311234561",
        Salaries = [Salary(new DateTime(2025, 3, 3), ("basic", 1_800m))],
        EarlierMonths = Months(1, 1_800m, 0m, 0m, 4.50m, 1.50m),
        EarlierIr8a = [new SgEarlierIr8a { Year = 2026, Salary = 16_200m }],
    });

    public static SgSalary Salary(DateTime from, params (string ItemId, decimal Amount)[] items) => new()
    {
        From = from,
        Items = [.. items.Select(i => new SgSalaryItem { ItemId = i.ItemId, MonthlyAmount = i.Amount })],
    };

    // Each typed month equals the employee's normal month in design 3.2, from the first month given to September.
    private static List<SgEarlierMonth> Months(int first, decimal ow, decimal cpfEmployee, decimal cpfEmployer, decimal fund, decimal mendaki = 0m) =>
        [.. Enumerable.Range(first, 10 - first).Select(m => Month(m, ow, cpfEmployee, cpfEmployer, fund, mendaki))];

    private static SgEarlierMonth Month(int month, decimal ow, decimal cpfEmployee, decimal cpfEmployer, decimal fund, decimal mendaki = 0m) => new()
    {
        Month = new DateTime(2026, month, 1),
        Ow = ow,
        CpfEmployee = cpfEmployee,
        CpfEmployer = cpfEmployer,
        FundAmount = fund,
        MbmfMendaki = mendaki,
    };

    private static Employee Person(string id, string name, DateTime started, string street, string postalCode, SgEmployee sg) => new()
    {
        Id = id,
        Name = name,
        StartDate = started,
        Address = new Address { Street = street, ZipCode = postalCode, City = "Singapore", Country = "Singapore" },
        PayType = PayType.Salary,
        PayFrequency = PayFrequency.Monthly,
        Sg = sg,
    };
}
