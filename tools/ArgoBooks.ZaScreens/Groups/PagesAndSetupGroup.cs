using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Modals;
using ArgoBooks.ViewModels;
using static ArgoBooks.ZaScreens.SamplePayroll;

namespace ArgoBooks.ZaScreens;

/// <summary>Z1 to Z3: the Employees and Pay Runs pages, payroll setup and the employee window's tabs.</summary>
internal sealed class PagesAndSetupGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("Z1a-employees-page", "Employees page on 4 January 2027", context => ShowEmployeesAsync(context, Today));

        screens.Add("Z1b-pay-runs-page", "Pay Runs page on 4 January 2027, after the New Year week's run", context => ShowPayRunsAsync(context, Today));

        // Shown before the first pay run, as a company that hasn't bought the plan has none, so the page draws its sample rows.
        screens.Add("Z1c-pay-runs-teaser", "Pay Runs page without the payroll plan: the teaser over the sample rows", context =>
            ShowPayRunsAsync(context, PayrollStart, Today, PlanTier.Free));

        screens.Add("Z2-payroll-setup", "Payroll setup", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            OpenSetup(context);
        });

        screens.Add("Z2-payroll-setup-end", "Payroll setup scrolled to the programs and funds", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            OpenSetup(context);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<ZaPayrollSetupModal>().Last());
        });

        AddEmployeeTab(screens, "Z3a-employee-details", "Employee window, Details: Ayesha Patel", "Ayesha", 0);
        AddEmployeeTab(screens, "Z3a-employee-details-end", "Employee window, Details scrolled to the bank account: Ayesha Patel", "Ayesha", 0, scrolled: true);
        AddEmployeeTab(screens, "Z3b-employee-pay", "Employee window, Pay: Pieter van der Merwe", "Pieter", 1);
        AddEmployeeTab(screens, "Z3b-employee-pay-end", "Employee window, Pay scrolled to the loan and leave: Pieter van der Merwe", "Pieter", 1, scrolled: true);
        AddEmployeeTab(screens, "Z3c-employee-tax", "Employee window, Tax: Naledi Mokoena", "Naledi", 2);
        AddEmployeeTab(screens, "Z3d-employee-funds", "Employee window, Funds and medical aid: Naledi Mokoena", "Naledi", 3);
        AddEmployeeTab(screens, "Z3e-employee-uif-eti", "Employee window, UIF and ETI: Thabo Nkosi", "Thabo", 4);
        AddEmployeeTab(screens, "Z3f-employee-before-argo", "Employee window, Before Argo: Thabo Nkosi", "Thabo", 5);
    }

    private static void OpenSetup(ScreenContext context)
    {
        var window = new ZaPayrollSetupModalViewModel(ZaPayrollRateService.Shared, Today);
        context.AddModals(new ZaPayrollSetupModal { DataContext = window });
        window.Open();
    }

    private static void AddEmployeeTab(ScreenList screens, string name, string description, string firstNames, int tab, bool scrolled = false) =>
        screens.Add(name, description, async context =>
        {
            await ShowEmployeesAsync(context, Today);
            var window = new ZaEmployeeModalViewModel(ZaPayrollRateService.Shared, Today);
            context.AddModals(new ZaEmployeeModal { DataContext = window });
            window.OpenEdit(Find(firstNames));
            window.SelectedTab = tab;
            if (!scrolled)
                return;
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<ZaEmployeeModal>().Last());
        });
}
