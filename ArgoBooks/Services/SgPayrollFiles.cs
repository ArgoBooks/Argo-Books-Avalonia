using System.Text;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using Avalonia.Platform.Storage;

namespace ArgoBooks.Services;

/// <summary>Saves Singapore's payroll files: a month's CPF EZPay file, the IRAS IR8A import files, and the IR8A and Appendix 8A forms.</summary>
public static class SgPayrollFiles
{
    /// <summary>Asks where to save the month's next EZPay submission and writes it.</summary>
    /// <returns>What to tell the owner: where the file went, what to fix first, or null when nothing happened.</returns>
    public static async Task<string?> SaveEzPayAsync(CompanyData data, DateTime month)
    {
        if (!App.HasPayrollFeatures)
        {
            App.OpenPayrollUpgrade();
            return null;
        }

        if (!SgEzPayFile.NeedsSubmission(data, month))
            return "Nothing for {0} is waiting to go to CPF Board.".TranslateFormat(MonthText(month));
        SgEzPaySubmission submission = SgEzPayFile.For(data, month, DateTime.Now);
        IReadOnlyList<SgEzPayProblem> problems = SgEzPayFile.Problems(submission);
        if (problems.Count > 0)
            return string.Join(" ", problems.Select(ProblemText).Distinct());

        string name = SgEzPayFile.FileName(submission);
        return await SaveAsync("Save the CPF EZPay file".Translate(), name, "DTL", "CPF EZPay file".Translate(),
            () => Encoding.ASCII.GetBytes(SgEzPayFile.Write(submission)), "Payroll.SgEzPayFile",
            saved => "Saved {0}. Upload it in CPF EZPay with advice code {1}.".TranslateFormat(saved, submission.AdviceCode));
    }

    /// <summary>Asks where to save the first IR8A import file and writes any further parts beside it.</summary>
    public static async Task<string?> SaveIr8aAsync(IReadOnlyList<(string Name, byte[] Bytes)> files)
    {
        if (files.Count == 0)
            return null;
        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return null;
        try
        {
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the IRAS import file".Translate(),
                SuggestedFileName = files[0].Name,
                DefaultExtension = "xlsx",
                FileTypeChoices = [new FilePickerFileType("Excel workbook".Translate()) { Patterns = ["*.xlsx"] }],
            });
            if (file == null)
                return null;
            string first = file.Path.LocalPath;
            await File.WriteAllBytesAsync(first, files[0].Bytes);
            string folder = Path.GetDirectoryName(first) ?? string.Empty;
            foreach ((string name, byte[] bytes) in files.Skip(1))
                await File.WriteAllBytesAsync(Path.Combine(folder, name), bytes);
            return files.Count == 1
                ? "Saved {0}. Upload it on myTax Portal.".TranslateFormat(file.Name)
                : "Saved {0} files in {1}. Upload each one on myTax Portal.".TranslateFormat(files.Count, folder);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, "Payroll.SgIr8aFile");
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }

    /// <summary>Asks where to save a PDF of the IR8A or Appendix 8A forms and writes it.</summary>
    public static Task<string?> SavePdfAsync(string title, string fileName, Func<byte[]> bytes, string errorContext) =>
        SaveAsync(title, fileName, "pdf", "PDF file".Translate(), bytes, errorContext, saved => "Saved {0}.".TranslateFormat(saved));

    public static string ProblemText(SgEzPayProblem problem) => problem.Kind switch
    {
        "csn" => "Add your CPF Submission Number in Payroll setup.".Translate(),
        "advice-code" => "The advice code {0} can't be used. Check the submissions marked for this month.".TranslateFormat(problem.Detail),
        "account" => "{0} needs an NRIC or FIN for CPF. Add it in their employee details.".TranslateFormat(problem.Detail),
        _ => "An amount in the file is below zero. Check the month's pay runs.".Translate(),
    };

    private static string MonthText(DateTime month) => ViewModels.SgRemittanceModalViewModel.MonthText(month);

    private static async Task<string?> SaveAsync(string title, string fileName, string extension, string typeName, Func<byte[]> bytes, string errorContext, Func<string, string> saved)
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
            return saved(file.Name);
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.Export, errorContext);
            return "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
    }
}
