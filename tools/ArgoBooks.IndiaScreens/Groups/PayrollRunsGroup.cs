using ArgoBooks.Modals;
using ArgoBooks.ViewModels;

namespace ArgoBooks.IndiaScreens;

/// <summary>P1 to P6: payroll setup and pay runs.</summary>
internal sealed class PayrollRunsGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("P1-pay-runs", "Pay Runs page", context => SamplePayroll.ShowPayRunsAsync(context));

        screens.Add("P1-employees", "Employees page", SamplePayroll.ShowEmployeesAsync);

        screens.Add("P2-payroll-setup", "Payroll setup, the employer's codes", async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            context.Shell.IndiaPayrollSetupModalViewModel.Open();
        });

        screens.Add("P2-payroll-setup-programs", "Payroll setup, the programs", async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            context.Shell.IndiaPayrollSetupModalViewModel.Open();
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<IndiaPayrollSetupModal>().Last());
        });

        screens.Add("P2-payroll-setup-missing", "Payroll setup with the ESI code still to add", async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            context.Shell.IndiaPayrollSetupModalViewModel.Open();
            context.Shell.IndiaPayrollSetupModalViewModel.EsiCode = "";
        });

        screens.Add("P2-payroll-setup-business", "Payroll setup with staff in Karnataka and Madhya Pradesh: the questions about the business", async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            var employees = App.CompanyManager!.CompanyData!.Employees;
            employees.Single(e => e.Name == "Sneha Joshi").Province = "KA";
            employees.Single(e => e.Name == "Rahul Patil").Province = "MP";
            var setup = context.Shell.IndiaPayrollSetupModalViewModel;
            setup.Open();
            setup.BusinessKindIndex = 0;
            setup.Turnover = "32,00,000";
            await context.WaitAsync(700);
            context.ScrollTo("Your business");
        });

        screens.Add("P3-salary-components", "Salary components", async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            context.Shell.IndiaSalaryComponentsModalViewModel.Open();
        });

        AddEmployeeTab(screens, "P4-employee-details", "Employee window, Details: Priya Kulkarni", "Priya Kulkarni", 0, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-details-end", "Employee window, Details scrolled down: Priya Kulkarni", "Priya Kulkarni", 0, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-salary", "Employee window, Salary: Priya Kulkarni", "Priya Kulkarni", 1, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-pf-esi", "Employee window, PF, ESI and more: Sneha Joshi", "Sneha Joshi", 2, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-pf-esi-end", "Employee window, PF, ESI and more scrolled down: Sneha Joshi", "Sneha Joshi", 2, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-income-tax", "Employee window, Income tax: Priya Kulkarni", "Priya Kulkarni", 3, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-income-tax-card", "Employee window, Income tax scrolled to the tax card", "Priya Kulkarni", 3, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-earlier", "Employee window, Earlier this year: Priya Kulkarni", "Priya Kulkarni", 4, scrolled: false);

        screens.Add("P5-pay-run-attendance", "Run payroll, step 2: attendance and pay", context => RunDecemberAsync(context, 2));

        screens.Add("P6-pay-run-review", "Run payroll, step 3: review, with Vikas More opened", context => RunDecemberAsync(context, 3));

        screens.Add("P6-pay-run-review-totals", "Run payroll, step 3: review scrolled to the totals", async context =>
        {
            await RunDecemberAsync(context, 3);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<IndiaPayRunModal>().Last());
        });
    }

    /// <summary>Runs December's payroll in the app's own window up to the step, with section 3's overtime and day without pay typed in.</summary>
    private static async Task RunDecemberAsync(ScreenContext context, int step)
    {
        await SamplePayroll.ShowPayRunsAsync(context, withDecember: false);
        IndiaPayRunModalViewModel window = context.Shell.IndiaPayRunModalViewModel;
        window.Open();
        await window.RatesLoaded;
        window.NextCommand.Execute(null);
        window.Attendance.Single(r => r.Name == "Amit Shinde").OvertimeHours = "6";
        window.Attendance.Single(r => r.Name == "Vikas More").DaysWithoutPay = "1";
        if (step < 3)
            return;
        window.NextCommand.Execute(null);
        window.ReviewEmployees.Single(e => e.Name == "Vikas More").IsExpanded = true;
    }

    private static void AddEmployeeTab(ScreenList screens, string name, string description, string employee, int tab, bool scrolled) =>
        screens.Add(name, description, async context =>
        {
            await SamplePayroll.ShowEmployeesAsync(context);
            var window = context.Shell.IndiaEmployeeModalViewModel;
            window.OpenEdit(App.CompanyManager!.CompanyData!.Employees.Single(e => e.Name == employee));
            window.SelectedTab = tab;
            if (!scrolled)
                return;
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<IndiaEmployeeModal>().Last());
        });
}
