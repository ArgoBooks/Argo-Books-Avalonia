using System.Runtime.CompilerServices;
using ArgoBooks.Mobile.UI.Navigation;
using ArgoBooks.Mobile.UI.Screens;
using ArgoBooks.Shared.Mobile.V2;
using ArgoBooks.Shared.Sync.V2;
using Avalonia.Controls;

namespace ArgoBooks.Mobile.UI.Features.Insights;

/// <summary>The routes and renderer screens for reports, sales tax, mileage and payroll.</summary>
internal static class InsightsModule
{
    [ModuleInitializer]
    internal static void Register()
    {
        RegisterRoutes();
        RegisterScreens();
    }

    private static void RegisterRoutes()
    {
        Routes.Register("reports", _ => new ReportsPage { DataContext = new ReportsViewModel() });
        Routes.Register("reports/profit-loss", r => new ReportTablePage { DataContext = new ReportTableViewModel(ReportKind.ProfitAndLoss, r.Get("period")) });
        Routes.Register("reports/balance-sheet", r => new ReportTablePage { DataContext = new ReportTableViewModel(ReportKind.BalanceSheet, r.Get("period")) });
        Routes.Register("reports/cash-flow", _ => new CashFlowPage { DataContext = new CashFlowViewModel() });
        Routes.Register("reports/spending", r => new BreakdownPage { DataContext = new BreakdownViewModel(BreakdownKind.Spending, r.Get("period")) });
        Routes.Register("reports/sales", r => new BreakdownPage { DataContext = new BreakdownViewModel(BreakdownKind.Sales, r.Get("period")) });
        Routes.Register("reports/receivables", _ => new ReceivablesPage { DataContext = new ReceivablesViewModel() });

        Routes.Register("salestax", _ => new SalesTaxPage { DataContext = new SalesTaxViewModel() });
        Routes.Register("salestax/{registrationId}", r => new SalesTaxDetailPage { DataContext = new SalesTaxDetailViewModel(r.Get("registrationId")) });

        Routes.Register("mileage", _ => new MileagePage { DataContext = new MileageViewModel() });
        Routes.Register("trip/new", r => new NewTripPage { DataContext = new NewTripViewModel(EditedTrip(r)) }, RouteKind.FullScreen);
        Routes.Register("trip/{id}", r => new TripDetailPage { DataContext = new TripDetailViewModel(r.Get("id") ?? string.Empty) });

        Routes.Register("payroll", _ => new PayrollPage { DataContext = new PayrollViewModel() });
        Routes.Register("payrun/{id}", r => new PayRunDetailPage { DataContext = new PayRunDetailViewModel(r.Get("id") ?? string.Empty) });
        Routes.Register("employees", _ => new EmployeesPage { DataContext = new EmployeesViewModel() });
    }

    // A trip waiting on the phone comes in memory, or by its id when the route is opened from a link.
    private static PendingItem? EditedTrip(RouteRequest request)
    {
        if (request.GetParameter<PendingItem>() is { } item)
            return item;
        return (request.Get("edit") ?? request.Get("pending")) is { Length: > 0 } id ? MobileApp.Hub?.Current?.FindPending(id) : null;
    }

    private static void RegisterScreens()
    {
        Screen("reports", "reports", "Reports hub: a tile per report with its headline figure");
        Screen("report-profit-loss", "reports/profit-loss", "Profit and loss for this year from the computer's report table");
        Screen("report-balance-sheet", "reports/balance-sheet", "Balance sheet today");
        Screen("report-cash-flow", "reports/cash-flow", "Cash flow: 12 months chart and the month table");
        Screen("report-spending", "reports/spending", "Spending by category meters");
        Screen("report-sales", "reports/sales", "Sales by customer meters");
        Screen("report-receivables", "reports/receivables", "Who owes you, by age, with the invoices under each");
        ScreenCatalog.Register("report-period", ctx => ctx.Shell(Routes.More, nav =>
        {
            nav.Open("reports/profit-loss");
            if (nav.CurrentPage?.DataContext is ReportTableViewModel vm)
                vm.PickPeriodCommand.Execute(null);
        }), "The period sheet over profit and loss");
        ScreenCatalog.Register("reports-offline", ctx =>
        {
            ctx.Books.SetStatus(Offline(ctx.Books.Status));
            return ctx.Shell(Routes.More, nav => nav.Open("reports"));
        }, "Reports hub while the phone is offline");

        Screen("salestax", "salestax", "A card per sales tax registration");
        ScreenCatalog.Register("salestax-detail", ctx => ctx.Shell(Routes.More, nav =>
            nav.Open(SalesTaxViewModel.RouteFor(ctx.Snapshot.Company.TaxRegistrations.FirstOrDefault()?.Id
                ?? ctx.Snapshot.Figures.SalesTax.FirstOrDefault()?.RegistrationId ?? string.Empty))),
            "One registration with its earlier periods");
        ScreenCatalog.Register("salestax-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Figures.SalesTax.Clear();
            books.Company.TaxRegistrations.Clear();
            ctx.Books.SetSnapshot(books);
            return ctx.Shell(Routes.More, nav => nav.Open("salestax"));
        }, "No sales tax set up");

        ScreenCatalog.Register("mileage", ctx =>
        {
            ctx.Books.WithSamplePending();
            return ctx.Shell(Routes.More, nav => nav.Open("mileage"));
        }, "This year's distance, trips by month and the trips, one waiting to send");
        ScreenCatalog.Register("mileage-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Lists.Trips.Clear();
            ctx.Books.SetSnapshot(books);
            return ctx.Shell(Routes.More, nav => nav.Open("mileage"));
        }, "No trips yet");
        ScreenCatalog.Register("trip-new", ctx => ctx.Shell(Routes.More, nav => nav.Open(Routes.NewTrip)), "Log a trip");
        ScreenCatalog.Register("trip-new-validation", ctx => ctx.Shell(Routes.More, nav =>
        {
            nav.Open(Routes.NewTrip);
            if (nav.CurrentPage?.DataContext is NewTripViewModel vm)
                vm.SaveCommand.Execute(null);
        }), "Log a trip after Save with nothing filled in");
        ScreenCatalog.Register("trip-detail", ctx => ctx.Shell(Routes.More, nav =>
            nav.Open(Routes.Trip(ctx.Snapshot.Lists.Trips.OrderByDescending(t => t.Date).FirstOrDefault()?.Id ?? "none"))),
            "The latest trip");

        Screen("payroll", "payroll", "Pay runs with this year's totals");
        ScreenCatalog.Register("payrun-detail", ctx => ctx.Shell(Routes.More, nav =>
            nav.Open(Routes.PayRun(ctx.Snapshot.Lists.PayRuns.OrderByDescending(r => r.PayDate).FirstOrDefault()?.Id ?? "none"))),
            "The latest pay run's totals");
        Screen("employees", "employees", "Employees: name, role and status");
        ScreenCatalog.Register("payroll-empty", ctx =>
        {
            var books = ctx.CopySnapshot();
            books.Lists.PayRuns.Clear();
            books.Lists.Employees.Clear();
            books.Company.Features.Payroll = false;
            ctx.Books.SetSnapshot(books);
            return ctx.Shell(Routes.More, nav => nav.Open("payroll"));
        }, "A company with no payroll");
    }

    private static void Screen(string name, string route, string description) =>
        ScreenCatalog.Register(name, ctx => ctx.Shell(Routes.More, nav => nav.Open(route)), description);

    private static SyncStatus Offline(SyncStatus status) => new()
    {
        Online = false,
        LastRefreshAt = status.LastRefreshAt?.AddHours(-3),
        LastAttemptAt = status.LastAttemptAt,
        SnapshotGeneratedAt = status.SnapshotGeneratedAt,
        BooksUpdatedAt = status.BooksUpdatedAt?.AddHours(-3),
        ComputerLastSeenAt = status.ComputerLastSeenAt?.AddHours(-3),
        ServerQueueCount = status.ServerQueueCount,
        AsOf = status.AsOf
    };
}
