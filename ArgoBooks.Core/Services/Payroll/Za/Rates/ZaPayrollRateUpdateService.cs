using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Za.Rates;

/// <summary>Fetches a South African rate edition from the Argo Books server, so the Budget's new tables are a file upload rather than an app release.</summary>
public sealed class ZaPayrollRateUpdateService(ZaPayrollRateService rates, HttpMessageHandler? handler = null)
    : PayrollEditionUpdateService<ZaPayrollRateTable>(rates, "za", "ZA-", handler)
{
    private static bool _updateChecked;

    /// <summary>The tax year a pay date is in, named by the year it ends: 2027 for 1 March 2026 to 28 February 2027.</summary>
    public override string FileIdFor(DateTime payDate) =>
        (payDate.Month >= 3 ? payDate.Year + 1 : payDate.Year).ToString(CultureInfo.InvariantCulture);

    /// <summary>Checks the server once per run of the app for today's edition, and starts reading the editions, both in the background.</summary>
    public static void CheckForUpdateOnce() =>
        new ZaPayrollRateUpdateService(ZaPayrollRateService.Shared).CheckOnce(ref _updateChecked);
}
