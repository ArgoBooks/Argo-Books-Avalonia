using System.Net;
using System.Reflection;
using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models.Reports;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services;

namespace ArgoBooks.Tests.Services.Invariants;

/// <summary>
/// What the report checks share: a stand-in exchange rate service that answers every date with the same
/// rates, running a report with it in place, and reading the amounts a report prints.
/// </summary>
internal static class ReportHelpers
{
    /// <summary>The USD to CAD rate every date gets, which the random companies' expected figures are worked from.</summary>
    public const decimal UsdToCad = 1.35m;

    public static ExchangeRateService NewRates() =>
        new(new BrowserPlatformService(), new HttpClient(new FixedRateHandler()));

    public sealed class FixedRateHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            const string payload = """{ "success": true, "base": "USD", "rates": { "CAD": 1.35, "EUR": 0.92, "GBP": 0.79, "AUD": 1.52, "MXN": 17.5, "JPY": 150 } }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(payload, Encoding.UTF8, "application/json")
            });
        }
    }

    // The service's static instance has a private setter, and the code under test reads it, so a test swaps it in by reflection.
    public static ExchangeRateService? SetInstance(ExchangeRateService? service)
    {
        var prop = typeof(ExchangeRateService)
            .GetProperty(nameof(ExchangeRateService.Instance), BindingFlags.Public | BindingFlags.Static)!;
        var prior = (ExchangeRateService?)prop.GetValue(null);
        prop.SetValue(null, service);
        return prior;
    }

    public static AccountingTableData Report(CompanyData data, ExchangeRateService rates, AccountingReportType type,
        ReportFilters? filters = null, IncomeComparison comparison = IncomeComparison.None)
    {
        var prior = SetInstance(rates);
        try
        {
            return new AccountingReportDataService(data, filters ?? new ReportFilters()).GetReportData(type, comparison);
        }
        finally
        {
            SetInstance(prior);
        }
    }

    // Formatted amounts show a negative in parentheses.
    public static decimal ParseAmount(string formatted)
    {
        if (string.IsNullOrWhiteSpace(formatted)) return 0m;
        var value = decimal.Parse(new string(formatted.Where(c => char.IsDigit(c) || c == '.').ToArray()),
            System.Globalization.CultureInfo.InvariantCulture);
        return formatted.StartsWith('(') ? -value : value;
    }

    public static decimal Amount(AccountingTableData table, string label, int column = 0) =>
        ParseAmount(table.Rows.Single(r => r.Label == label).Values[column]);

    /// <summary>The amount on a row, or zero when the report leaves the row out because there is nothing to show.</summary>
    public static decimal AmountOrZero(AccountingTableData table, string label, int column = 0) =>
        table.Rows.SingleOrDefault(r => r.Label == label) is { } row ? ParseAmount(row.Values[column]) : 0m;

    public static decimal GrandTotal(AccountingTableData table) =>
        ParseAmount(table.Rows.Single(r => r.RowType == AccountingRowType.GrandTotalRow).Values[0]);
}
