using System.Globalization;
using ArgoBooks.Core.Models.Franchise;
using ArgoBooks.Core.Services.Franchise;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One thing the brand fund paid for, while the year's report is written.</summary>
public partial class BrandFundLine : ObservableObject
{
    [ObservableProperty]
    private string _purpose = string.Empty;

    [ObservableProperty]
    private string _amount = string.Empty;
}

/// <summary>The brand fund's yearly report: what each location paid in from its monthly reports, and what head office spent it on, printed and emailed to every location.</summary>
public partial class BrandFundModalViewModel : ViewModelBase
{
    /// <summary>Raised to save the report as a PDF.</summary>
    public event EventHandler<BrandFundReport>? PdfRequested;

    /// <summary>Raised to email the report to every location.</summary>
    public event EventHandler<BrandFundReport>? SendRequested;

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string? _selectedYear;
    [ObservableProperty] private string _opening = string.Empty;
    [ObservableProperty] private string _collectedText = string.Empty;
    [ObservableProperty] private string _spentText = string.Empty;
    [ObservableProperty] private string _closingText = string.Empty;
    [ObservableProperty] private string _sentText = string.Empty;
    [ObservableProperty] private string _errorText = string.Empty;
    [ObservableProperty] private bool _hasError;

    public List<string> Years { get; private set; } = [];

    public BatchObservableCollection<BrandFundLine> Lines { get; } = [];

    private bool _loading;

    public void Open()
    {
        if (FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData) is not { } books)
            return;
        var last = FranchiseHubViewModel.Today.Year - 1;
        var first = books.Reports.Select(r => r.Report.Month.Year).DefaultIfEmpty(last).Min();
        Years = [.. Enumerable.Range(Math.Min(first, last), Math.Max(1, FranchiseHubViewModel.Today.Year - Math.Min(first, last) + 1)).Reverse()
            .Select(y => y.ToString(CultureInfo.InvariantCulture))];
        OnPropertyChanged(nameof(Years));
        Subtitle = "{0} · what each location paid in and what the fund paid for".TranslateFormat(books.Template.SystemName);
        SelectedYear = null;
        SelectedYear = last.ToString(CultureInfo.InvariantCulture);
        IsOpen = true;
    }

    partial void OnSelectedYearChanged(string? value)
    {
        if (value == null || FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData) is not { } books)
            return;
        var year = int.Parse(value, CultureInfo.InvariantCulture);
        var held = books.BrandFundReports.FirstOrDefault(r => r.Year == year);
        var before = books.BrandFundReports.FirstOrDefault(r => r.Year == year - 1);
        _loading = true;
        Opening = (held?.OpeningBalance ?? (before == null ? 0m : BrandFund.YearOf(books, before).Closing)).ToString("0.00", CultureInfo.CurrentCulture);
        Lines.ReplaceAll((held?.Spending ?? []).Select(s => NewLine(s.Purpose, s.Amount.ToString("0.00", CultureInfo.CurrentCulture))));
        if (Lines.Count == 0)
            AddLine();
        _loading = false;
        SentText = held?.SentAt is { } sent ? "Sent to every location on {0}.".TranslateFormat(Services.DateFormatService.Format(sent)) : string.Empty;
        HasError = false;
        Refresh();
    }

    partial void OnOpeningChanged(string value)
    {
        if (!_loading)
            Refresh();
    }

    private void Refresh()
    {
        if (SelectedYear == null || FranchiseHubViewModel.BooksOf(App.CompanyManager?.CompanyData) is not { } books)
            return;
        var figures = BrandFund.YearOf(books, Draft(out _));
        CollectedText = FranchiseText.Money(figures.Collected);
        SpentText = FranchiseText.Money(figures.Spent);
        ClosingText = FranchiseText.Money(figures.Closing);
    }

    /// <summary>The report as the window holds it, with any line it can't read named.</summary>
    private BrandFundReport Draft(out string? problem)
    {
        problem = null;
        var report = new BrandFundReport { Year = int.Parse(SelectedYear ?? "0", CultureInfo.InvariantCulture) };
        if (decimal.TryParse(Opening, NumberStyles.Number, CultureInfo.CurrentCulture, out var opening))
            report.OpeningBalance = opening;
        else
            problem = "Enter the balance at the start of the year as an amount.".Translate();
        foreach (var line in Lines.Where(l => !string.IsNullOrWhiteSpace(l.Purpose) || !string.IsNullOrWhiteSpace(l.Amount)))
        {
            if (!decimal.TryParse(line.Amount, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount))
            {
                problem ??= "Enter what {0} cost as an amount.".TranslateFormat(line.Purpose.Length > 0 ? line.Purpose : "each line".Translate());
                continue;
            }
            report.Spending.Add(new BrandFundSpending { Purpose = line.Purpose.Trim(), Amount = amount });
        }
        return report;
    }

    private BrandFundLine NewLine(string purpose = "", string amount = "")
    {
        var line = new BrandFundLine { Purpose = purpose, Amount = amount };
        line.PropertyChanged += (_, _) => Refresh();
        return line;
    }

    [RelayCommand]
    private void AddLine() => Lines.Add(NewLine());

    [RelayCommand]
    private void RemoveLine(BrandFundLine? line)
    {
        if (line == null)
            return;
        Lines.Remove(line);
        Refresh();
    }

    /// <summary>Keeps the report in head office's books as one step and returns it, or shows why it can't be kept.</summary>
    private BrandFundReport? Keep()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data?.Franchise == null)
            return null;
        var draft = Draft(out var problem);
        problem ??= BrandFund.Problem(draft)?.Translate();
        if (problem != null)
        {
            ErrorText = problem;
            HasError = true;
            return null;
        }
        HasError = false;
        return Services.FranchiseSteps.Run(data, "Brand fund report for {0}".TranslateFormat(draft.Year), d =>
        {
            var report = BrandFund.ReportFor(d.Franchise!, draft.Year);
            report.OpeningBalance = draft.OpeningBalance;
            report.Spending = draft.Spending;
            return report;
        });
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void SavePdf()
    {
        if (Keep() is { } report)
            PdfRequested?.Invoke(this, report);
    }

    [RelayCommand]
    private void Send()
    {
        if (Keep() is { } report)
            SendRequested?.Invoke(this, report);
    }

    /// <summary>Shows that the report went, once the app has sent it.</summary>
    public void MarkSent(DateTime when) => SentText = "Sent to every location on {0}.".TranslateFormat(Services.DateFormatService.Format(when));
}
