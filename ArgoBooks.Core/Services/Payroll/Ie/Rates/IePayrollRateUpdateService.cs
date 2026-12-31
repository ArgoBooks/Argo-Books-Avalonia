using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Ie.Rates;

/// <summary>Fetches an Irish rate edition from the Argo Books server, so a Budget's new rates or a corrected figure are a file upload rather than an app release.</summary>
public sealed class IePayrollRateUpdateService(IePayrollRateService rates, HttpMessageHandler? handler = null)
    : PayrollEditionUpdateService<IePayrollRateTable>(rates, "ie", "IE-", handler)
{
    private static bool _updateChecked;

    /// <summary>The pay date's calendar year, since the Irish tax year is the calendar year and each edition covers one.</summary>
    public override string FileIdFor(DateTime payDate) => payDate.Year.ToString(CultureInfo.InvariantCulture);

    /// <summary>Checks the server once per run of the app for today's edition, and starts reading the editions, both in the background.</summary>
    public static void CheckForUpdateOnce() =>
        new IePayrollRateUpdateService(IePayrollRateService.Shared).CheckOnce(ref _updateChecked);
}
