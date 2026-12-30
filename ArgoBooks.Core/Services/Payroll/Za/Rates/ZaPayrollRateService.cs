using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Za.Rates;

/// <summary>Supplies the South African rate edition in force on a pay date, from the cache folder first and then the editions built into the app.</summary>
public class ZaPayrollRateService : PayrollEditionService<ZaPayrollRateTable>
{
    public const string EmbeddedPrefix = "ArgoBooks.Core.Resources.Payroll.Za.";

    public const string CacheFolderName = "PayrollZa";

    private static readonly Lazy<ZaPayrollRateService> SharedInstance = new(() => new ZaPayrollRateService());

    /// <param name="embeddedSource">Supplies the built-in editions as name and stream opener; tests pass their own, the app reads the assembly.</param>
    /// <param name="validate">Checks a downloaded or cached edition; tests pass their own, the app uses the validator.</param>
    public ZaPayrollRateService(
        IPlatformService? platformService = null,
        Func<IEnumerable<(string Name, Func<Stream?> Open)>>? embeddedSource = null,
        Func<ZaPayrollRateTable, List<string>>? validate = null)
        : base(EmbeddedPrefix, CacheFolderName, ZaRateFile.File, validate ?? ZaPayrollRateValidator.Problems,
            ZaPayrollRateValidator.CurrentFormatVersion, platformService, embeddedSource)
    {
    }

    /// <summary>The instance the app shares, so a download made by one screen is seen by the others.</summary>
    public static ZaPayrollRateService Shared => SharedInstance.Value;

    protected override List<string> Dropped(ZaPayrollRateTable held, ZaPayrollRateTable table) =>
        ZaPayrollRateValidator.Dropped(held, table);
}
