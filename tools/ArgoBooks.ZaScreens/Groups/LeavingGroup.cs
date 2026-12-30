using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using static ArgoBooks.ZaScreens.SamplePayroll;

namespace ArgoBooks.ZaScreens;

/// <summary>Z15 and Z16: Ayesha's final pay, her UI-19 and her certificate of service.</summary>
internal sealed class LeavingGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.Add("Z15-final-pay", "Final pay: Ayesha Patel on 29 January 2027, before approval", async context =>
        {
            // The day before her last day, so her final pay is still to approve.
            await ShowEmployeesAsync(context, AyeshasLastDay.AddDays(-1));
            var window = new ZaFinalPayModalViewModel(null, () => AyeshasLastDay, null);
            context.AddModals(new ZaFinalPayModal { DataContext = window });
            window.Open(Find("Ayesha"));
        });

        screens.AddDocument("Z16a-ui19", "Ayesha Patel's UI-19", async context =>
        {
            var data = Company(AyeshasLastDay);
            await context.SavePdfAsync(ZaUi19PdfRenderer.Render(ZaUi19.For(data, Find(data, "Ayesha")), LanguageServiceTranslationProvider.Instance));
        });

        screens.AddDocument("Z16b-service-certificate", "Ayesha Patel's certificate of service, without the reason", async context =>
        {
            var data = Company(AyeshasLastDay);
            var certificate = ZaServiceCertificate.For(data, Find(data, "Ayesha"), withReason: false);
            await context.SavePdfAsync(ZaServiceCertificatePdfRenderer.Render(certificate, LanguageServiceTranslationProvider.Instance));
        });
    }
}
