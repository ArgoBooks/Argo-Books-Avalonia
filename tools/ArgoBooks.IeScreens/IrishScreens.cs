using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie.Rates;
using ArgoBooks.Modals;
using ArgoBooks.Services;
using ArgoBooks.ViewModels;
using Avalonia.Controls;
using static ArgoBooks.IeScreens.SampleIePayroll;
using Corrib = ArgoBooks.Tests.Services.Payroll.Ie.IeSampleCompany;

namespace ArgoBooks.IeScreens;

/// <summary>The Irish payroll design's screens IE1 to IE13, drawn by the app's own pages and windows as of Friday 29 January 2027.</summary>
internal static class IrishScreens
{
    private static IePayrollRateService Rates => IePayrollRateService.Shared;

    private static Func<DateTime> Clock(DateTime now) => () => now;

    public static void Register(ScreenList list)
    {
        list.Add("01-pay-runs-page", "IE1 Pay Runs page", context => ShowPayRunsAsync(context));
        list.Add("01b-employees-page", "Employees page", context => ShowEmployeesAsync(context));

        list.Add("02-payroll-setup", "IE2 Payroll setup", context => OpenSetupAsync(context));
        list.Add("02b-payroll-setup-end", "IE2 Payroll setup, scrolled to the end", context => OpenSetupAsync(context, toEnd: true));

        list.Add("03-employee-details", "IE3 Employee window: Details, Siobhán Walsh", context => OpenEmployeeAsync(context, Corrib.SiobhanId, 0));
        list.Add("03b-employee-details-end", "IE3 Employee window: Details, scrolled to the end", context => OpenEmployeeAsync(context, Corrib.SiobhanId, 0, toEnd: true));
        list.Add("03c-employee-pay", "Employee window: Pay, Siobhán Walsh", context => OpenEmployeeAsync(context, Corrib.SiobhanId, 1));
        list.Add("04-employee-tax-and-prsi", "IE4 Employee window: Tax and PRSI, Siobhán Walsh", context => OpenEmployeeAsync(context, Corrib.SiobhanId, 2));
        list.Add("04b-employee-tax-and-prsi-end", "IE4 Employee window: Tax and PRSI, scrolled to the end", context => OpenEmployeeAsync(context, Corrib.SiobhanId, 2, toEnd: true));
        list.Add("05-employee-pension-and-benefits", "IE5 Employee window: Pension and benefits, Aoife Brennan", context => OpenEmployeeAsync(context, Corrib.AoifeId, 3));
        list.Add("05b-employee-pension-and-benefits-end", "IE5 Employee window: Pension and benefits, scrolled to the end", context => OpenEmployeeAsync(context, Corrib.AoifeId, 3, toEnd: true));
        list.Add("05c-employee-earlier-this-year", "Employee window: Earlier this year, Niamh Kelly", context => OpenEmployeeAsync(context, Corrib.NiamhId, 4));

        list.Add("06-rpns", "IE6 Revenue Payroll Notifications", context => OpenRpnsAsync(context));
        list.Add("06b-rpns-end", "IE6 Revenue Payroll Notifications, scrolled to the end", context => OpenRpnsAsync(context, toEnd: true));

        list.Add("07-pay-run-hours", "IE7 Run payroll: January's hours and pay", context => RunJanuaryAsync(context, 2));
        list.Add("08-pay-run-review", "IE8 Run payroll: review, Cian Murphy opened out", context => RunJanuaryAsync(context, 3));
        list.Add("08b-pay-run-review-totals", "IE8 Run payroll: review, scrolled to the totals", context => RunJanuaryAsync(context, 3, toEnd: true));

        list.AddDocument("09-payslip", "IE9 Payslip, Siobhán Walsh, week 5", SavePayslipAsync);

        list.Add("10-submissions", "IE10 Revenue submissions: payroll submissions", context => OpenSubmissionsAsync(context, IeStage.Morning, IeSubmissionsModalViewModel.SubmissionsTab));
        list.Add("10b-submissions-preview", "IE10 Revenue submissions: scrolled to the end of the file's preview", context =>
            OpenSubmissionsAsync(context, IeStage.Morning, IeSubmissionsModalViewModel.SubmissionsTab, toEnd: true));
        list.Add("11-monthly-statement", "IE11 Revenue submissions: January's monthly statement", context =>
            OpenSubmissionsAsync(context, IeStage.AllAccepted, IeSubmissionsModalViewModel.StatementTab));

        list.Add("12-myfuturefund", "IE12 MyFutureFund auto-enrolment", context => OpenMyFutureFundAsync(context, Morning));
        list.Add("12b-myfuturefund-late", "IE12 MyFutureFund at 19:00 with week 5's file not uploaded", context => OpenMyFutureFundAsync(context, Today.AddHours(19)));

        list.Add("13-leaving", "IE13 Leaving, Tomás Byrne", context => OpenLeavingAsync(context));
        list.Add("13b-leaving-end", "IE13 Leaving, scrolled to the end", context => OpenLeavingAsync(context, toEnd: true));

        list.AddDocument("14-register-of-employees", "Register of Employees for 2027", async document =>
            await document.SavePdfAsync(IeRegisterOfEmployees.Pdf(Company(), 2027, LanguageServiceTranslationProvider.Instance)));
    }

    /// <summary>Puts a window on the Pay Runs page and opens it, scrolling it to the end when asked.</summary>
    private static async Task ShowAsync(ScreenContext context, Control window, Action open, bool toEnd)
    {
        context.AddModals(window);
        await context.WaitAsync(100);
        open();
        if (!toEnd)
            return;
        await context.WaitAsync(900);
        context.ScrollToEnd(window);
    }

    private static async Task OpenSetupAsync(ScreenContext context, bool toEnd = false)
    {
        await ShowPayRunsAsync(context);
        var window = new IePayrollSetupModalViewModel(Today);
        await ShowAsync(context, new IePayrollSetupModal { DataContext = window }, window.Open, toEnd);
    }

    private static async Task OpenEmployeeAsync(ScreenContext context, string employeeId, int tab, bool toEnd = false)
    {
        await ShowEmployeesAsync(context);
        var window = new IeEmployeeModalViewModel(Today, Rates);
        await ShowAsync(context, new IeEmployeeModal { DataContext = window }, () =>
        {
            window.OpenEdit(Employee(employeeId));
            window.SelectedTab = tab;
        }, toEnd);
    }

    /// <summary>The RPNs as imported at 08:40, before week 5 is run and Tomás Byrne's final pay archives him.</summary>
    private static async Task OpenRpnsAsync(ScreenContext context, bool toEnd = false)
    {
        await ShowPayRunsAsync(context, IeStage.BeforeWeekFive);
        var window = new IeRpnModalViewModel(Today, Rates, now: Clock(Morning));
        await ShowAsync(context, new IeRpnModal { DataContext = window }, window.Open, toEnd);
    }

    /// <summary>Runs January's monthly payroll in the app's own window up to the step, after week 5's run, with Cian Murphy opened out on the review.</summary>
    private static async Task RunJanuaryAsync(ScreenContext context, int step, bool toEnd = false)
    {
        await ShowPayRunsAsync(context, IeStage.BeforeMonthlyRun);
        var window = new IePayRunModalViewModel(Today, Rates);
        await ShowAsync(context, new IePayRunModal { DataContext = window }, () =>
        {
            window.Open();
            window.SelectedFrequency = window.FrequencyOptions.Single(o => o.Frequency == PayFrequency.Monthly);
            for (var at = 1; at < step; at++)
                window.NextCommand.Execute(null);
            if (step < 3)
                return;
            foreach (var employee in window.ReviewEmployees)
                employee.IsExpanded = employee.Name == "Cian Murphy";
        }, toEnd);
    }

    private static async Task SavePayslipAsync(DocumentContext document)
    {
        var data = Company();
        var week5 = Run(data, PayFrequency.Weekly, Today);
        var line = week5.Lines.Single(l => l.EmployeeId == Corrib.SiobhanId);
        await document.SavePdfAsync(IePayslipPdfRenderer.Render(IePayslips.For(data, week5, line), LanguageServiceTranslationProvider.Instance));
    }

    private static async Task OpenSubmissionsAsync(ScreenContext context, IeStage stage, int tab, bool toEnd = false)
    {
        await ShowPayRunsAsync(context, stage);
        var window = new IeSubmissionsModalViewModel(Today, Rates, now: Clock(Morning));
        await ShowAsync(context, new IeSubmissionsModal { DataContext = window }, () =>
        {
            window.Open(tab);
            window.IsPreviewOpen = true;
        }, toEnd);
    }

    private static async Task OpenMyFutureFundAsync(ScreenContext context, DateTime now)
    {
        await ShowPayRunsAsync(context);
        var window = new IeAutoEnrolmentModalViewModel(Today, Rates, now: Clock(now));
        await ShowAsync(context, new IeAutoEnrolmentModal { DataContext = window }, window.Open, toEnd: false);
    }

    /// <summary>Tomás Byrne's leaving on the morning before week 5 is run, so his final pay can still go into it.</summary>
    private static async Task OpenLeavingAsync(ScreenContext context, bool toEnd = false)
    {
        await ShowPayRunsAsync(context, IeStage.BeforeWeekFive);
        var window = new IeLeavingModalViewModel(Today, Rates, openRun: () => { });
        await ShowAsync(context, new IeLeavingModal { DataContext = window }, () => window.Open(Employee(Corrib.TomasId)), toEnd);
    }
}
