using ArgoBooks.Controls;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace ArgoBooks.IndiaScreens;

/// <summary>P7 to P11, T1 to T3, I1 and I2: payslips, payroll filings, TDS, TCS and income tax.</summary>
internal sealed class PayrollFilingsAndTaxGroup : IScreenGroup
{
    public void Register(ScreenList screens)
    {
        screens.AddDocument("P7-payslip", "Vikas More's December payslip (Form V)", context =>
            context.SavePdfAsync(IndiaPayslipPdfRenderer.Render(context.Sample.VikasPayslip(), TranslationProvider())));

        screens.AddDocument("P7-payslip-tds", "Priya Kulkarni's December payslip, with her tax for the year", context =>
            context.SavePdfAsync(IndiaPayslipPdfRenderer.Render(context.Sample.PriyaPayslip(), TranslationProvider())));

        screens.Add("P8-record-payments", "Record what you paid after December's pay run", context =>
        {
            ShowPayrollPage(context, "IndiaPayRunsPage", "PayRuns");
            context.AddModals(new IndiaRemittanceModal { DataContext = context.Sample });
            context.Sample.IsPayDuesOpen = true;
        });

        AddFilings(screens, "P9-filings-monthly", "Payroll filings, the monthly PF and ESI files", 0);
        AddFilings(screens, "P9-filings-quarterly", "Payroll filings, Form 138 each quarter", 1);
        AddFilings(screens, "P9-filings-yearly", "Payroll filings, the yearly returns", 2);

        screens.Add("P10-final-settlement", "Final settlement for Amit Shinde", context =>
        {
            ShowPayrollPage(context, "IndiaEmployeesPage", "Employees");
            context.AddModals(new IndiaFinalSettlementModal { DataContext = context.Sample });
            context.Sample.IsFinalSettlementOpen = true;
        });

        AddBonusGratuity(screens, "P11-bonus", "Bonus for 2026-27 so far", 0);
        AddBonusGratuity(screens, "P11-gratuity", "Gratuity if everyone left on 31 December", 1);

        screens.Add("T1-tds-on-bill", "TDS on Shree Ganesh Interiors' December bill", async context =>
        {
            context.ShowAppPage(PageNames.Expenses);
            var expenses = context.Shell.ExpenseModalsViewModel;
            expenses.OpenAddModal();
            expenses.ModalDate = new DateTimeOffset(new DateTime(2026, 12, 22));
            expenses.CounterpartyText = context.Sample.TdsBillSupplier;
            expenses.SelectedPaymentMethod = "Bank Transfer";
            expenses.ModalBillPaid = false;
            var line = expenses.LineItems[0];
            line.ItemText = "Carpentry and fitting, December";
            line.CategoryText = "Contractors";
            line.Quantity = 1;
            line.UnitPrice = 38_000m;
            await context.WaitAsync(500);

            // The card goes under the line items, where the India expense window shows it.
            var lines = context.Window.GetVisualDescendants().OfType<StackPanel>()
                .First(p => p.Name == "LineItemsSection" && p.DataContext == expenses);
            var form = (StackPanel)lines.Parent!;
            var card = new TdsOnBillCard { DataContext = context.Sample };
            form.Children.Insert(form.Children.IndexOf(lines) + 1, card);
            context.OnDone(() => form.Children.Remove(card));
            await context.WaitAsync(300);

            var scroller = card.FindAncestorOfType<ScrollViewer>()!;
            var cardBottom = card.TranslatePoint(new Point(0, card.Bounds.Height), scroller)!.Value.Y;
            scroller.Offset = new Vector(0, Math.Max(0, scroller.Offset.Y + cardBottom + 16 - scroller.Viewport.Height));
        });

        AddTds(screens, "T2-tds-deducted", "TDS window, what was taken this quarter", 0);
        AddTds(screens, "T2-tds-deposits", "TDS window, the monthly deposits", 1);
        AddTds(screens, "T2-tds-returns", "TDS window, Form 140 each quarter", 2);
        AddTds(screens, "T2-tds-certificates", "TDS window, the Form 131 certificates", 3);
        AddTds(screens, "T3-tcs", "TCS on a sale of scrap", 4);

        AddIncomeTax(screens, "I1-tax-summary", "Tax Return Summary, ITR-4 business income", 0, presumptive: true, scrollTo: null);
        AddIncomeTax(screens, "I1-tax-summary-tax", "Tax Return Summary, the tax for the year", 0, presumptive: true, scrollTo: "Financial details at year end");
        AddIncomeTax(screens, "I1-tax-summary-itr3", "Tax Return Summary without the presumptive scheme (ITR-3)", 0, presumptive: false, scrollTo: null);
        AddIncomeTax(screens, "I1-tax-summary-itr3-profit", "Tax Return Summary on ITR-3, the profit and loss", 0, presumptive: false, scrollTo: "Profit and loss");
        AddIncomeTax(screens, "I2-advance-tax", "Advance tax for 2026-27", 2, presumptive: true, scrollTo: null);
    }

    private static void AddFilings(ScreenList screens, string name, string description, int tab) =>
        screens.Add(name, description, context =>
        {
            ShowPayrollPage(context, "IndiaPayRunsPage", "PayRuns");
            context.Sample.PayrollFilingsTab = tab;
            context.AddModals(new IndiaPayrollFilingsModal { DataContext = context.Sample });
            context.Sample.IsPayrollFilingsOpen = true;
        });

    private static void AddBonusGratuity(ScreenList screens, string name, string description, int tab) =>
        screens.Add(name, description, context =>
        {
            ShowPayrollPage(context, "IndiaPayRunsPage", "PayRuns");
            context.Sample.BonusGratuityTab = tab;
            context.AddModals(new IndiaBonusGratuityModal { DataContext = context.Sample });
            context.Sample.IsBonusGratuityOpen = true;
        });

    private static void AddTds(ScreenList screens, string name, string description, int tab) =>
        screens.Add(name, description, context =>
        {
            context.ShowAppPage(PageNames.Suppliers);
            context.Sample.SellsTcsGoods = tab == 4;
            context.Sample.TdsTab = tab;
            context.AddModals(new TdsModal { DataContext = context.Sample });
            context.Sample.IsTdsOpen = true;
        });

    private static void AddIncomeTax(ScreenList screens, string name, string description, int tab, bool presumptive, string? scrollTo) =>
        screens.Add(name, description, async context =>
        {
            context.ShowAppPage("Reports");
            var data = SampleIncomeTax.Company(presumptive);
            context.OnDone(await SampleIncomeTax.UseRatesAsync(data));
            var window = new IndiaTaxSummaryModalViewModel(() => data, () => IndiaSampleViewModel.Today);
            context.AddModals(new IndiaTaxSummaryModal { DataContext = window });
            if (tab == 2)
                window.OpenAdvanceTax();
            else
                window.Open();
            if (scrollTo == null)
                return;
            await context.WaitAsync(600);
            context.ScrollTo(scrollTo);
        });

    // The India pay runs and employees pages belong to the PayrollRuns group, so they are found by name and this group still builds on its own.
    private static void ShowPayrollPage(ScreenContext context, string pageType, string sidebarPage)
    {
        if (typeof(IndiaSampleViewModel).Assembly.GetType($"ArgoBooks.Views.{pageType}") is not { } type)
        {
            context.ShowAppPage(PageNames.Dashboard);
            return;
        }
        var page = (Control)Activator.CreateInstance(type)!;
        page.DataContext = context.Sample;
        context.ShowPage(page, sidebarPage);
    }

    private static ITranslationProvider TranslationProvider() => LanguageServiceTranslationProvider.Instance;
}
