using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Core.Services.Payroll.Sg;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>The Monthly CPF tab: each wage month's EZPay submission, its preview and typed figures, and marking it as submitted.</summary>
public partial class SgPayrollFilingsModalViewModel
{
    private DateTime? _submittingMonth;

    public ObservableCollection<SgFilingMonthRow> Months { get; } = [];

    public bool HasNoMonths => Months.Count == 0;

    public bool ShowsMonthly => IsMonthlyTab && !IsTypedFiguresOpen;

    [ObservableProperty]
    private bool _isPreviewOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private string _previewTitle = string.Empty;

    public bool HasPreview => PreviewTitle.Length > 0;

    [ObservableProperty]
    private IReadOnlyList<string> _preview = [];

    [RelayCommand]
    private void TogglePreview() => IsPreviewOpen = !IsPreviewOpen;

    private void FillMonthly(CompanyData data, int year)
    {
        Months.Clear();
        List<DateTime> months = [.. data.PayRuns
            .Where(r => r.Status == PayRunStatus.Approved && string.IsNullOrEmpty(r.VoidsPayRunId))
            .SelectMany(r => r.Lines.Where(l => l.Sg != null).Select(l => SgRemittances.WageMonthOf(r, l)))
            .Where(m => m.Year == year)
            .Distinct()
            .OrderDescending()];
        foreach (DateTime month in months)
            Months.Add(Row(data, month));
        OnPropertyChanged(nameof(HasNoMonths));

        // The preview shows the latest month still to submit, since that is the file the owner is about to upload.
        Preview = [];
        PreviewTitle = string.Empty;
        if (months.FirstOrDefault(m => SgEzPayFile.NeedsSubmission(data, m)) is { Year: > 1 } next)
        {
            SgEzPaySubmission submission = SgEzPayFile.For(data, next, CreatedAt());
            if (SgEzPayFile.Problems(submission).Count == 0)
            {
                Preview = [.. SgEzPayFile.Write(submission).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd())];
                PreviewTitle = "Preview {0}'s file".TranslateFormat(next.ToString("MMMM", CultureInfo.InvariantCulture).Translate());
            }
        }
    }

    // The screens and tests fix the day, so the file's creation time is that day's late afternoon rather than the clock's.
    private DateTime CreatedAt() => AsOf is { } day ? day.Date.AddHours(17) : DateTime.Now;

    private SgFilingMonthRow Row(CompanyData data, DateTime month)
    {
        string prefix = month.ToString("yyyy-MM", CultureInfo.InvariantCulture) + "|";
        List<PayrollFiledReturn> submitted = [.. (data.SgPayrollFilings?.Returns ?? [])
            .Where(r => r.Kind == SgFilingKinds.EzPay && r.Key.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(r => r.Key, StringComparer.Ordinal)];
        string text;
        bool ready = SgEzPayFile.NeedsSubmission(data, month);
        bool late = false;
        if (ready)
        {
            DateTime due = SgRemittances.DueOn(month, _rates);
            string day = due.ToString("d MMM", CultureInfo.InvariantCulture);
            late = Today > due.Date;
            text = late ? "File overdue · was due {0}".TranslateFormat(day) : "File ready · due {0}".TranslateFormat(day);
        }
        else if (submitted.Count > 0)
        {
            string on = ShortDate(submitted[^1].FiledOn);
            List<string> codes = [.. submitted.Select(r => r.Key[prefix.Length..])];
            text = codes.Count == 1
                ? "Submitted {0} · advice code {1}".TranslateFormat(on, codes[0])
                : "Submitted {0} · advice codes {1}".TranslateFormat(on, string.Join(", ", codes));
        }
        else
        {
            text = "Nothing to send to CPF Board".Translate();
        }

        return new SgFilingMonthRow(() => DownloadMonthAsync(month), () => OpenTypedFigures(month), () => StartMonthSubmitted(month), () => UnmarkMonthSubmitted(month))
        {
            Month = MonthText(month),
            WageMonth = month,
            Text = text,
            IsReady = ready,
            IsLate = late,
            IsSubmitted = !ready && submitted.Count > 0,
        };
    }

    private async Task DownloadMonthAsync(DateTime month)
    {
        StatusMessage = string.Empty;
        if (Data is not { } data)
            return;
        StatusMessage = await SgPayrollFiles.SaveEzPayAsync(data, month) ?? string.Empty;
    }

    #region Typed figures

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsMonthly), nameof(ShowsTypedFigures))]
    private bool _isTypedFiguresOpen;

    public bool ShowsTypedFigures => IsMonthlyTab && IsTypedFiguresOpen;

    [ObservableProperty]
    private string _typedFiguresTitle = string.Empty;

    public ObservableCollection<SgTypedFiguresLine> TypedFigures { get; } = [];

    [ObservableProperty]
    private string _foreignSdlLine = string.Empty;

    [ObservableProperty]
    private string _communityChestLine = string.Empty;

    private void OpenTypedFigures(DateTime month)
    {
        if (Data is not { } data)
            return;

        SgTypedFigures figures = SgEzPayTypedFigures.For(data, month);
        TypedFigures.Clear();
        foreach (SgTypedFiguresRow row in figures.Rows)
        {
            TypedFigures.Add(new SgTypedFiguresLine(SgIds.Mask(row.AccountNumber), row.Name, Amount(row.Ow), Amount(row.Aw), row.Fund ?? string.Empty,
                row.Fund == null ? string.Empty : Amount(row.FundAmount), Amount(row.Cpf)));
        }

        TypedFiguresTitle = "Typed figures for {0}".TranslateFormat(MonthText(month));
        ForeignSdlLine = "SDL for your foreign employees: {0}".TranslateFormat(Dollars(figures.ForeignSdl));
        CommunityChestLine = "Community Chest: {0}".TranslateFormat(Dollars(figures.CommunityChest));
        StatusMessage = string.Empty;
        IsTypedFiguresOpen = true;
    }

    [RelayCommand]
    private void CloseTypedFigures()
    {
        IsTypedFiguresOpen = false;
        TypedFigures.Clear();
    }

    #endregion

    #region Marking a submission

    [ObservableProperty]
    private bool _isMarkingMonthSubmitted;

    [ObservableProperty]
    private string _markingMonthTitle = string.Empty;

    [ObservableProperty]
    private DateTimeOffset? _monthSubmittedOn;

    [ObservableProperty]
    private string _adviceCode = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMonthSubmittedError))]
    private string? _monthSubmittedError;

    public bool HasMonthSubmittedError => !string.IsNullOrEmpty(MonthSubmittedError);

    private void StartMonthSubmitted(DateTime month)
    {
        if (Data is not { } data)
            return;

        _submittingMonth = month;
        MarkingMonthTitle = "Mark {0}'s CPF submission as submitted".TranslateFormat(MonthText(month));
        MonthSubmittedOn = new DateTimeOffset(Today);
        AdviceCode = SgEzPayFile.For(data, month, CreatedAt()).AdviceCode;
        MonthSubmittedError = null;
        IsMarkingMonthSubmitted = true;
    }

    [RelayCommand]
    private void SaveMonthSubmitted()
    {
        MonthSubmittedError = null;
        if (_submittingMonth is not { } month || Data is not { } data)
            return;

        string code = AdviceCode.Trim();
        string key = $"{month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}|{code}";
        if (MonthSubmittedOn is not { } submittedOn)
            MonthSubmittedError = "Choose the day you submitted.".Translate();
        else if (submittedOn.Date > Today)
            MonthSubmittedError = "The day you submitted can't be after today.".Translate();
        else if (code.Length != 2 || !code.All(char.IsAsciiDigit) || code == "00")
            MonthSubmittedError = "The advice code is the two digits EZPay shows, such as 01.".Translate();
        else if (data.SgPayrollFilings?.Returns.Any(r => r.Kind == SgFilingKinds.EzPay && r.Key == key) == true)
            MonthSubmittedError = "Advice code {0} is already marked for {1}.".TranslateFormat(code, MonthText(month));
        if (MonthSubmittedError != null || MonthSubmittedOn is not { } day)
            return;

        Change(MarkingMonthTitle, d => (d.SgPayrollFilings ??= new SgPayrollFilingRecords()).Returns.Add(new PayrollFiledReturn
        {
            Kind = SgFilingKinds.EzPay,
            Key = key,
            FiledOn = day.Date,
        }));
        CancelMonthSubmitted();
    }

    private void UnmarkMonthSubmitted(DateTime month)
    {
        string prefix = month.ToString("yyyy-MM", CultureInfo.InvariantCulture) + "|";
        Change("Undo the CPF submission for {0}".TranslateFormat(MonthText(month)), data =>
        {
            if (data.SgPayrollFilings?.Returns
                    .Where(r => r.Kind == SgFilingKinds.EzPay && r.Key.StartsWith(prefix, StringComparison.Ordinal))
                    .MaxBy(r => r.Key, StringComparer.Ordinal) is { } last)
                data.SgPayrollFilings.Returns.Remove(last);
        });
    }

    [RelayCommand]
    private void CancelMonthSubmitted()
    {
        IsMarkingMonthSubmitted = false;
        _submittingMonth = null;
        MonthSubmittedError = null;
    }

    #endregion
}

/// <summary>A wage month on the Monthly CPF tab: where its EZPay submission stands, and its buttons.</summary>
public sealed partial class SgFilingMonthRow(Func<Task> download, Action typedFigures, Action markSubmitted, Action unmarkSubmitted) : ObservableObject
{
    public required string Month { get; init; }

    public DateTime WageMonth { get; init; }

    public required string Text { get; init; }

    public bool IsReady { get; init; }

    public bool IsLate { get; init; }

    public bool IsSubmitted { get; init; }

    public bool IsEmpty => !IsReady && !IsSubmitted;

    [RelayCommand]
    private Task Download() => download();

    [RelayCommand]
    private void TypedFigures() => typedFigures();

    [RelayCommand]
    private void MarkSubmitted() => markSubmitted();

    [RelayCommand]
    private void UnmarkSubmitted() => unmarkSubmitted();
}

/// <summary>One row to type into CPF EZPay Web, with the CPF account number masked as every on-screen table shows it.</summary>
public sealed record SgTypedFiguresLine(string Account, string Name, string Ow, string Aw, string Fund, string FundAmount, string Cpf);
