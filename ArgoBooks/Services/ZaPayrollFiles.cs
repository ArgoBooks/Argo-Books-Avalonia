using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Models.Payroll.Za.Rates;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Core.Services.Payroll.Za.Rates;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>One file a South African payroll window saves, made only once the owner has picked where it goes.</summary>
/// <param name="InFolder">The name is the one the receiver requires, so the owner picks a folder rather than a name.</param>
/// <param name="Saved">What to tell the owner once it is written.</param>
internal sealed record ZaFileToSave(string Title, string FileName, string Extension, string TypeName, Func<byte[]> Bytes, string ErrorContext, string Saved, bool InFolder);

/// <summary>Saves the South African payroll files and PDFs, each of which needs Premium with payroll.</summary>
public static class ZaPayrollFiles
{
    internal static Func<bool> HasPayroll = () => App.HasPayrollFeatures;

    internal static Action OpenUpgrade = App.OpenPayrollUpgrade;

    internal static Func<ZaFileToSave, Task<string?>> Save = SaveWithPickerAsync;

    internal static Func<DateTime, ZaPayrollRateTable?> EditionFor = ZaPayrollRateService.Shared.GetForDate;

    /// <summary>Asks for a folder and writes the month's UIF declaration file under the name the Department of Employment and Labour requires.</summary>
    /// <param name="replace">Uses the number of the file already sent for the month, so it replaces that one; otherwise the next number.</param>
    /// <returns>What to tell the owner, or null when nothing happened.</returns>
    public static async Task<string?> SaveUifFileAsync(CompanyData data, DateTime month, bool test, bool replace)
    {
        if (!Allowed())
            return null;

        string? reference = data.Settings.Company.ZaPayroll?.LabourUifReference;
        if (!ZaIdNumbers.IsValidLabourUifReference(reference ?? string.Empty))
            return "Add the business's Department of Labour UIF reference in payroll setup.".Translate();

        (string name, byte[] bytes) = ZaUifDeclarationFile.Write(data, month, UifFileNumber(data, month, replace), test);
        return await Save(new ZaFileToSave("Save the UIF declaration file".Translate(), name, string.Empty, "UIF declaration file".Translate(),
            () => bytes, "Payroll.ZaUifFile", "Saved {0}. Email it to declarations@labour.gov.za with the subject \"Declaration\", or upload the same figures on uFiling.".TranslateFormat(name), true));
    }

    /// <summary>Asks where to save the reconciliation's e@syFile import file and writes it, once nothing is missing from a certificate.</summary>
    public static async Task<string?> SaveEasyFileAsync(CompanyData data, int taxYear, string period, bool test)
    {
        if (!Allowed())
            return null;

        if (Certificates(data, taxYear, period) is not { } certificates)
            return NoRatesText(taxYear);
        if (certificates.Count == 0)
            return "Nobody was paid in this reconciliation period.".Translate();
        List<string> missing = MissingText(certificates);
        if (missing.Count > 0)
            return string.Join(" ", missing);

        string company = CompanyName(data);
        string year = taxYear.ToString(CultureInfo.InvariantCulture);
        string name = period == ZaCertificates.InterimPeriod ? "{0} EMP501 {1} interim.csv".TranslateFormat(company, year) : "{0} EMP501 {1} annual.csv".TranslateFormat(company, year);
        return await Save(new ZaFileToSave("Save the e@syFile file".Translate(), FileSafe(name), "csv", "CSV file".Translate(),
            () => ZaEasyFileWriter.Write(data, certificates, taxYear, period, test), "Payroll.ZaEasyFile",
            "Saved {0}. Import it into e@syFile Employer, check it there, then submit.".TranslateFormat(FileSafe(name)), false));
    }

    /// <summary>Asks where to save the certificates as one PDF, a page each, and writes it.</summary>
    /// <param name="copy">Prints "Copy" on year-end certificates until the annual EMP501 is submitted.</param>
    public static async Task<string?> SaveCertificatesPdfAsync(CompanyData data, IReadOnlyList<ZaCertificate> certificates, bool copy)
    {
        if (!Allowed() || certificates.Count == 0)
            return null;

        string company = CompanyName(data);
        string year = certificates[0].TaxYear.ToString(CultureInfo.InvariantCulture);
        string name = certificates.Count == 1
            ? $"{company} {KindName(certificates[0].Kind)} {PersonName(data, certificates[0].EmployeeId)} {year}.pdf"
            : "{0} tax certificates {1}.pdf".TranslateFormat(company, year);
        return await SavePdf("Save the tax certificates".Translate(), name, () => ZaIrp5PdfRenderer.Render(certificates, copy, data, LanguageServiceTranslationProvider.Instance),
            "Payroll.ZaCertificatesPdf");
    }

    /// <summary>Records a leaver's final certificate as issued before saving it, so the number it prints is never given to anyone else.</summary>
    public static async Task<string?> SaveLeaverCertificateAsync(CompanyData data, Employee employee, ZaPayrollRateTable edition)
    {
        if (!Allowed())
            return null;

        ZaCertificate certificate = ZaCertificates.ForLeaver(data, employee, edition);
        ZaCertificates.Issue(data, [certificate], DateTime.Today);
        App.CompanyManager?.MarkAsChanged();
        return await SaveCertificatesPdfAsync(data, [certificate], copy: false);
    }

    /// <summary>Asks where to save the assessment year's Return of Earnings figures and writes them.</summary>
    /// <param name="year">The assessment year, named by the year it ends.</param>
    public static async Task<string?> SaveCoidaPdfAsync(CompanyData data, int year)
    {
        if (!Allowed())
            return null;

        if (EditionFor(ZaTaxYear.End(year)) is not { } edition)
            return NoRatesText(year);

        ZaCoidaReturn figures = ZaCoida.Return(data, year, edition, DateTime.Today);
        string name = "{0} COIDA Return of Earnings {1}.pdf".TranslateFormat(CompanyName(data), ZaTaxYear.Label(year));
        return await SavePdf("Save the Return of Earnings figures".Translate(), name, () => ZaCoidaPdfRenderer.Render(figures, data, LanguageServiceTranslationProvider.Instance),
            "Payroll.ZaCoidaPdf");
    }

    /// <summary>Asks where to save a leaver's UI-19 and writes it.</summary>
    public static async Task<string?> SaveUi19Async(CompanyData data, Employee employee)
    {
        if (!Allowed())
            return null;

        string name = "{0} UI-19 {1}.pdf".TranslateFormat(CompanyName(data), employee.Name);
        return await SavePdf("Save the UI-19".Translate(), name, () => ZaUi19PdfRenderer.Render(ZaUi19.For(data, employee), LanguageServiceTranslationProvider.Instance),
            "Payroll.ZaUi19Pdf");
    }

    /// <summary>Asks where to save a leaver's certificate of service and writes it.</summary>
    /// <param name="withReason">The employee asked for the reason they left to be on it.</param>
    public static async Task<string?> SaveServiceCertificateAsync(CompanyData data, Employee employee, bool withReason)
    {
        if (!Allowed())
            return null;

        string name = "{0} certificate of service {1}.pdf".TranslateFormat(CompanyName(data), employee.Name);
        return await SavePdf("Save the certificate of service".Translate(), name,
            () => ZaServiceCertificatePdfRenderer.Render(ZaServiceCertificate.For(data, employee, withReason), LanguageServiceTranslationProvider.Instance),
            "Payroll.ZaServiceCertificatePdf");
    }

    #region What the windows share

    /// <summary>The month's UIF declaration marked as sent, with the file name as its reference, or null.</summary>
    public static PayrollFiledReturn? SentUif(CompanyData data, DateTime month) =>
        data.ZaPayrollFilings?.Returns.FirstOrDefault(r => r.Kind == ZaReturnKinds.Uif && r.Key == ZaEmp201.Key(month));

    /// <summary>The number after the dot of the file to write: the sent file's to replace it, else the next unused one.</summary>
    public static int UifFileNumber(CompanyData data, DateTime month, bool replace)
    {
        if (replace && NumberOf(SentUif(data, month)?.Reference) is { } sent)
            return sent;
        return Math.Max(1, data.ZaPayrollFilings?.NextUifFile ?? 1);
    }

    /// <summary>The number after the dot of a UIF file name such as 02648757.010.</summary>
    public static int? NumberOf(string? fileName) =>
        fileName is { } name && name.LastIndexOf('.') is var dot and >= 0
        && int.TryParse(name[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;

    /// <summary>The reconciliation's certificates, or null when there are no rates for the period's end.</summary>
    public static IReadOnlyList<ZaCertificate>? Certificates(CompanyData data, int taxYear, string period)
    {
        DateTime end = period == ZaCertificates.InterimPeriod ? new DateTime(taxYear - 1, 8, 31) : ZaTaxYear.End(taxYear);
        return EditionFor(end) is { } edition ? ZaCertificates.Build(data, taxYear, period, edition) : null;
    }

    /// <summary>Every sentence of what the certificates still need, each named once.</summary>
    public static List<string> MissingText(IEnumerable<ZaCertificate> certificates) =>
        certificates
            .SelectMany(c => ZaCertificates.Missing(c).Select(m => m.TranslateFormat($"{c.FirstNames} {c.Surname}".Trim())))
            .Distinct()
            .ToList();

    public static string KindName(ZaCertificateKind kind) => kind == ZaCertificateKind.It3a ? "IT3(a)" : "IRP5";

    #endregion

    private static bool Allowed()
    {
        if (HasPayroll())
            return true;
        OpenUpgrade();
        return false;
    }

    private static string NoRatesText(int taxYear) =>
        "Argo Books doesn't have the South African payroll rates for {0}.".TranslateFormat(ZaTaxYear.Label(taxYear));

    private static string CompanyName(CompanyData data) =>
        string.IsNullOrWhiteSpace(data.Settings.Company.Name) ? "Company".Translate() : data.Settings.Company.Name.Trim();

    private static string PersonName(CompanyData data, string employeeId) =>
        data.Employees.FirstOrDefault(e => e.Id == employeeId)?.Name ?? string.Empty;

    private static string FileSafe(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));

    private static Task<string?> SavePdf(string title, string name, Func<byte[]> bytes, string errorContext) =>
        Save(new ZaFileToSave(title, FileSafe(name), "pdf", "PDF document".Translate(), bytes, errorContext, "Saved {0}.".TranslateFormat(FileSafe(name)), false));

    private static async Task<string?> SaveWithPickerAsync(ZaFileToSave request)
    {
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return null;
        try
        {
            string path;
            if (request.InFolder)
            {
                IReadOnlyList<IStorageFolder> folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = request.Title,
                    AllowMultiple = false,
                });
                if (folders.Count == 0 || folders[0].TryGetLocalPath() is not { } folder)
                    return null;
                path = Path.Combine(folder, request.FileName);
            }
            else
            {
                var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = request.Title,
                    SuggestedFileName = request.FileName,
                    DefaultExtension = request.Extension,
                    FileTypeChoices = [new FilePickerFileType(request.TypeName) { Patterns = [$"*.{request.Extension}"] }],
                });
                if (file == null)
                    return null;
                path = file.Path.LocalPath;
            }

            byte[] content = await Task.Run(request.Bytes);
            await File.WriteAllBytesAsync(path, content);
            return request.Saved;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, request.ErrorContext);
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }
}
