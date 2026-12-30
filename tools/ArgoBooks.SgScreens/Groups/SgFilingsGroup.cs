using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg.Rates;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using static ArgoBooks.SgScreens.SampleSgPayroll;

namespace ArgoBooks.SgScreens;

/// <summary>P7 to P12: payslips, Record what you paid, Payroll filings, Leaving, Due dates and the IR8A form.</summary>
internal sealed class SgFilingsGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.AddDocument("P7-payslip", "Nurul Huda binte Ismail's December payslip", context => SavePayslipAsync(context, NurulId));

        screens.AddDocument("P7-payslip-overtime", "Arjun s/o Ramasamy's December payslip, with overtime", context => SavePayslipAsync(context, ArjunId));

        screens.Add("P8-record-payments", "Record what you paid on 31 December 2026", context => RecordPaymentsAsync(context, LastDayOf2026));

        // Opened on the day it is paid, 20 January 2027, so the CPF card's Paid on falls after the 14 January due date.
        screens.Add("P8-record-payments-late", "Record what you paid, CPF paid late on 20 January 2027", context => RecordPaymentsAsync(context, new DateTime(2027, 1, 20)));

        screens.Add("P9-filings-monthly", "Payroll filings, Monthly CPF with December's file preview", async context =>
        {
            var window = await OpenFilingsAsync(context, LastDayOf2026, 0);
            window.IsPreviewOpen = true;
        });

        screens.Add("P9-filings-monthly-end", "Payroll filings, Monthly CPF scrolled to the end of the preview and How to submit", async context =>
        {
            var window = await OpenFilingsAsync(context, LastDayOf2026, 0);
            window.IsPreviewOpen = true;
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<SgPayrollFilingsModal>().Last());
        });

        screens.Add("P9-filings-typed-figures", "Payroll filings, December's typed figures for EZPay Web", async context =>
        {
            var window = await OpenFilingsAsync(context, LastDayOf2026, 0);
            window.Months[0].TypedFiguresCommand.Execute(null);
        });

        screens.Add("P9-filings-year-end", "Payroll filings, IR8A for 2026 on 8 January 2027", async context =>
            await OpenFilingsAsync(context, January8, 1, 2026));

        screens.Add("P10-leaving", "Leaving: Rizal bin Hamzah on 8 January 2027", async context =>
        {
            await ShowEmployeesAsync(context, rizalLeaving: true);
            OpenLeaving(context, RizalId);
        });

        screens.Add("P10-leaving-end", "Leaving: Rizal bin Hamzah, scrolled to the final pay and After paying", async context =>
        {
            await ShowEmployeesAsync(context, rizalLeaving: true);
            OpenLeaving(context, RizalId);
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<SgLeavingModal>().Last());
        });

        screens.Add("P10-leaving-citizen", "Leaving: Tan Wei Ming, a citizen, newly opened on 8 January 2027", async context =>
        {
            await ShowEmployeesAsync(context, rizalLeaving: true);
            OpenLeaving(context, TanId);
        });

        screens.Add("P11-due-dates", "Due dates on 8 January 2027", async context =>
        {
            await ShowPayRunsAsync(context, rizalLeaving: true);
            var window = new DueDatesModalViewModel(new DueDatesService(new SgPayrollDueDates(SgPayrollRateService.Shared)), () => January8);
            context.AddModals(new DueDatesModal { DataContext = window });
            window.Open();
        });

        screens.AddDocument("P12-ir8a", "Farah Rahman's Form IR8A for 2026", async context =>
        {
            var data = Company();
            var farah = SgIr8a.ForEmployee(data, data.Employees.Single(e => e.Id == FarahId), 2026);
            await context.SavePdfAsync(SgIr8aPdfRenderer.Render(data, [farah], 2026, LanguageServiceTranslationProvider.Instance, January8));
        });
    }

    private static async Task SavePayslipAsync(DocumentContext context, string employeeId)
    {
        var data = Company();
        var december = data.PayRuns.Single(r => r.PeriodStart == new DateTime(2026, 12, 1));
        var line = december.Lines.Single(l => l.EmployeeId == employeeId);
        await context.SavePdfAsync(SgPayslipPdfRenderer.Render(data, december, line, LanguageServiceTranslationProvider.Instance));
    }

    private static async Task RecordPaymentsAsync(ScreenContext context, DateTime asOf)
    {
        await ShowPayRunsAsync(context);
        var window = new SgRemittanceModalViewModel(SgPayrollRateService.Shared, asOf);
        context.AddModals(new SgRemittanceModal { DataContext = window });
        window.Open();
    }

    private static async Task<SgPayrollFilingsModalViewModel> OpenFilingsAsync(ScreenContext context, DateTime asOf, int tab, int? year = null)
    {
        await ShowPayRunsAsync(context, rizalLeaving: asOf >= January8);
        var window = new SgPayrollFilingsModalViewModel(SgPayrollRateService.Shared, asOf);
        context.AddModals(new SgPayrollFilingsModal { DataContext = window });
        window.Open(tab, year);
        return window;
    }

    private static void OpenLeaving(ScreenContext context, string employeeId)
    {
        var window = new SgLeavingModalViewModel(SgPayrollRateService.Shared, January8);
        context.AddModals(new SgLeavingModal { DataContext = window });
        window.Open(Employee(employeeId));
    }
}
