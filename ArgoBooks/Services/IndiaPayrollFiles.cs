using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>Saves a month's ECR or ESI contribution file, which Premium covers, once everyone in it has the number the file needs.</summary>
public static class IndiaPayrollFiles
{
    public const string UpgradeSource = "india-payroll-file";

    /// <summary>Asks where to save the month's file and writes it.</summary>
    /// <returns>What to tell the owner: where the file went, what to fix first, or null when nothing happened.</returns>
    public static async Task<string?> SaveAsync(CompanyData data, IndiaPayrollReturnKind form, DateTime month, bool hasPremium)
    {
        if (!hasPremium)
        {
            App.OpenUpgradeModal(UpgradeSource);
            return null;
        }

        string monthText = MonthText(month);
        if (form == IndiaPayrollReturnKind.Ecr)
        {
            List<IndiaEcrProblem> problems = IndiaEcrFile.Problems(data, month);
            if (problems.Count > 0)
                return string.Join(" ", problems.Select(ProblemText));
            List<IndiaEcrMember> members = IndiaEcrFile.Members(data, month);
            if (members.Count == 0)
                return "Nobody's pay for {0} owes PF.".TranslateFormat(monthText);
            string name = IndiaEcrFile.FileName(month, data.Settings.Company.IndiaPayroll?.PfEstablishmentCode);
            return await SaveAsync("Save the ECR file".Translate(), name, "txt", "Text file".Translate(), () => IndiaEcrFile.Write(members), "Payroll.EcrFile",
                "Saved {0}. Upload it on the EPFO employer portal under ECR Upload.".TranslateFormat(name));
        }

        List<IndiaEsiProblem> esiProblems = IndiaEsiContributionFile.Problems(data, month);
        if (esiProblems.Count > 0)
            return string.Join(" ", esiProblems.Select(p => "{0} has no 10-digit ESI IP number. Add it in their employee details.".TranslateFormat(p.EmployeeName)));
        List<IndiaEsiMember> insured = IndiaEsiContributionFile.Members(data, month);
        if (insured.Count == 0)
            return "Nobody's pay for {0} owes ESI.".TranslateFormat(monthText);
        string fileName = IndiaEsiContributionFile.FileName(month);
        return await SaveAsync("Save the ESI contribution file".Translate(), fileName, "xls", "Excel 97-2003 workbook".Translate(),
            () => IndiaEsiContributionFile.Write(insured), "Payroll.EsiContributionFile",
            "Saved {0}. Upload it on the ESIC employer portal under Monthly Contributions.".TranslateFormat(fileName));
    }

    public static string ProblemText(IndiaEcrProblem problem) => problem.Issue switch
    {
        IndiaEcrIssue.NoUan => "{0} has no 12-digit UAN. Add it in their employee details.".TranslateFormat(problem.EmployeeName),
        _ => "{0} has half a day without pay, and the ECR counts whole days. Change it in the pay run.".TranslateFormat(problem.EmployeeName),
    };

    /// <summary>A month with its year: December 2026.</summary>
    public static string MonthText(DateTime month) =>
        $"{new DateTime(2000, month.Month, 1).ToString("MMMM", CultureInfo.InvariantCulture).Translate()} {month.Year}";

    private static async Task<string?> SaveAsync(string title, string fileName, string extension, string typeName, Func<byte[]> bytes, string errorContext, string saved)
    {
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return null;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = fileName,
                DefaultExtension = extension,
                FileTypeChoices = [new FilePickerFileType(typeName) { Patterns = [$"*.{extension}"] }],
            });
            if (file == null)
                return null;
            byte[] content = await Task.Run(bytes);
            await File.WriteAllBytesAsync(file.Path.LocalPath, content);
            return saved;
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, errorContext);
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }
}
