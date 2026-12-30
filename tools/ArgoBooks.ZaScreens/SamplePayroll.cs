using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;

namespace ArgoBooks.ZaScreens;

/// <summary>
/// Fynbos Bakery's 2026/27 tax year from design section 3, built through the real payroll service as the tests'
/// ZaSampleStaff and ZaSampleYear build it, with the March to November UIF declarations marked sent as design Z10 shows.
/// </summary>
internal static class SamplePayroll
{
    public const string CompanyName = "Fynbos Bakery (Pty) Ltd";

    /// <summary>The day most screens are shown on, Monday 4 January 2027, with December's EMP201 still to file.</summary>
    public static readonly DateTime Today = new(2027, 1, 4);

    /// <summary>The day December's monthly run is opened on, after that day's weekly run, as design 3.1 counts Lerato's ETI from four weekly pays.</summary>
    public static readonly DateTime DecemberRunDay = new(2026, 12, 24);

    /// <summary>Payroll in Argo Books starts with the 2026/27 tax year, which is also the day the leave balances are given for.</summary>
    public static readonly DateTime PayrollStart = new(2026, 3, 1);

    public static readonly Func<DateTime, ZaPayrollRateTable?> EditionFor = ZaPayrollRateService.Shared.GetForDate;

    /// <summary>The monthly pay dates of design section 3: the 25th, or the working day before.</summary>
    public static readonly DateTime[] MonthlyPayDates =
    [
        new(2026, 3, 25), new(2026, 4, 24), new(2026, 5, 25), new(2026, 6, 25), new(2026, 7, 24),
        new(2026, 8, 25), new(2026, 9, 25), new(2026, 10, 23), new(2026, 11, 25), new(2026, 12, 24),
    ];

    /// <summary>Lerato's first weekly pay day; her last in the sample is the New Year week's, paid on 31 December.</summary>
    public static readonly DateTime FirstWeeklyPayDay = new(2026, 7, 3);

    public static readonly DateTime LastWeeklyNominalPayDay = new(2027, 1, 1);

    public static readonly DateTime InterimSubmitted = new(2026, 10, 20);

    public static readonly DateTime AyeshasLastDay = new(2027, 1, 29);

    public const string ResignedStatus = "06";

    public const decimal AyeshasUnusedLeave = 6.5m;

    private static ZaPayrollService Service => ZaPayrollService.Shared;

    /// <summary>Fills the open company with the bakery's payroll up to a day for one screen, and puts the company's own back when the screen is done.</summary>
    /// <param name="beforeMonthlyRun">Stops before the monthly run on the last day, so the window can run it.</param>
    public static void Use(ScreenContext context, DateTime through, PlanTier plan = PlanTier.PremiumPayroll, bool beforeMonthlyRun = false)
    {
        var data = App.CompanyManager!.CompanyData!;
        var company = data.Settings.Company;
        var employees = data.Employees.ToList();
        var payRuns = data.PayRuns.ToList();
        var expenses = data.Expenses.ToList();
        var trips = data.Trips.ToList();
        var setup = company.ZaPayroll;
        var filings = data.ZaPayrollFilings;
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
            data.Trips.Clear();
            data.Trips.AddRange(trips);
            company.ZaPayroll = setup;
            data.ZaPayrollFilings = filings;
            sidebar.Plan = oldPlan;
            context.Shell.RefreshPayrollAccess(data.Settings);
        });

        sidebar.Plan = plan;
        context.Shell.RefreshPayrollAccess(data.Settings);
        // The sample company's own trips name the same employee ids, and a pay run pays back an employee's trips.
        data.Trips.Clear();
        Build(data, through, beforeMonthlyRun);
    }

    /// <summary>A company of its own with the bakery's payroll up to a day, so documents drawn from it leave the open one alone.</summary>
    public static CompanyData Company(DateTime through)
    {
        var data = new CompanyData();
        var company = data.Settings.Company;
        company.Name = CompanyName;
        company.Address = "14 Kloof Street, Gardens";
        company.City = "Cape Town";
        company.ProvinceState = "Western Cape";
        company.PostalCode = "8001";
        company.Country = "South Africa";
        company.Phone = "0214620188";
        company.Email = "accounts@fynbosbakery.co.za";
        data.Settings.Localization.Currency = "ZAR";
        data.Settings.Localization.DateFormat = "YYYY-MM-DD";
        Build(data, through);
        return data;
    }

    /// <summary>The app's own Pay Runs page on the bakery's runs, with its cards counted on the day.</summary>
    public static async Task ShowPayRunsAsync(ScreenContext context, DateTime through, DateTime? asOf = null, PlanTier plan = PlanTier.PremiumPayroll, bool beforeMonthlyRun = false)
    {
        Use(context, through, plan, beforeMonthlyRun);
        context.ShowAppPage("PayRuns");
        await context.WaitAsync(300);
        if (context.All<ZaPayRunsPage>().FirstOrDefault()?.DataContext is not PayRunsPageViewModel page)
            throw new InvalidOperationException("The app did not show the South African Pay Runs page.");
        page.ZaAsOf = asOf ?? through;
        context.OnDone(() => page.ZaAsOf = null);
        page.Load();
        await context.WaitAsync(200);
    }

    /// <summary>The app's own Employees page on the bakery's staff.</summary>
    public static async Task ShowEmployeesAsync(ScreenContext context, DateTime through)
    {
        Use(context, through);
        context.ShowAppPage("Employees");
        await context.WaitAsync(300);
        if (!context.All<ZaEmployeesPage>().Any())
            throw new InvalidOperationException("The app did not show the South African Employees page.");
    }

    public static Employee Find(CompanyData data, string firstNames) => data.Employees.Single(e => e.Za!.FirstNames == firstNames);

    /// <summary>The bakery's staff in the open company, by first names.</summary>
    public static Employee Find(string firstNames) => Find(App.CompanyManager!.CompanyData!, firstNames);

    /// <summary>The PRN eFiling gives the month's EMP201, as design 3.3 prints November's.</summary>
    public static string Prn(DateTime month) => "7230767891L" + month.ToString("yyMM", CultureInfo.InvariantCulture) + "0043";

    /// <summary>The day each month's SARS and fund payments are made: the 4th of the next month, or the working day before.</summary>
    public static DateTime PaymentDay(DateTime month)
    {
        DateTime fourth = new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(3);
        return ZaPayDays.Move(fourth, EditionFor(fourth)!.HolidayDates, toDayAfter: false);
    }

    /// <summary>The bakery with everything that happened on or before the day, in the order it happened: on a day with both, the weekly run is approved before the monthly one.</summary>
    private static void Build(CompanyData data, DateTime through, bool beforeMonthlyRun = false)
    {
        data.Settings.Company.ZaPayroll = Setup();
        data.Employees.Clear();
        data.Employees.AddRange(Staff());
        data.PayRuns.Clear();
        data.ZaPayrollFilings = null;

        var events = new List<(DateTime Day, int Order, Action Act)>();
        foreach (DateTime payDate in MonthlyPayDates)
        {
            DateTime month = new(payDate.Year, payDate.Month, 1);
            events.Add((payDate, 2, () => MonthlyRun(data, month, payDate)));
            if (month.Month != 12)
                events.Add((PaymentDay(month), 0, () => PayAndSubmit(data, month)));
        }

        for (DateTime nominal = FirstWeeklyPayDay; nominal <= LastWeeklyNominalPayDay; nominal = nominal.AddDays(7))
        {
            DateTime friday = nominal;
            DateTime payDate = ZaPayDays.Move(friday, EditionFor(friday)!.HolidayDates, toDayAfter: false);
            events.Add((payDate, 1, () => WeeklyRun(data, friday, payDate)));
        }

        events.Add((InterimSubmitted, 0, () => SubmitInterim(data)));
        events.Add((AyeshasLastDay, 3, () => AyeshaLeaves(data)));

        int lastOrder = beforeMonthlyRun ? 1 : int.MaxValue;
        foreach (var (_, _, act) in events.Where(e => e.Day < through.Date || (e.Day == through.Date && e.Order <= lastOrder)).OrderBy(e => e.Day).ThenBy(e => e.Order))
            act();
    }

    private static void MonthlyRun(CompanyData data, DateTime month, DateTime payDate)
    {
        PayRun run = Service.CreateDraft(data, PayFrequency.Monthly, month, month.AddMonths(1).AddDays(-1), payDate);
        ZaPayEntries Entries(string firstNames) => run.Lines.Single(l => l.EmployeeId == Find(data, firstNames).Id).Za!.Entries;

        if (month.Month == 7)
        {
            Entries("Ayesha").LeaveDays = 6m;
        }
        else if (month.Month == 12)
        {
            ZaPayEntries ayesha = Entries("Ayesha");
            ayesha.LeaveDays = 2m;
            ayesha.OneOffs.Add(new ZaOneOff { Kind = ZaOneOffKind.Bonus, Amount = 22_000m });
            Entries("Thabo").OvertimeHours = 6m;
        }

        Service.Recalculate(data, run);
        Service.ApproveAndRecord(data, run);
    }

    private static void WeeklyRun(CompanyData data, DateTime nominal, DateTime payDate)
    {
        PayRun run = Service.CreateDraft(data, PayFrequency.Weekly, nominal.AddDays(-6), nominal, payDate);
        if (nominal == new DateTime(2026, 12, 18))
        {
            run.Lines.Single().Za!.Entries.SundayHours = 5m;
            Service.Recalculate(data, run);
        }

        Service.ApproveAndRecord(data, run);
    }

    /// <summary>The month's EMP201 marked submitted with its PRN, its UIF declaration marked sent, and what the month owes SARS and each fund paid, all on the payment day.</summary>
    private static void PayAndSubmit(CompanyData data, DateTime month)
    {
        DateTime paidOn = PaymentDay(month);
        ZaEmp201.MarkSubmitted(data, ZaEmp201.For(data, month, EditionFor), Prn(month), paidOn);
        MarkUifSent(data, month, paidOn);
        foreach (ZaAgencyOwed owed in ZaRemittances.Owed(data, paidOn, EditionFor).Where(o => !o.IsPaid && o.Month == month).ToList())
        {
            string? reference = owed.AgencyId == ZaStatutoryCodes.SarsAgency ? Prn(month) : null;
            ZaRemittances.Record(data, owed, new ZaPaymentDetails(paidOn, reference, 0m));
        }
    }

    /// <summary>Numbers the files from March's 001, as the window does when every month is sent in turn.</summary>
    private static void MarkUifSent(CompanyData data, DateTime month, DateTime sentOn)
    {
        ZaPayrollFilingRecords records = data.ZaPayrollFilings ??= new ZaPayrollFilingRecords();
        int number = (month.Year - PayrollStart.Year) * 12 + month.Month - PayrollStart.Month + 1;
        string name = ZaUifDeclarationFile.Write(data, month, number, test: false).FileName;
        records.Returns.Add(new PayrollFiledReturn { Kind = ZaReturnKinds.Uif, Key = ZaEmp201.Key(month), FiledOn = sentOn, Reference = name });
        records.NextUifFile = Math.Max(records.NextUifFile, number + 1);
    }

    private static void SubmitInterim(CompanyData data)
    {
        ZaPayrollRateTable edition = EditionFor(new DateTime(2026, 8, 31))!;
        ZaCertificates.Issue(data, ZaCertificates.Build(data, 2027, ZaCertificates.InterimPeriod, edition), InterimSubmitted);
        data.ZaPayrollFilings!.Returns.Add(new PayrollFiledReturn { Kind = ZaReturnKinds.Emp501Interim, Key = "2027", FiledOn = InterimSubmitted });
    }

    private static void AyeshaLeaves(CompanyData data)
    {
        Employee ayesha = Find(data, "Ayesha");
        ZaFinalPayDraft draft = ZaFinalPay.Draft(data, ayesha, AyeshasLastDay, ResignedStatus, AyeshasLastDay, null, false, AyeshasUnusedLeave);
        ZaFinalPay.Approve(data, draft.Run, ayesha, ResignedStatus, AyeshasLastDay);
    }

    private static List<Employee> Staff()
    {
        Employee naledi = Person("001", "Naledi", "Mokoena", "8206140231080", new DateTime(1982, 6, 14), "0123456782", "Director",
            new DateTime(2019, 2, 1), PayType.Salary, PayFrequency.Monthly, 65_000m * 12, 45m, Home("7", "Upper Orange Street", "Oranjezicht", "8001"),
            new Bank(ZaBankAccountType.Current, "Standard Bank", "051001", "10045678901", "N Mokoena"),
            "naledi@fynbosbakery.co.za", "0825550101");
        naledi.Za!.Director = true;
        naledi.Za.Allowances.Add(new ZaFixedAllowance { Kind = ZaAllowanceKind.Travel, Name = "Travel allowance", MonthlyAmount = 6_000m });
        naledi.Za.Funds.Add(new ZaFundMembership { FundId = "pension", Basis = ZaFundBasis.PercentOfSalary, Employee = 7.5m, Employer = 7.5m });
        naledi.Za.MedicalAid = new ZaMedicalAid { FundId = "medical", Members = 3, MonthlyContribution = 6_900m, EmployerMonthly = 3_450m };

        Employee pieter = Person("002", "Pieter", "van der Merwe", "6003145107080", new DateTime(1960, 3, 14), "0305678120", "Head baker",
            new DateTime(2015, 6, 1), PayType.Salary, PayFrequency.Monthly, 28_000m * 12, 45m, Home("31", "Kloofnek Road", "Tamboerskloof", "8001"),
            new Bank(ZaBankAccountType.Current, "Absa", "632005", "4078123456", "P van der Merwe"),
            "pieter.vdm@example.co.za", "0825550112");
        pieter.Za!.PayChanges.Add(new ZaPayChange { From = new DateTime(2025, 3, 1), Rate = 26_500m * 12 });
        pieter.Za.PayChanges.Add(new ZaPayChange { From = PayrollStart, Rate = 28_000m * 12 });
        pieter.Za.Funds.Add(new ZaFundMembership { FundId = "provident", Basis = ZaFundBasis.PercentOfSalary, Employee = 5m, Employer = 5m });
        pieter.Za.MedicalAid = new ZaMedicalAid { FundId = "medical", Members = 2, MonthlyContribution = 3_100m };
        pieter.Za.Loans.Add(new ZaStaffLoan { Id = "LOAN-001", Name = "Staff loan", LentOn = PayrollStart, Amount = 27_000m, RepaymentPerPay = 1_000m });

        Employee ayesha = Person("003", "Ayesha", "Patel", "9509020449089", new DateTime(1995, 9, 2), "1044567897", "Café manager",
            new DateTime(2023, 5, 2), PayType.Salary, PayFrequency.Monthly, 22_000m * 12, 45m, Home("22", "Rose Street", "Bo-Kaap", "8001"),
            new Bank(ZaBankAccountType.Current, "FNB", "250655", "62012345678", "A Patel"),
            "ayesha.p@example.co.za", "0825550134");
        ayesha.Za!.Allowances.Add(new ZaFixedAllowance { Kind = ZaAllowanceKind.CellPhone, Name = "Cell phone allowance", MonthlyAmount = 500m });
        ayesha.Za.LeaveDaysAtStart = 0.75m;

        Employee sipho = Person("004", "Sipho", "Dlamini", "0204205822081", new DateTime(2002, 4, 20), "2013987652", "Baker's assistant",
            PayrollStart, PayType.Salary, PayFrequency.Monthly, 5_400m * 12, 40m, Home("45", "Mew Way", "Khayelitsha", "7784"),
            new Bank(ZaBankAccountType.Savings, "Capitec", "470010", "1452367890", "S Dlamini"),
            "sipho.d@example.co.za", "0835550145");

        Employee thabo = Person("005", "Thabo", "Nkosi", "9911055390081", new DateTime(1999, 11, 5), "3120045673", "Delivery driver",
            new DateTime(2025, 8, 1), PayType.Salary, PayFrequency.Monthly, 7_200m * 12, 45m, Home("12", "Klipfontein Road", "Athlone", "7764"),
            new Bank(ZaBankAccountType.Current, "Nedbank", "198765", "1187654321", "T Nkosi"),
            "thabo.n@example.co.za", "0845550156");
        thabo.Za!.Eti.MonthsBeforeArgo = 7;
        thabo.Za.LeaveDaysAtStart = 6m;

        ZaAddress leratoHome = Home("9", "Main Road", "Sea Point", "8005") with { Unit = "4", Complex = "Milkwood Court" };
        Employee lerato = Person("006", "Lerato", "Khumalo", "0501220688086", new DateTime(2005, 1, 22), "0228713400", "Barista",
            new DateTime(2026, 6, 29), PayType.Hourly, PayFrequency.Weekly, 32.00m, 40m, leratoHome,
            new Bank(ZaBankAccountType.Savings, "TymeBank", "678910", "51012345678", "L Khumalo"),
            "lerato.k@example.co.za", "0765550167");

        return [naledi, pieter, ayesha, sipho, thabo, lerato];
    }

    private static ZaPayrollSetup Setup() => new()
    {
        PayeReference = "7230767891",
        SdlReference = "L230767891",
        UifReference = "U230767891",
        TradingName = "Fynbos Bakery & Café",
        CompanyRegistration = "2018/123456/07",
        LabourUifReference = "264875/7",
        CoidaNumber = "990001234567",
        Sic7Code = "10710",
        ContactName = "Naledi Mokoena",
        ContactPosition = "Director",
        ContactPhone = "0214620188",
        ContactEmail = "accounts@fynbosbakery.co.za",
        MonthlyPayDay = 25,
        WeeklyPayDay = DayOfWeek.Friday,
        PayDayMoves = ZaPayDayMove.WorkingDayBefore,
        SdlRegistered = true,
        ClaimEti = true,
        Funds =
        [
            new ZaFund { Id = "pension", Name = "Protea Umbrella Pension Fund", Kind = ZaFundKind.Pension, Number = "PUPF-10482", DueDay = 7 },
            new ZaFund { Id = "provident", Name = "Protea Umbrella Provident Fund", Kind = ZaFundKind.Provident, Number = "PUPV-10482", DueDay = 7 },
            new ZaFund { Id = "medical", Name = "Protea Medical Scheme", Kind = ZaFundKind.MedicalAid, Number = "PMS-55031", DueDay = 7 },
        ],
    };

    private sealed record Bank(ZaBankAccountType Type, string Name, string Branch, string Account, string Holder);

    private static ZaAddress Home(string number, string street, string suburb, string postalCode) => new()
    {
        StreetNumber = number,
        Street = street,
        Suburb = suburb,
        City = "Cape Town",
        PostalCode = postalCode,
        Country = "ZA",
    };

    private static Employee Person(
        string number, string firstNames, string surname, string idNumber, DateTime born, string taxNumber, string jobTitle,
        DateTime joined, PayType payType, PayFrequency frequency, decimal payRate, decimal hoursPerWeek, ZaAddress home, Bank bank, string email, string cell) => new()
    {
        Id = "EMP-" + number,
        EmployeeNumber = number,
        Name = firstNames + " " + surname,
        Province = string.Empty,
        PayType = payType,
        PayRate = payRate,
        PayFrequency = frequency,
        StandardHoursPerWeek = hoursPerWeek,
        StartDate = joined,
        Za = new ZaEmployee
        {
            FirstNames = firstNames,
            Surname = surname,
            Initials = firstNames[..1],
            Identity = ZaIdentityKind.SaId,
            IdNumber = idNumber,
            DateOfBirth = born,
            IncomeTaxNumber = taxNumber,
            JobTitle = jobTitle,
            Email = email,
            CellNumber = cell,
            Residential = home,
            BankAccountType = bank.Type,
            BankName = bank.Name,
            BranchCode = bank.Branch,
            BankAccountNumber = bank.Account,
            AccountHolder = bank.Holder,
            HolderRelationship = ZaHolderRelationship.Own,
            LeaveStartDate = PayrollStart,
        },
    };
}
