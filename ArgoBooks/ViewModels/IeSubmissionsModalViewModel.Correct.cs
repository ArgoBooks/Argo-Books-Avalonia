using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Ie;
using ArgoBooks.Core.Services.Payroll.Ie;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

public partial class IeSubmissionsModalViewModel
{
    private readonly Func<string, Task<bool>> _copy;

    /// <summary>The choices in the order of <see cref="IeDirector"/>, so the index is the choice.</summary>
    public IReadOnlyList<string> Directors { get; } =
    [
        "Not a director".Translate(), "Proprietary director (owns or controls more than 15%)".Translate(), "Non-proprietary director".Translate(),
    ];

    /// <summary>The payslips of the run being corrected.</summary>
    public ObservableCollection<IeCorrectionLine> CorrectionLines { get; } = [];

    [ObservableProperty]
    private bool _isCorrecting;

    [ObservableProperty]
    private string _correctionTitle = string.Empty;

    /// <summary>Why the correction file can't be made.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCorrectionError))]
    private string _correctionError = string.Empty;

    public bool HasCorrectionError => CorrectionError.Length > 0;

    /// <summary>Opens the Correct form on the run's payslips, as Revenue was told them.</summary>
    private void StartCorrection(PayRun run)
    {
        if (Data is not { } data)
            return;
        Correcting = run;
        CorrectionLines.Clear();
        CorrectionError = string.Empty;
        CorrectionTitle = "Correct the {0} payslips".TranslateFormat(IeFilingText.ShortRun(run));

        if (!IePayrollService.Stands(run))
            CorrectionError = IeCorrections.NotApprovedSentence.Translate();
        else if (IePayrollSubmissionFile.Original(data, run.Id) is not { Status: not (IeSubmissionStatus.FileReady or IeSubmissionStatus.Deleted) })
            CorrectionError = IeCorrections.NotSentSentence.Translate();
        else if (IeCorrections.Waiting(data, run.Id) != null)
            CorrectionError = IeCorrections.CorrectionWaitingSentence.Translate();

        if (CorrectionError.Length == 0)
        {
            Dictionary<string, string> refused = RefusedMessages(data, run);
            foreach (PayRunLine line in run.Lines.Where(l => l.Ie?.Reported != null))
                CorrectionLines.Add(new IeCorrectionLine(line, line.Ie!.Reported!, PrsiText(line.Ie.Prsi), refused.GetValueOrDefault(line.EmployeeId)));
        }

        IsCorrecting = true;
    }

    private static Dictionary<string, string> RefusedMessages(CompanyData data, PayRun run)
    {
        var messages = new Dictionary<string, string>(StringComparer.Ordinal);
        if (IePayrollSubmissionFile.SubmissionsFor(data, run.Id).LastOrDefault(s => s.Status == IeSubmissionStatus.CompletedWithErrors) is not { } refused)
            return messages;
        foreach (IeResponseEntry entry in IeSubmissionResponseImporter.Entries(data, refused))
        {
            if (entry.EmployeeId is { } id && !messages.ContainsKey(id))
                messages[id] = "Revenue: {0} ({1})".TranslateFormat(entry.Message.Description, entry.Message.Code);
        }
        return messages;
    }

    /// <summary>"A1 5" or "AL 1, A0 1": each subclass the payslip reported and its insurable weeks.</summary>
    private static string PrsiText(IePrsiWorking prsi) => string.Join(", ", prsi.Weeks
        .Where(w => w.Subclass.Trim().Length > 0)
        .GroupBy(w => w.Subclass.Trim().ToUpperInvariant())
        .Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Key} {g.Sum(w => w.Weeks)}")));

    private static bool TryPrsi(string text, out List<IePrsiClassWeeks> weeks)
    {
        weeks = [];
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] bits = part.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (bits.Length != 2 || bits[0].Length is < 2 or > 3 || !int.TryParse(bits[1], NumberStyles.None, CultureInfo.InvariantCulture, out int count))
                return false;
            weeks.Add(new IePrsiClassWeeks(bits[0].ToUpperInvariant(), count));
        }
        return weeks.Count > 0;
    }

    [RelayCommand]
    private void CancelCorrection()
    {
        IsCorrecting = false;
        Correcting = null;
        CorrectionLines.Clear();
        CorrectionError = string.Empty;
    }

    /// <summary>Makes the correction file from the form, saves it, and logs it with the employees' own corrected details as one undo step.</summary>
    [RelayCommand]
    private async Task MakeCorrection()
    {
        if (Correcting is not { } run || !_services.Allowed() || Data is not { } data)
            return;
        CorrectionError = string.Empty;
        ClearMessages();

        var corrections = new List<IePayslipCorrection>();
        foreach (IeCorrectionLine line in CorrectionLines)
        {
            if (Corrected(line, out string? problem) is { } correction)
                corrections.Add(correction);
            if (problem != null)
            {
                CorrectionError = problem;
                return;
            }
        }

        IeCorrectionResult result = IeCorrections.Correct(data, run, corrections, Now, IeFilingServices.Version);
        if (result.Stop is { } stop)
        {
            CorrectionError = StopSentence(stop).Translate();
            return;
        }

        IePayrollSubmission file = result.Submission!;
        List<string> problems = [.. IePayrollSubmissionFile.Problems(file).Select(p => IeFilingText.Sentence(IePayrollSubmissionFile.Sentence(p), p.Args))];
        if (problems.Count > 0)
        {
            CorrectionError = string.Join(Environment.NewLine, problems);
            return;
        }

        byte[] bytes = IePayrollSubmissionFile.Bytes(file);
        if (!await Save("Save the correction file".Translate(), file.FileName, bytes))
            return;

        IeFilingChange change = IePayrollSubmissionFile.Record(data, file);
        _madeThisSession[file.SubmissionId] = (file.FileName, bytes);
        List<(IeEmployee Ie, string Ppsn, string EmploymentId, string NewPpsn, string NewEmploymentId)> details = Follow(data, corrections);
        foreach (var d in details)
            (d.Ie.Ppsn, d.Ie.EmploymentId) = (d.NewPpsn, d.NewEmploymentId);

        IsCorrecting = false;
        Correcting = null;
        CorrectionLines.Clear();
        Record("Correct the {0} payslips".TranslateFormat(IeFilingText.ShortRun(run)), [change],
            () =>
            {
                foreach (var d in details)
                    (d.Ie.Ppsn, d.Ie.EmploymentId) = (d.Ppsn, d.EmploymentId);
            },
            () =>
            {
                foreach (var d in details)
                    (d.Ie.Ppsn, d.Ie.EmploymentId) = (d.NewPpsn, d.NewEmploymentId);
            });
    }

    /// <summary>What the form changes for a payslip, or null when it changes nothing; a PRSI entry that can't be read gives a problem.</summary>
    private IePayslipCorrection? Corrected(IeCorrectionLine line, out string? problem)
    {
        problem = null;
        IeReportedDetails reported = line.Reported;
        var correction = new IePayslipCorrection(line.EmployeeId);
        bool changed = false;

        string ppsn = IeIds.Normalize(line.Ppsn);
        if (ppsn != reported.Ppsn)
        {
            correction = correction with { Ppsn = ppsn };
            changed = true;
        }
        string employmentId = line.EmploymentId.Trim();
        if (employmentId != reported.EmploymentId)
        {
            correction = correction with { EmploymentId = employmentId };
            changed = true;
        }
        if (line.StartDate?.Date != reported.StartDate?.Date && line.StartDate is { } start)
        {
            correction = correction with { StartDate = start.Date };
            changed = true;
        }
        if (line.LeaveDate?.Date != reported.LeaveDate?.Date && line.LeaveDate is { } leave)
        {
            correction = correction with { LeaveDate = leave.Date };
            changed = true;
        }
        if (line.DirectorIndex is >= 0 and <= 2 && (IeDirector)line.DirectorIndex != reported.Director)
        {
            correction = correction with { Director = (IeDirector)line.DirectorIndex };
            changed = true;
        }
        if (line.Prsi.Trim() != line.InitialPrsi)
        {
            if (!TryPrsi(line.Prsi, out List<IePrsiClassWeeks> weeks))
            {
                problem = "Write {0}'s PRSI as each subclass and its weeks, such as A1 5 or AL 1, A0 1.".TranslateFormat(line.Name);
                return null;
            }
            correction = correction with { PrsiWeeks = weeks };
            changed = true;
        }
        return changed ? correction : null;
    }

    /// <summary>The employees whose own PPSN or Employment ID differs from the corrected one, so the next pay run reports the corrected details too.</summary>
    private static List<(IeEmployee Ie, string Ppsn, string EmploymentId, string NewPpsn, string NewEmploymentId)> Follow(CompanyData data,
        IEnumerable<IePayslipCorrection> corrections)
    {
        var follow = new List<(IeEmployee, string, string, string, string)>();
        foreach (IePayslipCorrection correction in corrections.Where(c => c.Ppsn != null || c.EmploymentId != null))
        {
            if (data.Employees.FirstOrDefault(e => e.Id == correction.EmployeeId)?.Ie is not { } ie)
                continue;
            string ppsn = correction.Ppsn ?? ie.Ppsn;
            string employmentId = correction.EmploymentId ?? ie.EmploymentId;
            if (ppsn != ie.Ppsn || employmentId != ie.EmploymentId)
                follow.Add((ie, ie.Ppsn, ie.EmploymentId, ppsn, employmentId));
        }
        return follow;
    }

    private static string StopSentence(IeCorrectionStopKind stop) => stop switch
    {
        IeCorrectionStopKind.NotApproved => IeCorrections.NotApprovedSentence,
        IeCorrectionStopKind.NotSent => IeCorrections.NotSentSentence,
        IeCorrectionStopKind.CorrectionWaiting => IeCorrections.CorrectionWaitingSentence,
        _ => IeCorrections.NothingToCorrectSentence,
    };
}
