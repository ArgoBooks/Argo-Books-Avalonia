using ArgoBooks.Controls;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Entities;
using ArgoBooks.Core.Models.India;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Transactions;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Core.Services.Tds;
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
        screens.AddDocument("P7-payslip", "Vikas More's December payslip (Form V)", async context =>
            await context.SavePdfAsync(IndiaPayslipPdfRenderer.Render(await SamplePayroll.DecemberPayslipAsync("Vikas More"), TranslationProvider())));

        screens.AddDocument("P7-payslip-tds", "Priya Kulkarni's December payslip, with her tax for the year", async context =>
            await context.SavePdfAsync(IndiaPayslipPdfRenderer.Render(await SamplePayroll.DecemberPayslipAsync("Priya Kulkarni"), TranslationProvider())));

        screens.Add("P8-record-payments", "Record what you paid after December's pay run", async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            var data = App.CompanyManager!.CompanyData!;
            context.OnDone(() => data.IndiaPayrollFilings = null);
            RecordDecemberPayments(data);

            var window = new IndiaRemittanceModalViewModel(() => data, () => IndiaSampleViewModel.Today, () => true, null);
            context.AddModals(new IndiaRemittanceModal { DataContext = window });
            window.Open();
        });

        AddFilings(screens, "P9-filings-monthly", "Payroll filings, the monthly PF and ESI files", 0);
        AddFilings(screens, "P9-filings-monthly-files", "Payroll filings, December's ECR and ESI file previews", 0, scrollToEnd: true);
        AddFilings(screens, "P9-filings-quarterly", "Payroll filings, Form 138 each quarter", 1);
        AddFilings(screens, "P9-filings-yearly", "Payroll filings, the yearly returns", 2);
        AddFilings(screens, "P9-filings-statements", "Payroll filings, the salary and tax statements (Form 130 Part C)", 2, worksheet: 0);
        AddFilings(screens, "P9-filings-pt-return", "Payroll filings, Maharashtra's Professional Tax return worksheet", 2, worksheet: 1);
        AddFilings(screens, "P9-filings-lwf-return", "Payroll filings, Maharashtra's Labour Welfare Fund return worksheet", 2, worksheet: 2);

        screens.AddDocument("P9-salary-statement", "Priya Kulkarni's salary and tax statement (Form 130 Part C)", async context =>
        {
            var data = await SamplePayroll.CompanyAsync();
            var table = IndiaPayrollRateService.Shared.GetForDate(new DateTime(2026, 4, 1))!;
            var priya = data.Employees.Single(e => e.Name == "Priya Kulkarni");
            var statement = IndiaSalaryStatements.Statement(data, priya, table, 2026, IndiaSalaryStatements.MarchPaid(data, 2026));
            await context.SavePdfAsync(IndiaWorksheetPdfRenderer.Render([IndiaSalaryStatements.Worksheet(data, statement, TranslationProvider())]));
        });

        screens.Add("P10-final-settlement", "Final settlement for Amit Shinde", async context =>
        {
            await SamplePayroll.ShowEmployeesAsync(context);
            var window = context.Shell.IndiaFinalSettlementModalViewModel;
            window.AsOf = IndiaSampleViewModel.Today;
            context.OnDone(() => window.AsOf = null);
            window.Open(App.CompanyManager!.CompanyData!.Employees.Single(e => e.Name == "Amit Shinde"));
        });

        screens.AddDocument("P10-settlement-statement", "Amit Shinde's final settlement statement", async context =>
            await context.SavePdfAsync(IndiaSettlementPdfRenderer.Render(await SamplePayroll.SettlementStatementAsync(), TranslationProvider())));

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
        AddTcs(screens, "T3-tcs", "TCS on a sale of scrap", scrollTo: null);
        AddTcs(screens, "T3-tcs-deposits", "TCS deposits, the payment form and the Form 133 certificates", scrollTo: "Record a TCS payment");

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

    /// <summary>P8's December: the year's Professional Tax still owed, and December's TDS and welfare fund paid with section 3's challan and receipt.</summary>
    private static void RecordDecemberPayments(Core.Data.CompanyData data)
    {
        var december = data.PayRuns.Single(r => r.PeriodEnd.Month == 12);
        foreach (var run in data.PayRuns)
        {
            run.IndiaRemittanceExpenseIds?.Remove(IndiaStatutoryCodes.ProfessionalTax("MH"));
        }
        december.IndiaRemittanceExpenseIds?.Remove(IndiaStatutoryCodes.IncomeTax);
        december.IndiaRemittanceExpenseIds?.Remove(IndiaStatutoryCodes.LabourWelfareFund("MH"));

        var owed = IndiaRemittances.ForRuns(data, IndiaPayrollRateService.Shared.GetForDate, IndiaSampleViewModel.Today);
        IndiaRemittances.Record(data, owed.Single(o => o.AgencyId == IndiaStatutoryCodes.IncomeTax && !o.IsPaid),
            new IndiaPaymentDetails(new DateTime(2027, 1, 6), null, "0510308", "00412"));
        IndiaRemittances.Record(data, owed.Single(o => o.AgencyId == IndiaStatutoryCodes.LabourWelfareFund("MH") && !o.IsPaid),
            new IndiaPaymentDetails(new DateTime(2027, 1, 12), "MLWB2601120457"));
    }

    /// <summary>The Payroll filings window on the sample's pay runs, with the PF and ESI uploads, Form 138, welfare fund return and challans the design shows.</summary>
    /// <param name="worksheet">The Yearly tab's card whose worksheet to open, or null for the tab itself.</param>
    /// <param name="scrollToEnd">Whether to scroll down to the file previews under the Monthly tab's table, both opened.</param>
    private static void AddFilings(ScreenList screens, string name, string description, int tab, int? worksheet = null, bool scrollToEnd = false) =>
        screens.Add(name, description, async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            var data = App.CompanyManager!.CompanyData!;
            var postalCode = data.Settings.Company.PostalCode;
            data.Settings.Company.PostalCode = "411004";
            context.OnDone(() =>
            {
                data.IndiaPayrollFilings = null;
                data.Settings.Company.PostalCode = postalCode;
            });
            // The ESI file preview needs an IP number for everybody the sample covers, not only the people the employee window shows.
            foreach (var (person, ip) in new[] { ("Amit Shinde", "3412233445"), ("Meena Gaikwad", "3419988776") })
            {
                if (data.Employees.FirstOrDefault(e => e.Name == person)?.India is { EsiNumber: "" } india)
                    india.EsiNumber = ip;
            }
            IndiaSalaryTdsReturns.MarkFiled(data, 2026, TdsQuarter.Q1, new DateTime(2026, 7, 28), "482915630741206");
            IndiaSalaryTdsReturns.MarkFiled(data, 2026, TdsQuarter.Q2, new DateTime(2026, 10, 27), "482915630988314");
            foreach (var (month, serial) in new[] { (10, "00296"), (11, "00351"), (12, "00412") })
            {
                IndiaSalaryTdsReturns.RecordChallan(data, new IndiaSalaryTdsChallan { Month = new DateTime(2026, month, 1), BsrCode = "0510308", ChallanNumber = serial });
            }
            IndiaStateReturns.MarkFiled(data, IndiaPayrollReturnKind.LabourWelfareFund, "MH|Form A-1|2026-06", new DateTime(2026, 7, 28), "");
            IndiaMonthlyReturns.MarkFiled(data, IndiaPayrollReturnKind.Ecr, new DateTime(2026, 10, 1), new DateTime(2026, 11, 13), null);
            IndiaMonthlyReturns.MarkFiled(data, IndiaPayrollReturnKind.EsiContributions, new DateTime(2026, 10, 1), new DateTime(2026, 11, 13), null);
            IndiaMonthlyReturns.MarkFiled(data, IndiaPayrollReturnKind.Ecr, new DateTime(2026, 11, 1), new DateTime(2026, 12, 12), "2051312000123");
            IndiaMonthlyReturns.MarkFiled(data, IndiaPayrollReturnKind.EsiContributions, new DateTime(2026, 11, 1), new DateTime(2026, 12, 12), "2614532");

            var window = new IndiaPayrollFilingsModalViewModel(() => data, () => IndiaSampleViewModel.Today, () => true, null);
            context.AddModals(new IndiaPayrollFilingsModal { DataContext = window });
            window.Open(tab);
            window.IsEcrPreviewOpen = true;
            if (worksheet is { } index)
                window.YearlyFilings[index].ViewWorksheetCommand.Execute(null);
            if (scrollToEnd)
            {
                window.IsEsiPreviewOpen = true;
                await context.WaitAsync(600);
                context.ScrollTo(window.EcrPreviewTitle);
            }
        });

    private static void AddBonusGratuity(ScreenList screens, string name, string description, int tab) =>
        screens.Add(name, description, async context =>
        {
            await SamplePayroll.ShowPayRunsAsync(context);
            var window = context.Shell.IndiaBonusGratuityModalViewModel;
            window.AsOf = IndiaSampleViewModel.Today;
            context.OnDone(() => window.AsOf = null);
            window.Open(tab);
        });

    /// <summary>The TDS window on the books, with section 3's three bills and the October and December challans.</summary>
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
            context.AddModals(new TdsModal { DataContext = window });
            window.Open();
            window.Tab = tab;
        });

    /// <summary>The TDS window's TCS tab on the books: T3's wood offcuts sold as scrap to Shivneri Scrap Traders on 20 December, and December's TCS paid on 6 January.</summary>
    private static void AddTcs(ScreenList screens, string name, string description, string? scrollTo) =>
        screens.Add(name, description, async context =>
        {
            context.ShowAppPage(PageNames.Suppliers);
            var data = App.CompanyManager!.CompanyData!;
            var company = data.Settings.Company;
            var postalCode = company.PostalCode;
            var sells = company.India!.SellsTcsGoods;
            company.PostalCode = "411004";
            company.India.SellsTcsGoods = true;
            var scrap = new Product
            {
                Id = "PRD-901", Name = "Wood offcuts (scrap)", UnitPrice = 30m, ItemType = "Product",
                India = new ProductIndia { HsnCode = "4401", GstUnit = "KGS", GstRate = 5m, Tcs = TcsGoods.Scrap }
            };
            var shivneri = new Customer
            {
                Id = "CUS-901", Name = "Shivneri Scrap Traders", TaxNumber = "27AAKFS2210G1ZG",
                India = new CustomerIndia { GstStatus = GstStatus.Registered },
                Address = new Address { Street = "Plot 12, Bhosari MIDC", City = "Pune", State = "MH", ZipCode = "411026", Country = "India" }
            };
            data.Products.Add(scrap);
            data.Customers.Add(shivneri);
            data.InvalidateLookupCaches();

            var date = new DateTime(2026, 12, 20);
            var sale = new Invoice
            {
                Id = "INV/26-27/0466", InvoiceNumber = "INV/26-27/0466", CustomerId = shivneri.Id, IssueDate = date, DueDate = date.AddDays(15),
                Status = Core.Enums.InvoiceStatus.Sent, OriginalCurrency = "INR", CreatedAt = date,
                LineItems = [new LineItem { ProductId = scrap.Id, Description = scrap.Name, Quantity = 1_600m, UnitPrice = 30m, TaxCodeId = "IN:cgst-sgst-5", HsnCode = "4401", GstUnit = "KGS", GstRate = 5m }],
                India = new Core.Models.Invoices.InvoiceIndia { Kind = Core.Models.Invoices.IndiaDocumentKind.TaxInvoice, PlaceOfSupply = "27" }
            };
            sale.Subtotal = InvoiceMath.Subtotal(sale.LineItems);
            InvoiceMath.RecomputeCodedTax(sale, new Core.Services.SalesTax.TaxCodeCatalog(data, Core.Services.SalesTax.SalesTaxRulesService.Shared));
            SalesTcs.Apply(data, sale);
            sale.Balance = sale.Total;
            data.Invoices.Add(sale);
            SalesTcsBook.AddDeposit(data, new SupplierTdsDeposit
            {
                Month = new DateTime(2026, 12, 1), PaidOn = new DateTime(2027, 1, 6), Tax = sale.India.TcsTotal, BsrCode = "0510308", ChallanNumber = "00414"
            });
            context.OnDone(() =>
            {
                data.Invoices.Remove(sale);
                data.Products.Remove(scrap);
                data.Customers.Remove(shivneri);
                data.InvalidateLookupCaches();
                data.SupplierTds = null;
                company.India.SellsTcsGoods = sells;
                company.PostalCode = postalCode;
            });

            var window = new SupplierTdsModalViewModel(() => data, () => IndiaSampleViewModel.Today, () => true);
            context.AddModals(new TdsModal { DataContext = window });
            window.Open();
            window.Tab = 4;
            if (scrollTo == null)
                return;
            await context.WaitAsync(600);
            context.ScrollTo(scrollTo);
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

    private static ITranslationProvider TranslationProvider() => LanguageServiceTranslationProvider.Instance;
}
