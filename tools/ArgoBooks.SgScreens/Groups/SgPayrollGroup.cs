using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using static ArgoBooks.SgScreens.SampleSgPayroll;

namespace ArgoBooks.SgScreens;

/// <summary>P1 to P6: the pages, payroll setup, pay items, the employee window and the pay run.</summary>
internal sealed class SgPayrollGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("P1-pay-runs", "Pay Runs page after the December run", context => ShowPayRunsAsync(context));

        screens.Add("P1-employees", "Employees page", context => ShowEmployeesAsync(context));

        screens.Add("P1-pay-runs-teaser", "Pay Runs page without the payroll plan: the teaser over October to December", context =>
            ShowPayRunsAsync(context, runs: 0, plan: PlanTier.Free));

        screens.Add("P2-payroll-setup", "Payroll setup", async context =>
        {
            await ShowPayRunsAsync(context);
            OpenSetup(context);
        });

        screens.Add("P2-payroll-setup-year-end", "Payroll setup scrolled to Community Chest and the year end", async context =>
        {
            await ShowPayRunsAsync(context);
            OpenSetup(context);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<SgPayrollSetupModal>().Last());
        });

        screens.Add("P2-payroll-setup-missing", "Payroll setup with the UEN and CPF Submission Number still to add", async context =>
        {
            await ShowPayRunsAsync(context);
            var setup = App.CompanyManager!.CompanyData!.Settings.Company.SgPayroll!;
            setup.Uen = string.Empty;
            setup.CpfSubmissionNumber = string.Empty;
            OpenSetup(context);
        });

        screens.Add("P3-pay-items", "Pay items", async context =>
        {
            await ShowPayRunsAsync(context);
            var window = new SgPayItemsModalViewModel { AsOf = LastDayOf2026 };
            context.AddModals(new SgPayItemsModal { DataContext = window });
            window.Open();
        });

        AddEmployeeTab(screens, "P4-employee-details", "Employee window, Details: Chen Mei Ling", ChenId, 0);
        AddEmployeeTab(screens, "P4-employee-details-end", "Employee window, Details scrolled down: Chen Mei Ling", ChenId, 0, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-pay", "Employee window, Pay: Chen Mei Ling", ChenId, 1);
        AddEmployeeTab(screens, "P4-employee-cpf-funds", "Employee window, CPF and funds: Arjun s/o Ramasamy", ArjunId, 2);
        AddEmployeeTab(screens, "P4-employee-earlier", "Employee window, Earlier this year: Farah Rahman", FarahId, 3);
        AddEmployeeTab(screens, "P4-employee-earlier-end", "Employee window, Earlier this year scrolled to the totals and IR8A amounts: Farah Rahman", FarahId, 3, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-foreigner", "Employee window, CPF and funds for a foreigner: Rizal bin Hamzah", RizalId, 2);
        AddEmployeeTab(screens, "P4-employee-foreigner-details", "Employee window, Details for a foreigner: Rizal bin Hamzah", RizalId, 0);

        screens.Add("P5-pay-run-hours", "Run payroll, step 2: December's hours and pay", context => RunDecemberAsync(context, 2));

        screens.Add("P5-pay-run-hours-end", "Run payroll, step 2 scrolled to the total and the notes under it", async context =>
        {
            await RunDecemberAsync(context, 2);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<SgPayRunModal>().Last());
        });

        screens.Add("P6-pay-run-review", "Run payroll, step 3: review, with Nurul Huda binte Ismail opened", context => RunDecemberAsync(context, 3));

        screens.Add("P6-pay-run-review-totals", "Run payroll, step 3: review scrolled to the totals", async context =>
        {
            await RunDecemberAsync(context, 3);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<SgPayRunModal>().Last());
        });
    }

    private static void OpenSetup(ScreenContext context)
    {
        var window = new SgPayrollSetupModalViewModel(SgPayrollRateService.Shared, LastDayOf2026);
        context.AddModals(new SgPayrollSetupModal { DataContext = window });
        window.Open();
    }

    /// <summary>Runs December's payroll in the app's own window up to the step, with design 3.3's entries typed in.</summary>
    private static async Task RunDecemberAsync(ScreenContext context, int step)
    {
        await ShowPayRunsAsync(context, runs: 2);
        var window = new SgPayRunModalViewModel(SgPayrollRateService.Shared, LastDayOf2026);
        context.AddModals(new SgPayRunModal { DataContext = window });
        window.Open();
        window.NextCommand.Execute(null);
        SgPayRunHoursRow Row(string name) => window.Rows.Single(r => r.Name == name);
        Row("Farah Rahman").Bonus = "9,000.00";
        Row("Tan Wei Ming").Bonus = "5,200.00";
        Row("Nurul Huda binte Ismail").Bonus = "3,200.00";
        Row("Arjun s/o Ramasamy").Bonus = "2,400.00";
        Row("Arjun s/o Ramasamy").OvertimeHours = "10";
        Row("Daniel Pereira").Hours = "96";
        Row("Rizal bin Hamzah").OvertimeHours = "20";
        Row("Rizal bin Hamzah").RestEmployerFull = "1";
        if (step < 3)
            return;
        window.NextCommand.Execute(null);
        window.ReviewEmployees.Single(e => e.Name == "Nurul Huda binte Ismail").IsExpanded = true;
    }

    private static void AddEmployeeTab(ScreenList screens, string name, string description, string employeeId, int tab, bool scrolled = false) =>
        screens.Add(name, description, async context =>
        {
            await ShowEmployeesAsync(context);
            var window = new SgEmployeeModalViewModel(SgPayrollRateService.Shared, LastDayOf2026);
            context.AddModals(new SgEmployeeModal { DataContext = window });
            window.OpenEdit(Employee(employeeId));
            window.SelectedTab = tab;
            if (!scrolled)
                return;
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<SgEmployeeModal>().Last());
        });
}
