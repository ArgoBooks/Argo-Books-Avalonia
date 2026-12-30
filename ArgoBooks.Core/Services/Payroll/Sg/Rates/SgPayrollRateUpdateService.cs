using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Sg.Rates;

/// <summary>Fetches a Singapore rate edition from the Argo Books server, so a new year's CPF rates or holidays are a file upload rather than an app release.</summary>
public sealed class SgPayrollRateUpdateService(SgPayrollRateService rates, HttpMessageHandler? handler = null)
    : PayrollEditionUpdateService<SgPayrollRateTable>(rates, "sg", "SG-", handler)
{
    private static bool _updateChecked;

    /// <summary>The wage month's calendar year, since each Singapore edition covers one calendar year.</summary>
    public override string FileIdFor(DateTime wageMonth) => wageMonth.Year.ToString(CultureInfo.InvariantCulture);

    /// <summary>Checks the server once per run of the app for today's edition, and starts reading the editions, both in the background.</summary>
    public static void CheckForUpdateOnce() =>
        new SgPayrollRateUpdateService(SgPayrollRateService.Shared).CheckOnce(ref _updateChecked);
}
