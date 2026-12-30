using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;

namespace ArgoBooks.IndiaScreens;

/// <summary>The sample shop's employees, payroll setup and April to December pay runs, for screens of the real payroll windows.</summary>
internal static class SamplePayroll
{
    /// <summary>What the window shows about a person beyond section 3, for the two people it is drawn on.</summary>
    private static readonly Dictionary<string, (string FatherOrSpouse, DateTime Born, string Pan, string Email, string Mobile, string Account, string Esi, int Leave)> Details = new()
    {
        ["Priya Kulkarni"] = ("Suresh Kulkarni", new DateTime(1994, 4, 12), "BQKPK7723L", "priya.k@example.in", "+91 98810 22334", "50100023456789", "", 9),
        ["Sneha Joshi"] = ("Ramesh Joshi", new DateTime(2001, 9, 22), "DQRPJ4417K", "sneha.j@example.in", "+91 97650 11872", "50100034567812", "3415678901", 6),
        ["Vikas More"] = ("Shankar More", new DateTime(1996, 3, 8), "AMQPM4410C", "vikas.m@example.in", "+91 98220 45671", "50100012344521", "3412345678", 4),
    };

    private static readonly Dictionary<string, string> ComponentIds = new()
    {
        ["Basic"] = "basic", ["HRA"] = "hra", ["Conveyance"] = "conveyance", ["Special allowance"] = "special",
    };

    /// <summary>Fills the company with the sample payroll for one screen, and puts the company's own back when the screen is done.</summary>
    public static async Task UseAsync(ScreenContext context, bool withDecember = true)
    {
        var data = App.CompanyManager!.CompanyData!;
        var company = data.Settings.Company;
        var employees = data.Employees.ToList();
        var runs = data.PayRuns.ToList();
        var expenses = data.Expenses.ToList();
        var setup = company.IndiaPayroll;
        var plan = context.Shell.SidebarViewModel.Plan;
        context.OnDone(() =>
        {
            data.Employees.Clear();
            data.Employees.AddRange(employees);
            data.PayRuns.Clear();
            data.PayRuns.AddRange(runs);
            data.Expenses.Clear();
            data.Expenses.AddRange(expenses);
            company.IndiaPayroll = setup;
            context.Shell.SidebarViewModel.Plan = plan;
        });

        context.Shell.SidebarViewModel.Plan = PlanTier.PremiumPayroll;
        await FillAsync(data, withDecember);

        context.Shell.IndiaEmployeeModalViewModel.AsOf = IndiaSampleViewModel.Today;
        context.Shell.IndiaPayrollSetupModalViewModel.AsOf = IndiaSampleViewModel.Today;
        context.Shell.IndiaSalaryComponentsModalViewModel.AsOf = IndiaSampleViewModel.Today;
        context.Shell.IndiaPayRunModalViewModel.AsOf = IndiaSampleViewModel.DecemberPayDate.AddDays(-2);
    }

    /// <summary>The December payslip the app prints for one of the sample staff, from a copy of the company so the open one is left alone.</summary>
    public static async Task<IndiaPayslip> DecemberPayslipAsync(string name)
    {
        var data = await CompanyAsync(withIds: false);
        var run = data.PayRuns.Single(r => r.PeriodEnd.Month == 12);
        return IndiaPayslips.For(data, run, run.Lines.Single(l => l.EmployeeName == name));
    }

    /// <summary>The statement the app prints for Amit Shinde's final settlement, from a copy of the company so the open one is left alone.</summary>
    public static async Task<IndiaSettlementStatement> SettlementStatementAsync()
    {
        var data = await CompanyAsync(withIds: false);
        var amit = data.Employees.Single(e => e.Name == "Amit Shinde");
        var draft = new IndiaFinalSettlement().Draft(data, amit, new IndiaSettlementRequest
        {
            LastWorkingDay = amit.EndDate!.Value,
            Reason = IndiaLeavingReason.Resigned,
            Today = IndiaSampleViewModel.Today,
        }) ?? throw new InvalidOperationException("No India rates for Amit Shinde's settlement.");
        return IndiaSettlementStatements.For(data, draft.Run!, draft.Line!);
    }

    /// <summary>A copy of the open company with the sample payroll to December, so documents drawn from it leave the open one alone.</summary>
    /// <param name="withIds">Whether to copy the company's PAN and TAN, which the tax statements print.</param>
    public static async Task<CompanyData> CompanyAsync(bool withIds = true)
    {
        var open = App.CompanyManager!.CompanyData!.Settings.Company;
        var data = new CompanyData();
        var company = data.Settings.Company;
        (company.Name, company.Address, company.City, company.ProvinceState, company.PostalCode, company.Country) =
            (open.Name, open.Address, open.City, open.ProvinceState, open.PostalCode, open.Country);
        if (withIds)
            company.India = open.India;
        await FillAsync(data, withDecember: true);
        return data;
    }

    private static async Task FillAsync(CompanyData data, bool withDecember)
    {
        var company = data.Settings.Company;
        company.IndiaPayroll = new IndiaPayrollSetup
        {
            PfEstablishmentCode = "MHPUN0123456000",
            EsiEmployerCode = "33000123450001001",
            MinimumWage = 13_450m,
        };
        company.IndiaPayroll.StateLevies.Registrations[IndiaStatutoryCodes.ProfessionalTax("MH")] = "27581234567P";

        data.Employees.Clear();
        data.PayRuns.Clear();
        for (var i = 0; i < IndiaSampleViewModel.Employees.Count; i++)
            data.Employees.Add(Person($"EMP-{i + 1:000}", IndiaSampleViewModel.Employees[i]));

        await IndiaPayrollRateService.Shared.LoadAsync();
        var service = new IndiaPayrollService();
        var stop = withDecember ? new DateTime(2027, 1, 1) : new DateTime(2026, 12, 1);
        for (var month = new DateTime(2026, 4, 1); month < stop; month = month.AddMonths(1))
        {
            var end = month.AddMonths(1).AddDays(-1);
            var run = service.CreateDraft(data, end, month, end) ?? throw new InvalidOperationException($"No India rates for {end:d MMMM yyyy}.");
            if (month.Month == 12)
            {
                EnterDecember(run);
                service.Recalculate(data, run);
            }
            run.Status = PayRunStatus.Approved;
            data.PayRuns.Add(run);
        }
        PayDues(data);
    }

    /// <summary>Section 3's December: Amit Shinde worked 6 hours of overtime and Vikas More took a day without pay.</summary>
    public static void EnterDecember(PayRun run)
    {
        run.Lines.Single(l => l.EmployeeName == "Amit Shinde").India!.OvertimeHours = 6m;
        run.Lines.Single(l => l.EmployeeName == "Vikas More").India!.DaysWithoutPay = 1m;
    }

    /// <summary>The app's own Pay Runs page on the sample's pay runs, with its cards counted on the sample's day.</summary>
    public static async Task ShowPayRunsAsync(ScreenContext context, bool withDecember = true)
    {
        await UseAsync(context, withDecember);
        context.ShowAppPage("PayRuns");
        await context.WaitAsync(300);
        if (context.All<IndiaPayRunsPage>().FirstOrDefault()?.DataContext is not PayRunsPageViewModel page)
            return;
        page.IndiaAsOf = IndiaSampleViewModel.Today;
        context.OnDone(() => page.IndiaAsOf = null);
        page.Load();
        await page.IndiaRatesLoaded;
        await context.WaitAsync(200);
    }

    // Every month before December is paid in full, and of December only the TDS (6 January) and the welfare fund (12 January) by the sample's day.
    private static void PayDues(CompanyData data)
    {
        var next = 1;
        foreach (var run in data.PayRuns)
        {
            foreach (var due in IndiaPayrollDues.For(data, run, IndiaPayrollRateService.Shared.GetForDate(run.PayDate)))
            {
                DateTime? paid = run.PeriodEnd.Month != 12 ? run.PayDate.AddDays(10)
                    : due.AgencyId == IndiaStatutoryCodes.IncomeTax ? new DateTime(2027, 1, 6)
                    : due.AgencyId.StartsWith(IndiaStatutoryCodes.LabourWelfareFundPrefix, StringComparison.Ordinal) ? new DateTime(2027, 1, 12)
                    : null;
                if (paid == null)
                    continue;
                var expense = new Expense { Id = $"EXP-IN-{next++:000}", Date = paid.Value };
                data.Expenses.Add(expense);
                (run.IndiaRemittanceExpenseIds ??= [])[due.AgencyId] = expense.Id;
            }
        }
    }

    /// <summary>The app's own Employees page on the sample staff.</summary>
    public static async Task ShowEmployeesAsync(ScreenContext context)
    {
        await UseAsync(context);
        context.ShowAppPage("Employees");
        await context.WaitAsync(300);
    }

    private static Employee Person(string id, IndiaSampleEmployee sample)
    {
        var details = Details.GetValueOrDefault(sample.Name);
        var india = new IndiaEmployee
        {
            Gender = sample.Gender == "F" ? IndiaGender.Female : IndiaGender.Male,
            JobTitle = sample.Job,
            PfMember = true,
            Uan = "1012345678" + id[^2..],
            InPensionScheme = sample.Name is not ("Rahul Patil" or "Priya Kulkarni"),
            Pan = details.Pan ?? string.Empty,
            FatherOrSpouseName = details.FatherOrSpouse ?? string.Empty,
            DateOfBirth = details.Pan == null ? null : details.Born,
            Email = details.Email ?? string.Empty,
            Mobile = details.Mobile ?? string.Empty,
            BankAccount = details.Account ?? string.Empty,
            Ifsc = details.Pan == null ? string.Empty : IndiaSampleViewModel.Ifsc,
            EsiNumber = details.Esi ?? string.Empty,
            UnusedLeaveDays = details.Leave,
        };
        if (sample.Name == "Sneha Joshi")
            india.Uan = "101876543210";
        if (sample.Name == "Vikas More")
            india.Uan = "100987654321";
        if (sample.Name == "Rahul Patil")
            india.StateLevies.Role = IndiaLwfRole.Manager;

        // Section 3's final settlement pays Amit for the 6 days of leave he hasn't taken.
        if (sample.Name == "Amit Shinde")
            india.UnusedLeaveDays = 6;

        // Priya's raise on 1 April 2026 is the one earlier salary the design shows.
        if (sample.Name == "Priya Kulkarni")
            india.Salaries.Add(Salary(sample.Joined, ("basic", 55_000m), ("hra", 22_000m), ("special", 33_000m)));
        var from = sample.Name == "Priya Kulkarni" ? new DateTime(2026, 4, 1) : sample.Joined;
        india.Salaries.Add(Salary(from, sample.Pay.Select(p => (ComponentIds[p.Name], p.Amount)).ToArray()));

        return new Employee
        {
            Id = id,
            Name = sample.Name,
            Province = IndiaSampleViewModel.State.IsoCode!,
            PayType = PayType.Salary,
            PayFrequency = PayFrequency.Monthly,
            PayRate = india.Salaries[^1].MonthlyGross * 12,
            StartDate = sample.Joined,
            EndDate = sample.Name == "Amit Shinde" ? new DateTime(2027, 1, 15) : null,
            Address = { City = IndiaSampleViewModel.City, State = "MH", Country = "India" },
            India = india,
        };
    }

    private static IndiaSalary Salary(DateTime from, params (string Id, decimal Amount)[] parts) => new()
    {
        From = from,
        Components = [.. parts.Select(p => new IndiaComponentAmount { ComponentId = p.Id, Amount = p.Amount })],
    };
}
