using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;

namespace ArgoBooks.SgScreens;

/// <summary>Kampong Glam Bakehouse from design section 3: its setup, its seven employees with January to September typed in, and October to December run in the app.</summary>
internal static class SampleSgPayroll
{
    public const string CompanyName = "Kampong Glam Bakehouse Pte. Ltd.";

    public const string FarahId = "EMP-001";
    public const string TanId = "EMP-002";
    public const string NurulId = "EMP-003";
    public const string ArjunId = "EMP-004";
    public const string ChenId = "EMP-005";
    public const string DanielId = "EMP-006";
    public const string RizalId = "EMP-007";

    /// <summary>The day the pages and the pay run are shown on, Thursday 31 December 2026, after the December run.</summary>
    public static readonly DateTime LastDayOf2026 = new(2026, 12, 31);

    /// <summary>The day the year end and the leaving window are shown on, Friday 8 January 2027.</summary>
    public static readonly DateTime January8 = new(2027, 1, 8);

    private static readonly DateTime October = new(2026, 10, 1);
    private static readonly DateTime November = new(2026, 11, 1);
    private static readonly DateTime December = new(2026, 12, 1);

    private static SgPayrollRateService Rates => SgPayrollRateService.Shared;

    /// <summary>Fills the open company with the bakery's payroll for one screen, and puts the company's own back when the screen is done.</summary>
    /// <param name="runs">The months run in the app: 0 for none, 2 for October and November, 3 for October to December.</param>
    public static void Use(ScreenContext context, int runs = 3, bool rizalLeaving = false, PlanTier plan = PlanTier.PremiumPayroll)
    {
        var data = App.CompanyManager!.CompanyData!;
        var company = data.Settings.Company;
        var employees = data.Employees.ToList();
        var payRuns = data.PayRuns.ToList();
        var expenses = data.Expenses.ToList();
        var setup = company.SgPayroll;
        var filings = data.SgPayrollFilings;
        var sidebar = context.Shell.SidebarViewModel;
        var oldPlan = sidebar.Plan;
        context.OnDone(() =>
        {
            data.Employees.Clear();
            data.Employees.AddRange(employees);
            data.PayRuns.Clear();
            data.PayRuns.AddRange(payRuns);
            data.Expenses.Clear();
            data.Expenses.AddRange(expenses);
            company.SgPayroll = setup;
            data.SgPayrollFilings = filings;
            sidebar.Plan = oldPlan;
            context.Shell.RefreshPayrollAccess(data.Settings);
        });

        sidebar.Plan = plan;
        context.Shell.RefreshPayrollAccess(data.Settings);
        Fill(data, runs);
        if (rizalLeaving)
            SetRizalLeaving(data.Employees.Single(e => e.Id == RizalId));
    }

    /// <summary>A copy of the open company with the bakery's three runs, so documents drawn from it leave the open one alone.</summary>
    public static CompanyData Company()
    {
        var open = App.CompanyManager!.CompanyData!.Settings.Company;
        var data = new CompanyData();
        var company = data.Settings.Company;
        (company.Name, company.Address, company.City, company.PostalCode, company.Country, company.Phone, company.Email) =
            (open.Name, open.Address, open.City, open.PostalCode, open.Country, open.Phone, open.Email);
        data.Settings.Localization.Currency = "SGD";
        Fill(data, 3);
        return data;
    }

    /// <summary>The app's own Pay Runs page on the bakery's runs, with its cards counted on 31 December 2026.</summary>
    public static async Task ShowPayRunsAsync(ScreenContext context, int runs = 3, bool rizalLeaving = false, PlanTier plan = PlanTier.PremiumPayroll)
    {
        Use(context, runs, rizalLeaving, plan);
        context.ShowAppPage("PayRuns");
        await context.WaitAsync(300);
        if (context.All<SgPayRunsPage>().FirstOrDefault()?.DataContext is not PayRunsPageViewModel page)
            throw new InvalidOperationException("The app did not show the Singapore Pay Runs page.");
        page.SgAsOf = LastDayOf2026;
        context.OnDone(() => page.SgAsOf = null);
        page.Load();
        await context.WaitAsync(200);
    }

    /// <summary>The app's own Employees page on the bakery's staff.</summary>
    public static async Task ShowEmployeesAsync(ScreenContext context, bool rizalLeaving = false)
    {
        Use(context, 3, rizalLeaving);
        context.ShowAppPage("Employees");
        await context.WaitAsync(300);
        if (!context.All<SgEmployeesPage>().Any())
            throw new InvalidOperationException("The app did not show the Singapore Employees page.");
    }

    public static Employee Employee(string id) => App.CompanyManager!.CompanyData!.Employees.Single(e => e.Id == id);

    private static void Fill(CompanyData data, int runs)
    {
        data.Settings.Company.SgPayroll = Setup();
        data.Employees.Clear();
        data.Employees.AddRange(Staff());
        data.PayRuns.Clear();
        data.SgPayrollFilings = null;
        if (runs == 0)
            return;

        var service = new SgPayrollService(rates: Rates);
        Approve(service, data, October, new DateTime(2026, 10, 30));
        PayCpfAndMuis(data, October, new DateTime(2026, 11, 13));
        Approve(service, data, November, new DateTime(2026, 11, 30));
        PayCpfAndMuis(data, November, new DateTime(2026, 12, 14));
        data.SgPayrollFilings!.Returns.Add(new PayrollFiledReturn { Kind = SgFilingKinds.EzPay, Key = "2026-10|01", FiledOn = new DateTime(2026, 11, 13) });
        data.SgPayrollFilings.Returns.Add(new PayrollFiledReturn { Kind = SgFilingKinds.EzPay, Key = "2026-11|01", FiledOn = new DateTime(2026, 12, 14) });
        if (runs >= 3)
            Approve(service, data, December, LastDayOf2026, EnterDecember);
    }

    private static void Approve(SgPayrollService service, CompanyData data, DateTime wageMonth, DateTime payDate, Action<PayRunLine>? enter = null)
    {
        var run = service.CreateDraft(data, wageMonth, payDate) ?? throw new InvalidOperationException($"No Singapore edition for {wageMonth:MMMM yyyy}.");
        foreach (var line in run.Lines)
        {
            // Daniel's hours are typed for each run, as the owner does.
            if (line.EmployeeId == DanielId)
                line.Sg!.Hours = 96m;
            enter?.Invoke(line);
        }

        service.Recalculate(data, run);
        data.PayRuns.Add(run);
        service.ApproveAndRecord(data, run);
    }

    private static void PayCpfAndMuis(CompanyData data, DateTime wageMonth, DateTime paidOn)
    {
        SgRemittances.Record(data, SgAgencies.Cpf, wageMonth, paidOn, null, 0m);
        SgRemittances.Record(data, SgAgencies.Muis, wageMonth, paidOn, null, 0m);
    }

    /// <summary>December's entries from design 3.3: the AWS of one month's basic, Arjun's 10 and Rizal's 20 overtime hours, and Rizal's rest day worked at the bakery's request.</summary>
    private static void EnterDecember(PayRunLine line)
    {
        var sg = line.Sg ??= new SgPayLine();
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
        rizal.Sg!.Leaving = new Core.Models.Payroll.Sg.SgLeaving
        {
            NoticeGivenOn = new DateTime(2027, 1, 4),
            LastDay = new DateTime(2027, 2, 26),
            Reason = SgLeavingReason.Resigned,
        };
    }

    private static SgEarning Aws(decimal amount) => new() { ItemId = "aws", Amount = amount };

    private static SgPayrollSetup Setup() => new()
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

    private static List<Employee> Staff() => [Farah(), Tan(), Nurul(), Arjun(), Chen(), Daniel(), Rizal()];

    private static Employee Farah() => Person(FarahId, "Farah Rahman", new DateTime(2019, 11, 1), "12 Kandahar Street, #03-01", "198887", new SgEmployee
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

    private static Employee Tan() => Person(TanId, "Tan Wei Ming", new DateTime(2020, 2, 3), "Blk 52 Upper Cross Street, #11-24", "050052", new SgEmployee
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

    private static Employee Nurul() => Person(NurulId, "Nurul Huda binte Ismail", new DateTime(2021, 6, 1), "Blk 18 Jalan Membina, #07-112", "160018", new SgEmployee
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

    private static Employee Arjun() => Person(ArjunId, "Arjun s/o Ramasamy", new DateTime(2020, 8, 3), "Blk 667 Jalan Damai, #04-308", "410667", new SgEmployee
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

    // July and August are her 1st year as a permanent resident (Table 2, 360 / 200 / 160), and September her 2nd (Table 3, 960 / 600 / 360).
    private static Employee Chen() => Person(ChenId, "Chen Mei Ling", new DateTime(2026, 7, 1), "Blk 123 Toa Payoh Lorong 1, #08-456", "310123", new SgEmployee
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

    private static Employee Daniel()
    {
        var daniel = Person(DanielId, "Daniel Pereira", new DateTime(2024, 3, 1), "Blk 401 Bedok North Avenue 3, #02-15", "460401", new SgEmployee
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

    private static Employee Rizal() => Person(RizalId, "Rizal bin Hamzah", new DateTime(2025, 3, 3), "Blk 9 Woodlands Avenue 9, #10-21", "738964", new SgEmployee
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

    private static SgSalary Salary(DateTime from, params (string ItemId, decimal Amount)[] items) => new()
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
