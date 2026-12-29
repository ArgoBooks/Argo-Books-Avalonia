using ArgoBooks.Controls;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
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
            var supplierId = AddContractor(context);
            context.ShowAppPage(PageNames.Expenses);
            var expenses = context.Shell.ExpenseModalsViewModel;
            expenses.OpenAddModal();
            expenses.ModalDate = new DateTimeOffset(new DateTime(2026, 12, 22));
            expenses.SelectedSupplier = expenses.SupplierOptions.First(s => s.Id == supplierId);
            expenses.SelectedPaymentMethod = "Bank Transfer";
            expenses.ModalBillPaid = false;
            var line = expenses.LineItems[0];
            line.ItemText = "Carpentry and fitting, December";
            line.CategoryText = "Contractors";
            line.Quantity = 1;
            line.UnitPrice = 38_000m;
            // Shree Ganesh Interiors isn't registered for GST, so the bill carries none.
            expenses.ModalTaxCodeId = "IN:none";
            await context.WaitAsync(800);

            var card = context.Window.GetVisualDescendants().OfType<TdsOnBillCard>().First(c => c.IsEffectivelyVisible);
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

    /// <summary>Adds Shree Ganesh Interiors and their October and November bills, and December's when asked, to the books for one screen, and returns the supplier's id.</summary>
    private static string AddContractor(ScreenContext context, bool december = false)
    {
        var data = App.CompanyManager!.CompanyData!;
        var ganesh = new Supplier
        {
            Id = "SUP-901",
            Name = context.Sample.TdsBillSupplier,
            India = new SupplierIndia { Pan = IndiaSampleViewModel.Suppliers[5].Pan, DeductTds = true, TdsPayment = TdsPayment.ContractWork }
        };
        data.Suppliers.Add(ganesh);
        data.InvalidateLookupCaches();

        var bills = IndiaSampleViewModel.ContractorBills.Take(december ? 3 : 2).Select((bill, i) => new Expense
        {
            Id = $"PUR-90{i + 1}",
            Date = bill.Date,
            DueDate = bill.Date.AddDays(30),
            PaidDate = bill.Date.AddDays(14),
            SupplierId = ganesh.Id,
            Description = "Carpentry and fitting",
            LineItems = [new LineItem { Description = "Carpentry and fitting", Quantity = 1, UnitPrice = bill.Amount }],
            Amount = bill.Amount,
            Total = bill.Amount,
            OriginalCurrency = "INR",
            CreatedAt = bill.Date
        }).ToList();
        foreach (var bill in bills)
        {
            bill.Tds = SupplierTds.DeductionFor(data, bill);
            data.Expenses.Add(bill);
        }

        context.OnDone(() =>
        {
            foreach (var bill in bills)
                data.Expenses.Remove(bill);
            data.Suppliers.Remove(ganesh);
            data.InvalidateLookupCaches();
        });
        return ganesh.Id;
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

    /// <summary>The TDS window on the books, with section 3's three bills and the October and December challans; the TCS tab shows the sample's sale.</summary>
    private static void AddTds(ScreenList screens, string name, string description, int tab) =>
        screens.Add(name, description, context =>
        {
            context.ShowAppPage(PageNames.Suppliers);
            AddContractor(context, december: true);
            var data = App.CompanyManager!.CompanyData!;
            var postalCode = data.Settings.Company.PostalCode;
            data.Settings.Company.PostalCode = "411004";
            SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit
            {
                Month = new DateTime(2026, 10, 1), PaidOn = new DateTime(2026, 11, 6), Tax = 450m, BsrCode = "0510308", ChallanNumber = "00287"
            });
            SupplierTdsBook.AddDeposit(data, new SupplierTdsDeposit
            {
                Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), Tax = 630m, BsrCode = "0510308", ChallanNumber = "00413"
            });
            context.OnDone(() =>
            {
                data.SupplierTds = null;
                data.Settings.Company.PostalCode = postalCode;
            });

            var window = new SupplierTdsModalViewModel(() => data, () => IndiaSampleViewModel.Today, () => true);
            if (tab == 4)
                window.TcsContent = context.Sample;
            context.AddModals(new TdsModal { DataContext = window });
            window.Open();
            window.Tab = tab;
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
