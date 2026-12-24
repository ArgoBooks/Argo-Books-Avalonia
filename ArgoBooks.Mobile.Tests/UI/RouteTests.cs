using System.Reflection;
using ArgoBooks.Mobile.UI;
using ArgoBooks.Mobile.UI.Features.Capture;
using ArgoBooks.Mobile.UI.Features.Insights;
using ArgoBooks.Mobile.UI.Features.Invoices;
using ArgoBooks.Mobile.UI.Features.More;
using ArgoBooks.Mobile.UI.Features.Transactions;
using ArgoBooks.Mobile.UI.Navigation;
using Xunit;

namespace ArgoBooks.Mobile.Tests.UI;

public class RouteTests
{
    private static readonly string[] Opened =
    [
        "reports", "reports/profit-loss", "reports/balance-sheet", "reports/cash-flow", "reports/spending", "reports/sales",
        "reports/receivables", "salestax", "salestax/gst", "mileage", "payroll", "employees", "activity",
        "invoices?filter=outstanding", "transactions?segment=in", "transactions?segment=out",
        "capture/drafts?open=d-1", "capture/scan?attachTo=t-1&kind=revenue", "transaction/new?kind=expense&prefill=p-1",
        "transaction/new?kind=revenue&edit=p-1", "trip/new?edit=p-1", "invoice/new?edit=p-1",
    ];

    [Fact]
    public void EveryRouteAFeatureOpensIsRegistered()
    {
        var routes = ConstantRoutes().Concat(Opened).Concat(
        [
            Routes.Transaction("t-1"), Routes.Pending("p-1"), Routes.Invoice("i-1"), Routes.Customer("c-1"), Routes.Supplier("s-1"),
            Routes.Product("pr-1"), Routes.Quote("q-1"), Routes.Trip("tr-1"), Routes.PayRun("pay-1"),
            CaptureRoutes.Draft("d-1"), CaptureRoutes.ScanFor("t-1", revenue: false),
            InvoiceRoutes.Payment("i-1"), InvoiceRoutes.Payment("i-1", "p-1"), InvoiceRoutes.Reminder("i-1"), InvoiceRoutes.New("c-1"), InvoiceRoutes.Edit("p-1"),
            BreakdownViewModel.CategoryRoute("Office supplies", "this-month"),
        ]).ToList();

        var missing = routes.Where(r => !Routes.IsRegistered(r)).ToList();

        Assert.True(missing.Count == 0, "Not registered: " + string.Join(", ", missing));
    }

    // Every route constant in the app: Routes, each feature's *Routes class, and the *Route constants on modules and pages.
    private static IEnumerable<string> ConstantRoutes() =>
        typeof(MobileApp).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string)
                    && (t == typeof(Routes) || t.Name.EndsWith("Routes", StringComparison.Ordinal) || f.Name.EndsWith("Route", StringComparison.Ordinal) || f.Name.EndsWith("Pattern", StringComparison.Ordinal))))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Where(v => !v.StartsWith("http", StringComparison.Ordinal))
            .Select(v => System.Text.RegularExpressions.Regex.Replace(v, "\\{[^}]+\\}", "x"));
}
