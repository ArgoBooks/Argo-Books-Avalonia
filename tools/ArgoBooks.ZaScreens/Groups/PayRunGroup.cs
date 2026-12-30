using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using static ArgoBooks.ZaScreens.SamplePayroll;

namespace ArgoBooks.ZaScreens;

/// <summary>Z4 to Z7: December's monthly pay run and the payslips.</summary>
internal sealed class PayRunGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("Z4-run-period", "Run payroll, step 1: December's monthly period", context => RunDecemberAsync(context, 1));

        screens.Add("Z5-run-hours-and-pay", "Run payroll, step 2: December's hours and pay with Ayesha's bonus and Thabo's overtime", context => RunDecemberAsync(context, 2));

        screens.Add("Z5-run-hours-and-pay-end", "Run payroll, step 2 scrolled to the total and the notes under it", async context =>
        {
            await RunDecemberAsync(context, 2);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<ZaPayRunModal>().Last());
        });

        screens.Add("Z6-run-review", "Run payroll, step 3: review, with Naledi Mokoena opened", context => RunDecemberAsync(context, 3));

        screens.Add("Z6-run-review-totals", "Run payroll, step 3: review scrolled to the totals", async context =>
        {
            await RunDecemberAsync(context, 3);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<ZaPayRunModal>().Last());
        });

        screens.AddDocument("Z7a-payslip-monthly", "Naledi Mokoena's December payslip", context =>
            SavePayslipAsync(context, "Naledi", run => run.PayDate == new DateTime(2026, 12, 24) && run.Lines.Count > 1));

        screens.AddDocument("Z7b-payslip-weekly", "Lerato Khumalo's payslip for the week to 18 December", context =>
            SavePayslipAsync(context, "Lerato", run => run.PeriodEnd == new DateTime(2026, 12, 18)));
    }

    /// <summary>Opens December's monthly run on 24 December, after that day's weekly run, in the app's own window up to the step, with design Z5's entries typed in.</summary>
    private static async Task RunDecemberAsync(ScreenContext context, int step)
    {
        await ShowPayRunsAsync(context, DecemberRunDay, beforeMonthlyRun: true);
        var window = new ZaPayRunModalViewModel(ZaPayrollRateService.Shared, () => true);
        context.AddModals(new ZaPayRunModal { DataContext = window });
        window.Open();
        window.SelectedFrequency = window.Frequencies.Single(f => f.Frequency == PayFrequency.Monthly);
        if (step < 2)
            return;

        window.NextCommand.Execute(null);
        ZaPayRunRow Row(string name) => window.Rows.Single(r => r.Name == name);
        var ayesha = Row("Ayesha Patel");
        ayesha.LeaveDays = "2";
        window.AddPayFor = ayesha;
        window.AddPayChoices.Single(c => c.Kind == ZaOneOffKind.Bonus).AddCommand.Execute(null);
        ayesha.OneOffs.Single().Amount = "22,000.00";
        Row("Thabo Nkosi").OvertimeHours = "6";
        if (step < 3)
            return;

        window.NextCommand.Execute(null);
        window.ReviewEmployees.Single(e => e.Name == "Naledi Mokoena").IsExpanded = true;
    }

    private static async Task SavePayslipAsync(DocumentContext context, string firstNames, Func<PayRun, bool> which)
    {
        var data = Company(Today);
        var employee = Find(data, firstNames);
        var run = data.PayRuns.Single(r => which(r) && r.Lines.Any(l => l.EmployeeId == employee.Id));
        var line = run.Lines.Single(l => l.EmployeeId == employee.Id);
        await context.SavePdfAsync(ZaPayslipPdfRenderer.Render([ZaPayslips.For(data, run, line)], LanguageServiceTranslationProvider.Instance));
    }
}
