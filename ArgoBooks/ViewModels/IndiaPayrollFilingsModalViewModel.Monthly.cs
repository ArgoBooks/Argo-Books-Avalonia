using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Monthly tab: each wage month's ECR for EPFO and contribution file for ESIC, and marking them as filed.</summary>
public partial class IndiaPayrollFilingsModalViewModel
{
    private (IndiaPayrollReturnKind Form, DateTime Month)? _filingMonth;

    public ObservableCollection<IndiaFilingMonthRow> FilingMonths { get; } = [];

    public bool HasNoFilingMonths => FilingMonths.Count == 0;

    [ObservableProperty]
    private bool _isEcrPreviewOpen;

    [ObservableProperty]
    private bool _isEsiPreviewOpen;

    [ObservableProperty]
    private IReadOnlyList<string> _ecrPreview = [];

    [ObservableProperty]
    private IReadOnlyList<string> _esiPreview = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviews))]
    private string _ecrPreviewTitle = string.Empty;

    [ObservableProperty]
    private string _esiPreviewTitle = string.Empty;

    public bool HasPreviews => EcrPreviewTitle.Length > 0;

    [ObservableProperty]
    private string _pfHowToFile = string.Empty;

    /// <summary>True until ESIC's template is read on an official page, so the tab asks the owner to compare the file with the portal's.</summary>
    public bool EsiLayoutUnchecked => !IndiaEsiContributionFile.IsLayoutChecked;

    [ObservableProperty]
    private bool _isMarkingMonthFiled;

    [ObservableProperty]
    private string _markingMonthTitle = string.Empty;

    [ObservableProperty]
    private string _monthReferenceLabel = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _monthFiledOn;

    [ObservableProperty]
    private string _monthReference = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMonthFilingError))]
    private string? _monthFilingError;

    public bool HasMonthFilingError => !string.IsNullOrEmpty(MonthFilingError);

    [RelayCommand]
    private void ToggleEcrPreview() => IsEcrPreviewOpen = !IsEcrPreviewOpen;

    [RelayCommand]
    private void ToggleEsiPreview() => IsEsiPreviewOpen = !IsEsiPreviewOpen;

    private void FillMonthly(CompanyData data, int year)
    {
        FilingMonths.Clear();
        List<DateTime> months = IndiaMonthlyReturns.Months(data, new DateTime(year, 4, 1));
        foreach (DateTime month in months)
        {
            IndiaMonthlyReturn? pf = IndiaMonthlyReturns.For(data, IndiaPayrollReturnKind.Ecr, month);
            IndiaMonthlyReturn? esi = IndiaMonthlyReturns.For(data, IndiaPayrollReturnKind.EsiContributions, month);
            FilingMonths.Add(new IndiaFilingMonthRow(Side(pf, IndiaPayrollReturnKind.Ecr, month), Side(esi, IndiaPayrollReturnKind.EsiContributions, month))
            {
                Month = MonthText(month),
            });
        }

        OnPropertyChanged(nameof(HasNoFilingMonths));

        // The previews show the latest month still to file, or the latest month once every one is filed.
        DateTime? shown = months.Cast<DateTime?>().FirstOrDefault(m => IndiaMonthlyReturns.For(data, IndiaPayrollReturnKind.Ecr, m!.Value) is { IsFiled: false }) ?? months.FirstOrDefault();
        if (months.Count == 0 || shown is not { } preview)
        {
            EcrPreview = [];
            EsiPreview = [];
            EcrPreviewTitle = string.Empty;
            EsiPreviewTitle = string.Empty;
            PfHowToFile = string.Empty;
            return;
        }

        string name = IndiaPayText.MonthName(preview.Month);
        EcrPreview = IndiaEcrFile.Members(data, preview).Select(IndiaEcrFile.Line).ToList();
        EsiPreview = IndiaEsiContributionFile.Members(data, preview).Select(IndiaEsiContributionFile.PreviewLine).ToList();
        EcrPreviewTitle = "Preview {0}'s ECR".TranslateFormat(name);
        EsiPreviewTitle = "Preview {0}'s ESI file".TranslateFormat(name);
        PfHowToFile = "On the EPFO employer portal, open Payments › ECR Upload, choose wage month {0}, upload the file, then pay the challan it makes. Enter the TRRN here."
            .TranslateFormat(preview.ToString("MM/yyyy", CultureInfo.InvariantCulture));
    }

    private IndiaFilingSide Side(IndiaMonthlyReturn? ret, IndiaPayrollReturnKind form, DateTime month)
    {
        bool ecr = form == IndiaPayrollReturnKind.Ecr;
        if (ret == null)
            return new IndiaFilingSide("Nothing to file".Translate(), ready: false, filed: false, late: false, () => Task.CompletedTask, () => { });

        string due = ret.Due.ToString("d MMM", CultureInfo.InvariantCulture);
        string text;
        if (ret.IsFiled)
        {
            string filed = DocumentDate(ret.FiledOn!.Value);
            text = ret.Reference is not { Length: > 0 } reference ? "Filed {0}".TranslateFormat(filed)
                : ecr ? "Filed {0} · TRRN {1}".TranslateFormat(filed, reference)
                : "Filed {0} · Challan {1}".TranslateFormat(filed, reference);
        }
        else if (Today > ret.Due)
        {
            text = ecr ? "ECR overdue · was due {0}".TranslateFormat(due) : "Contribution file overdue · was due {0}".TranslateFormat(due);
        }
        else
        {
            text = ecr ? "ECR ready · due {0}".TranslateFormat(due) : "Contribution file ready · due {0}".TranslateFormat(due);
        }

        return new IndiaFilingSide(text, !ret.IsFiled, ret.IsFiled, !ret.IsFiled && Today > ret.Due,
            () => DownloadMonthAsync(form, month), () => StartMonthFiled(form, month), () => UnmarkMonthFiled(form, month))
        {
            DownloadLabel = ecr ? "Download ECR".Translate() : "Download file".Translate(),
            CanMarkNotFiled = ret.Filed != null,
        };
    }

    private async Task DownloadMonthAsync(IndiaPayrollReturnKind form, DateTime month)
    {
        StatusMessage = string.Empty;
        if (_company() is not { } data)
            return;
        StatusMessage = await IndiaPayrollFiles.SaveAsync(data, form, month, _hasPremium()) ?? string.Empty;
    }

    private void StartMonthFiled(IndiaPayrollReturnKind form, DateTime month)
    {
        _filingMonth = (form, month);
        MarkingMonthTitle = form == IndiaPayrollReturnKind.Ecr
            ? "Mark {0}'s ECR as filed".TranslateFormat(MonthText(month))
            : "Mark {0}'s ESI contributions as filed".TranslateFormat(MonthText(month));
        MonthReferenceLabel = form == IndiaPayrollReturnKind.Ecr ? "TRRN".Translate() : "Challan no.".Translate();
        MonthFiledOn = new DateTimeOffset(Today);
        MonthReference = string.Empty;
        MonthFilingError = null;
        IsMarkingMonthFiled = true;
    }

    [RelayCommand]
    private void SaveMonthFiled()
    {
        MonthFilingError = null;
        if (_filingMonth is not { } filing)
            return;
        if (MonthFiledOn is not { } filedOn)
            MonthFilingError = "Choose the day you filed.".Translate();
        else if (filedOn.Date > Today)
            MonthFilingError = "The day you filed can't be after today.".Translate();
        if (MonthFilingError != null || MonthFiledOn is not { } day)
            return;

        string reference = MonthReference;
        Change(MarkingMonthTitle, data => IndiaMonthlyReturns.MarkFiled(data, filing.Form, filing.Month, day.Date, reference));
        CancelMonthFiled();
    }

    private void UnmarkMonthFiled(IndiaPayrollReturnKind form, DateTime month) =>
        Change(form == IndiaPayrollReturnKind.Ecr
                ? "Undo filing of {0}'s ECR".TranslateFormat(MonthText(month))
                : "Undo filing of {0}'s ESI contributions".TranslateFormat(MonthText(month)),
            data => IndiaMonthlyReturns.UnmarkFiled(data, form, month));

    [RelayCommand]
    private void CancelMonthFiled()
    {
        IsMarkingMonthFiled = false;
        _filingMonth = null;
        MonthFilingError = null;
    }
}

/// <summary>One body's half of a month on the Monthly tab: where its return stands, and its buttons.</summary>
public sealed partial class IndiaFilingSide(string text, bool ready, bool filed, bool late, Func<Task> download, Action markFiled, Action? unmarkFiled = null)
    : ObservableObject
{
    public string Text { get; } = text;

    public bool IsReady { get; } = ready;

    public bool IsFiled { get; } = filed;

    public bool IsLate { get; } = late;

    public string DownloadLabel { get; init; } = string.Empty;

    public bool IsEmpty => !IsReady && !IsFiled;

    /// <summary>True when the return carries a filed mark to take away, not when it only counts as filed because the payment was recorded.</summary>
    public bool CanMarkNotFiled { get; init; }

    [RelayCommand]
    private Task Download() => download();

    [RelayCommand]
    private void MarkFiled() => markFiled();

    [RelayCommand]
    private void UnmarkFiled() => unmarkFiled?.Invoke();
}

/// <summary>A wage month on the Monthly tab, with its PF and ESI returns.</summary>
public sealed class IndiaFilingMonthRow(IndiaFilingSide pf, IndiaFilingSide esi)
{
    public required string Month { get; init; }

    public IndiaFilingSide Pf { get; } = pf;

    public IndiaFilingSide Esi { get; } = esi;
}
