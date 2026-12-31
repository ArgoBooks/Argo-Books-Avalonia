using System.Text.Json.Nodes;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.ViewModels;
using ArgoBooks.Views;
using Corrib = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.IeScreens;

/// <summary>How far Friday 29 January 2027 has got when a screen is shown.</summary>
internal enum IeStage
{
    /// <summary>Weeks 1 to 4 paid, sent and accepted, and their MyFutureFund files uploaded and paid; week 5 not run yet.</summary>
    BeforeWeekFive,

    /// <summary>Week 5 approved too, with January's monthly run still to do.</summary>
    BeforeMonthlyRun,

    /// <summary>Week 5 and January approved and not sent yet, as the design's pages and filing windows show the day.</summary>
    Morning,

    /// <summary>Week 5 and January sent and accepted as well, as the monthly statement shows the month.</summary>
    AllAccepted,
}

/// <summary>Corrib Bakehouse Limited from design section 3, built from the tests' sample company through the real payroll service and filing records.</summary>
internal static class SampleIePayroll
{
    public const string CompanyName = "Corrib Bakehouse Limited";

    /// <summary>The day every screen is shown on, Friday 29 January 2027.</summary>
    public static readonly DateTime Today = Corrib.January29;

    /// <summary>Irish time on that morning, after the RPN and AEPN imports at 08:40 and 08:45.</summary>
    public static readonly DateTime Morning = new(2027, 1, 29, 9, 0, 0);

    private static IePayrollRateService Rates => IePayrollRateService.Shared;

    /// <summary>Fills the open company with the bakery's payroll for one screen, and puts the company's own back when the screen is done.</summary>
    public static void Use(ScreenContext context, IeStage stage, PlanTier plan = PlanTier.PremiumPayroll)
    {
        var data = App.CompanyManager!.CompanyData!;
        var company = data.Settings.Company;
        var employees = data.Employees.ToList();
        var payRuns = data.PayRuns.ToList();
        var expenses = data.Expenses.ToList();
        var setup = company.IePayroll;
        var filings = data.IePayrollFilings;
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
            company.IePayroll = setup;
            data.IePayrollFilings = filings;
            sidebar.Plan = oldPlan;
            context.Shell.RefreshPayrollAccess(data.Settings);
        });

        sidebar.Plan = plan;
        context.Shell.RefreshPayrollAccess(data.Settings);
        Fill(data, stage);
    }

    /// <summary>A copy of the open company's details with the bakery's payroll, so documents drawn from it leave the open company alone.</summary>
    public static CompanyData Company(IeStage stage = IeStage.Morning)
    {
        var open = App.CompanyManager!.CompanyData!.Settings.Company;
        var data = new CompanyData();
        var company = data.Settings.Company;
        (company.Name, company.Address, company.City, company.PostalCode, company.Country, company.Phone, company.Email) =
            (open.Name, open.Address, open.City, open.PostalCode, open.Country, open.Phone, open.Email);
        data.Settings.Localization.Currency = "EUR";
        data.Settings.Localization.DateFormat = "DD/MM/YYYY";
        Fill(data, stage);
        return data;
    }

    /// <summary>The app's own Pay Runs page on the bakery's runs, with its cards counted on 29 January 2027.</summary>
    public static async Task ShowPayRunsAsync(ScreenContext context, IeStage stage = IeStage.Morning)
    {
        Use(context, stage);
        context.ShowAppPage("PayRuns");
        await context.WaitAsync(300);
        if (context.All<IePayRunsPage>().FirstOrDefault()?.DataContext is not PayRunsPageViewModel page)
            throw new InvalidOperationException("The app did not show the Irish Pay Runs page.");
        page.IeAsOf = Today;
        context.OnDone(() => page.IeAsOf = null);
        page.Load();
        await context.WaitAsync(200);
    }

    /// <summary>The app's own Employees page on the bakery's staff.</summary>
    public static async Task ShowEmployeesAsync(ScreenContext context, IeStage stage = IeStage.Morning)
    {
        Use(context, stage);
        context.ShowAppPage("Employees");
        await context.WaitAsync(300);
        if (!context.All<IeEmployeesPage>().Any())
            throw new InvalidOperationException("The app did not show the Irish Employees page.");
    }

    public static Employee Employee(string id) => App.CompanyManager!.CompanyData!.Employees.Single(e => e.Id == id);

    /// <summary>The approved run of a frequency paid on the day.</summary>
    public static PayRun Run(CompanyData data, PayFrequency frequency, DateTime payDate) =>
        data.PayRuns.Single(r => r.Status == PayRunStatus.Approved && r.PayDate.Date == payDate.Date && r.Lines.Any(l => l.Ie?.Frequency == frequency));

    private static void Fill(CompanyData data, IeStage stage)
    {
        var sample = Corrib.Company();
        data.Settings.Company.IePayroll = sample.Settings.Company.IePayroll;
        data.IePayrollFilings = sample.IePayrollFilings;
        data.Employees.Clear();
        data.Employees.AddRange(sample.Employees);
        data.PayRuns.Clear();

        // As U3's rendering notes have it, every AEPN entry is NAERSA's first notification and active.
        foreach (var aepn in data.Employees.Select(e => e.Ie?.Aepn).OfType<IeAepnEntry>())
        {
            aepn.Status = "Active";
            aepn.AepnNumber = "1";
        }

        Dress(data);
        GiveEarlierRpns(data);

        var service = new IePayrollService(rates: Rates);
        var weeks = Corrib.RunWeeks(service, data, stage == IeStage.BeforeWeekFive ? 4 : 5);
        PayRun? january = stage >= IeStage.Morning ? Corrib.January(service, data) : null;

        foreach (var run in weeks.Take(4))
        {
            var sent = SentOn(run);
            Accept(data, run, sent);
            if (IeMyFutureFundFile.For(data, run, sent.AddMinutes(10), AppInfo.VersionNumber) is { } file)
            {
                IeMyFutureFundFile.Record(data, file);
                IeMyFutureFundFile.MarkUploaded(data, file, sent.AddMinutes(15));
            }
        }

        foreach (var due in IeRemittances.Dues(data, 2027, Rates).Where(d => d.Payee == IePayee.Naersa && d.PeriodStart < Today).ToList())
            IeRemittances.Record(data, due, due.PeriodStart, null, 0m);

        if (stage < IeStage.AllAccepted)
            return;
        Accept(data, weeks[4], Morning.AddMinutes(30));
        Accept(data, january!, Morning.AddMinutes(40));
    }

    /// <summary>Home addresses for the Register of Employees, Siobhán Walsh's being the one design IE3 shows.</summary>
    private static readonly Dictionary<string, (string Street, string Town, string Eircode)> Homes = new()
    {
        [Corrib.AoifeId] = ("4 Taylor's Hill", "Galway", "H91 E2W5"),
        [Corrib.CianId] = ("17 Seamus Quirke Road", "Galway", "H91 T8C3"),
        [Corrib.SiobhanId] = ("21 Father Griffin Road", "Galway", "H91 K2P8"),
        [Corrib.DarraghId] = ("9 Ballybrit Heights", "Galway", "H91 R6F2"),
        [Corrib.TomasId] = ("32 Main Street", "Oranmore", "H91 N4X7"),
        [Corrib.NiamhId] = ("6 Claddagh Quay", "Galway", "H91 D3Y9"),
    };

    /// <summary>Gives everyone a home address, and Siobhán Walsh the contact and bank details and the start date design IE3 shows, which the tests' sample leaves out.</summary>
    private static void Dress(CompanyData data)
    {
        foreach (var employee in data.Employees.Where(e => e.Ie != null && Homes.ContainsKey(e.Id)))
        {
            var (street, town, eircode) = Homes[employee.Id];
            var ie = employee.Ie!;
            ie.AddressLines = [street, town];
            ie.County = "Galway";
            ie.Eircode = eircode;
            employee.Address.Street = street;
            employee.Address.City = town;
            employee.Address.State = ie.County;
            employee.Address.ZipCode = eircode;
            employee.Address.Country = "Ireland";
        }

        var siobhan = data.Employees.Single(e => e.Id == Corrib.SiobhanId);
        var started = new DateTime(2024, 3, 4);
        var details = siobhan.Ie!;
        siobhan.StartDate = started;
        details.Salaries[0].From = started;
        details.Email = "siobhan.walsh@example.ie";
        details.Mobile = "087 123 4567";
        details.PaymentMethod = IePaymentMethod.BankTransfer;
        details.Iban = "IE29AIBK93115212345678";
    }

    /// <summary>Gives each RPN the one it replaced on 29 January, the same except Cian Murphy's, which had no Local Property Tax, as design IE6's Change column shows.</summary>
    private static void GiveEarlierRpns(CompanyData data)
    {
        foreach (var ie in data.Employees.Select(e => e.Ie).OfType<IeEmployee>().Where(ie => ie.Rpn != null))
        {
            var earlier = ie.Rpn!.Copy();
            earlier.ImportedAt = new DateTime(2026, 12, 15, 9, 0, 0);
            ie.PreviousRpn = earlier;
        }
        var cian = data.Employees.Single(e => e.Id == Corrib.CianId).Ie!.PreviousRpn!;
        cian.RpnNumber = "4";
        cian.LptToDeduct = 0m;
    }

    /// <summary>Each week is sent at 10:00 on its pay day; week 1 is sent on Thursday 31 December, when its money went out before the bank holiday.</summary>
    private static DateTime SentOn(PayRun run) =>
        run.PayDate.Date == Corrib.WeeklyPayDates[0] ? new DateTime(2026, 12, 31, 10, 0, 0) : run.PayDate.Date.AddHours(10);

    /// <summary>Records the run's file and imports Revenue's response accepting every payslip five minutes later.</summary>
    private static void Accept(CompanyData data, PayRun run, DateTime sentAt)
    {
        var file = IePayrollSubmissionFile.For(data, run, sentAt, AppInfo.VersionNumber)
                   ?? throw new InvalidOperationException($"No Revenue file for the run paid on {run.PayDate:d}.");
        var recorded = IePayrollSubmissionFile.Record(data, file).Submission!;
        var read = IeSubmissionResponseImporter.Read(data, recorded, Completed(file), sentAt.AddMinutes(5));
        if (read.Stop is { } stop)
            throw new InvalidOperationException($"Revenue's answer for the run paid on {run.PayDate:d} was not read: {stop.Kind}.");
        IeSubmissionResponseImporter.Apply(data, read);
    }

    /// <summary>Revenue's Check Payroll Submission response accepting the whole file, with Revenue's totals.</summary>
    private static string Completed(IePayrollSubmission file) => new JsonObject
    {
        ["submissionID"] = file.SubmissionId,
        ["status"] = "COMPLETED",
        ["submissionSummary"] = new JsonObject
        {
            ["taxOnIncome"] = file.TotalTax,
            ["prsi"] = file.TotalPrsi,
            ["usc"] = file.TotalUsc,
            ["lpt"] = file.TotalLpt,
            ["payslipCount"] = file.Payslips.Count,
            ["payslipToDeleteCount"] = file.LineItemIdsToDelete.Count,
        },
    }.ToJsonString();
}
