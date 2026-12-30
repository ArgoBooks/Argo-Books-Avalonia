using ArgoBooks.Core.Services.DueDates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using static ArgoBooks.ZaScreens.SamplePayroll;

namespace ArgoBooks.ZaScreens;

/// <summary>Z8 to Z14 and Z17: Record payments, the EMP201, Filings, the UIF declaration, the EMP501, the IRP5, COIDA and Due dates.</summary>
internal sealed class FilingsGroup : IScreenGroup
{
    private static readonly DateTime December = new(2026, 12, 1);

    public void Register(ScreenList screens)
    {
        // Opened on 5 January, the day design Z8 shows December's EMP201 being paid.
        screens.Add("Z8-record-payments", "Record payments on 5 January 2027", async context =>
        {
            var day = new DateTime(2027, 1, 5);
            await ShowPayRunsAsync(context, day);
            var window = new ZaRemittanceModalViewModel(null, () => day, EditionFor);
            context.AddModals(new ZaRemittanceModal { DataContext = window });
            window.Open();
        });

        screens.Add("Z8-record-payments-end", "Record payments scrolled to what was paid", async context =>
        {
            var day = new DateTime(2027, 1, 5);
            await ShowPayRunsAsync(context, day);
            var window = new ZaRemittanceModalViewModel(null, () => day, EditionFor);
            context.AddModals(new ZaRemittanceModal { DataContext = window });
            window.Open();
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<ZaRemittanceModal>().Last());
        });

        screens.Add("Z9-emp201", "EMP201 figures for December 2026", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            var window = new ZaEmp201ModalViewModel(null, () => Today, EditionFor, null);
            context.AddModals(new ZaEmp201Modal { DataContext = window });
            window.Open(December);
        });

        screens.Add("Z9-emp201-eti", "EMP201 figures with ETI by employee opened, scrolled to the end", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            var window = new ZaEmp201ModalViewModel(null, () => Today, EditionFor, null);
            context.AddModals(new ZaEmp201Modal { DataContext = window });
            window.Open(December);
            window.IsEtiExpanded = true;
            await context.WaitAsync(700);
            context.ScrollToEnd(context.All<ZaEmp201Modal>().Last());
        });

        screens.Add("Z10a-filings-monthly", "Payroll filings, Monthly", context => OpenFilingsAsync(context, 0));

        screens.Add("Z10b-filings-reconciliation", "Payroll filings, Reconciliation", context => OpenFilingsAsync(context, 1));

        screens.Add("Z10c-filings-coida", "Payroll filings, COIDA", context => OpenFilingsAsync(context, 2));

        screens.Add("Z11-uif-declaration", "UIF declaration for December 2026", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            var window = new ZaUifDeclarationModalViewModel(null, () => Today);
            context.AddModals(new ZaUifDeclarationModal { DataContext = window });
            window.Open(December);
        });

        screens.Add("Z12-emp501-interim", "EMP501 interim reconciliation for 2026/27", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            var window = new ZaEmp501ModalViewModel(null, () => Today, EditionFor);
            context.AddModals(new ZaEmp501Modal { DataContext = window });
            window.Open(2027, ZaCertificates.InterimPeriod);
        });

        screens.AddDocument("Z13-irp5", "Ayesha Patel's IRP5 after her last day", async context =>
        {
            var data = Company(AyeshasLastDay);
            var ayesha = Find(data, "Ayesha");
            var certificate = ZaCertificates.ForLeaver(data, ayesha, EditionFor(AyeshasLastDay)!);
            await context.SavePdfAsync(ZaIrp5PdfRenderer.Render([certificate], false, data, LanguageServiceTranslationProvider.Instance));
        });

        screens.AddDocument("Z14-coida", "COIDA Return of Earnings figures for 2026/27 on 4 January 2027", async context =>
        {
            var data = Company(Today);
            var figures = ZaCoida.Return(data, ZaTaxYear.For(Today), EditionFor(Today)!, Today);
            await context.SavePdfAsync(ZaCoidaPdfRenderer.Render(figures, data, LanguageServiceTranslationProvider.Instance));
        });

        screens.Add("Z17-due-dates", "Due dates on 4 January 2027", async context =>
        {
            await ShowPayRunsAsync(context, Today);
            var window = new DueDatesModalViewModel(new DueDatesService(new ZaPayrollDueDates(ZaPayrollRateService.Shared)), () => Today);
            context.AddModals(new DueDatesModal { DataContext = window });
            window.Open();
        });
    }

    private static async Task OpenFilingsAsync(ScreenContext context, int tab)
    {
        await ShowPayRunsAsync(context, Today);
        var window = new ZaPayrollFilingsModalViewModel(null, () => Today, EditionFor);
        context.AddModals(new ZaPayrollFilingsModal { DataContext = window });
        window.Open(tab);
    }
}
