using ArgoBooks.Core.Models.Payroll.Sg.Rates;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Sg.Rates;

/// <summary>Supplies the Singapore rate edition for a wage month, from the cache folder first and then the editions built into the app.</summary>
public class SgPayrollRateService : PayrollEditionService<SgPayrollRateTable>
{
    public const string EmbeddedPrefix = "ArgoBooks.Core.Resources.Payroll.Sg.";

    public const string CacheFolderName = "PayrollSg";

    private static readonly Lazy<SgPayrollRateService> SharedInstance = new(() => new SgPayrollRateService());

    private readonly Func<SgPayrollRateTable, SgPayrollRateTable, List<string>> _dropped;

    /// <param name="embeddedSource">Supplies the built-in editions as name and stream opener; tests pass their own, the app reads the assembly.</param>
    /// <param name="validate">Checks a downloaded or cached edition; tests pass their own, the app uses the validator.</param>
    /// <param name="dropped">Lists what a revision leaves out of the copy it replaces; tests pass their own, the app uses the validator's rule.</param>
    public SgPayrollRateService(
        IPlatformService? platformService = null,
        Func<IEnumerable<(string Name, Func<Stream?> Open)>>? embeddedSource = null,
        Func<SgPayrollRateTable, List<string>>? validate = null,
        Func<SgPayrollRateTable, SgPayrollRateTable, List<string>>? dropped = null)
        : base(EmbeddedPrefix, CacheFolderName, SgRateFile.File, validate ?? SgPayrollRateValidator.Problems,
            SgPayrollRateTable.CurrentFormatVersion, platformService, embeddedSource)
    {
        _dropped = dropped ?? SgPayrollRateValidator.Dropped;
    }

    /// <summary>The instance the app shares, so a download made by one screen is seen by the others.</summary>
    public static SgPayrollRateService Shared => SharedInstance.Value;

    protected override List<string> Dropped(SgPayrollRateTable held, SgPayrollRateTable table) => _dropped(held, table);
}
