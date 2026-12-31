using ArgoBooks.Core.Models.Payroll.Ie.Rates;
using ArgoBooks.Core.Platform;
using ArgoBooks.Core.Services.Payroll.Editions;

namespace ArgoBooks.Core.Services.Payroll.Ie.Rates;

/// <summary>Supplies the Irish rate edition for a pay date, from the cache folder first and then the editions built into the app.</summary>
public class IePayrollRateService : PayrollEditionService<IePayrollRateTable>
{
    public const string EmbeddedPrefix = "ArgoBooks.Core.Resources.Payroll.Ie.";

    public const string CacheFolderName = "PayrollIe";

    private static readonly Lazy<IePayrollRateService> SharedInstance = new(() => new IePayrollRateService());

    private readonly Func<IePayrollRateTable, IePayrollRateTable, List<string>> _dropped;

    /// <param name="embeddedSource">Supplies the built-in editions as name and stream opener; tests pass their own, the app reads the assembly.</param>
    /// <param name="validate">Checks a downloaded or cached edition; tests pass their own, the app uses the validator.</param>
    /// <param name="dropped">Lists what a revision leaves out of the copy it replaces; tests pass their own, the app uses the validator's rule.</param>
    public IePayrollRateService(
        IPlatformService? platformService = null,
        Func<IEnumerable<(string Name, Func<Stream?> Open)>>? embeddedSource = null,
        Func<IePayrollRateTable, List<string>>? validate = null,
        Func<IePayrollRateTable, IePayrollRateTable, List<string>>? dropped = null)
        : base(EmbeddedPrefix, CacheFolderName, IeRateFile.File, validate ?? IePayrollRateValidator.Problems,
            IePayrollRateTable.CurrentFormatVersion, platformService, embeddedSource)
    {
        _dropped = dropped ?? IePayrollRateValidator.Dropped;
    }

    /// <summary>The instance the app shares, so a download made by one screen is seen by the others.</summary>
    public static IePayrollRateService Shared => SharedInstance.Value;

    protected override List<string> Dropped(IePayrollRateTable held, IePayrollRateTable table) => _dropped(held, table);
}
