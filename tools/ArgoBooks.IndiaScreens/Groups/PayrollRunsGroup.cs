using ArgoBooks.Modals;
using ArgoBooks.Views;

namespace ArgoBooks.IndiaScreens;

/// <summary>P1 to P6: payroll setup and pay runs.</summary>
internal sealed class PayrollRunsGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("P1-pay-runs", "Pay Runs page", context =>
        {
            ShowPayRuns(context);
        });

        screens.Add("P1-employees", "Employees page", context =>
        {
            ShowEmployees(context);
        });

        screens.Add("P2-payroll-setup", "Payroll setup, the employer's codes", context =>
        {
            ShowPayRuns(context);
            context.AddModals(new IndiaPayrollSetupModal { DataContext = context.Sample });
            context.Sample.PayrollSetup.IsOpen = true;
        });

        screens.Add("P2-payroll-setup-programs", "Payroll setup, the programs", async context =>
        {
            ShowPayRuns(context);
            var modal = context.AddModals(new IndiaPayrollSetupModal { DataContext = context.Sample });
            context.Sample.PayrollSetup.IsOpen = true;
            await context.WaitAsync(700);
            context.ScrollToEnd(modal);
        });

        screens.Add("P2-payroll-setup-missing", "Payroll setup with the ESI code still to add", context =>
        {
            ShowPayRuns(context);
            context.AddModals(new IndiaPayrollSetupModal { DataContext = context.Sample });
            context.Sample.PayrollSetup.LeaveOutEsiCode();
            context.Sample.PayrollSetup.IsOpen = true;
        });

        screens.Add("P3-salary-components", "Salary components", context =>
        {
            ShowPayRuns(context);
            context.AddModals(new SalaryComponentsModal { DataContext = context.Sample });
            context.Sample.IsSalaryComponentsOpen = true;
        });

        AddEmployeeTab(screens, "P4-employee-details", "Employee window, Details: Priya Kulkarni", "Priya Kulkarni", 0, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-details-end", "Employee window, Details scrolled down: Priya Kulkarni", "Priya Kulkarni", 0, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-salary", "Employee window, Salary: Priya Kulkarni", "Priya Kulkarni", 1, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-pf-esi", "Employee window, PF, ESI and more: Sneha Joshi", "Sneha Joshi", 2, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-pf-esi-end", "Employee window, PF, ESI and more scrolled down: Sneha Joshi", "Sneha Joshi", 2, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-income-tax", "Employee window, Income tax: Priya Kulkarni", "Priya Kulkarni", 3, scrolled: false);
        AddEmployeeTab(screens, "P4-employee-income-tax-card", "Employee window, Income tax scrolled to the tax card", "Priya Kulkarni", 3, scrolled: true);
        AddEmployeeTab(screens, "P4-employee-earlier", "Employee window, Earlier this year: Priya Kulkarni", "Priya Kulkarni", 4, scrolled: false);

        screens.Add("P5-pay-run-attendance", "Run payroll, step 2: attendance and pay", context =>
        {
            ShowPayRuns(context);
            context.AddModals(new IndiaPayRunModal { DataContext = context.Sample });
            context.Sample.OpenRunPayroll(2);
        });

        screens.Add("P6-pay-run-review", "Run payroll, step 3: review, with Vikas More opened", context =>
        {
            ShowPayRuns(context);
            context.AddModals(new IndiaPayRunModal { DataContext = context.Sample });
            context.Sample.OpenRunPayroll(3);
        });

        screens.Add("P6-pay-run-review-totals", "Run payroll, step 3: review scrolled to the totals", async context =>
        {
            ShowPayRuns(context);
            var modal = context.AddModals(new IndiaPayRunModal { DataContext = context.Sample });
            context.Sample.OpenRunPayroll(3);
            await context.WaitAsync(700);
            context.ScrollToEnd(modal);
        });
    }

    private static void ShowPayRuns(ScreenContext context) =>
        context.ShowPage(new IndiaPayRunsPage { DataContext = context.Sample }, "PayRuns");

    private static void ShowEmployees(ScreenContext context) =>
        context.ShowPage(new IndiaEmployeesPage { DataContext = context.Sample }, "Employees");

    private static void AddEmployeeTab(ScreenList screens, string name, string description, string employee, int tab, bool scrolled) =>
        screens.Add(name, description, async context =>
        {
            ShowEmployees(context);
            var modal = context.AddModals(new IndiaEmployeeModal { DataContext = context.Sample });
            context.Sample.OpenEmployeeWindow(employee, tab);
            if (!scrolled)
                return;
            await context.WaitAsync(700);
            context.ScrollToEnd(modal);
        });
}
