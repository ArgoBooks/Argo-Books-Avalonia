using System.Collections.ObjectModel;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Enums;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Services.Czech;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>How the accountant keeps the books in POHODA, which decides how expenses are booked.</summary>
public enum PohodaBooks
{
    TaxRecords,
    DoubleEntry
}

public sealed record PohodaBooksOption(PohodaBooks Books, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One kind of record the file can carry, with how many the year has.</summary>
public sealed partial class PohodaPartRow(string name, string pohodaName, int count, Action changed) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The POHODA agenda the records land in, in Czech as the accountant sees it.</summary>
    public string PohodaName { get; } = pohodaName;

    public int Count { get; } = count;

    public string CountText { get; } = count.ToString("N0");

    [ObservableProperty]
    private bool _isIncluded = count > 0;

    partial void OnIsIncludedChanged(bool value) => changed();
}

/// <summary>POHODA export: a Czech business's invoices, expenses, bank movements and contacts for a year, as one XML file its accountant imports into POHODA.</summary>
public partial class PohodaExportModalViewModel : ViewModelBase
{
    private readonly Func<DateTime> _today;
    private bool _loading;

    public PohodaExportModalViewModel() : this(null)
    {
    }

    public PohodaExportModalViewModel(Func<DateTime>? today)
    {
        _today = today ?? (() => DateTime.Today);
    }

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<ExportYearOption> Years { get; } = [];

    [ObservableProperty]
    private ExportYearOption? _selectedYear;

    public IReadOnlyList<PohodaBooksOption> BooksOptions { get; } =
    [
        new(PohodaBooks.TaxRecords, "Tax records (daňová evidence)".Translate()),
        new(PohodaBooks.DoubleEntry, "Double-entry accounts (účetnictví)".Translate())
    ];

    [ObservableProperty]
    private PohodaBooksOption? _selectedBooks;

    public ObservableCollection<PohodaPartRow> Parts { get; } = [];

    [ObservableProperty]
    private bool _isVatPayer;

    [ObservableProperty]
    private string _companyLine = string.Empty;

    [ObservableProperty]
    private string _summaryText = string.Empty;

    [ObservableProperty]
    private string? _noticeMessage;

    public void Open()
    {
        if (App.CompanyManager?.CompanyData is not { } data)
            return;

        _loading = true;
        var today = _today();
        var years = AccountantExportAvailability.FinancialYears(data, today);
        Years.Clear();
        foreach (var option in ExportYearOption.For(data, years))
            Years.Add(option);
        var initial = AccountantExportAvailability.DefaultYear(years, data, today);
        SelectedYear = Years.FirstOrDefault(y => y.YearEnding == initial) ?? Years.FirstOrDefault();
        SelectedBooks ??= BooksOptions[0];
        _loading = false;

        Load(data);
        IsOpen = true;
    }

    partial void OnSelectedYearChanged(ExportYearOption? value)
    {
        if (!_loading && App.CompanyManager?.CompanyData is { } data)
            Load(data);
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    private void Load(CompanyData data)
    {
        Parts.Clear();
        SummaryText = string.Empty;
        IsVatPayer = CzechIds.IsVatPayer(data);

        var ico = data.Settings.Company.Czech?.Ico;
        NoticeMessage = CzechIds.IsIco(ico)
            ? null
            : "Add your IČO in Edit Company first. POHODA only imports the file into the company with the same IČO.".Translate();
        CompanyLine = CzechIds.IsIco(ico)
            ? "For the books of IČO {0}".TranslateFormat(CzechIds.CleanIco(ico))
            : string.Empty;

        if (SelectedYear == null)
            return;
        var (start, end) = FinancialYear.For(data).Ending(SelectedYear.YearEnding);
        bool InYear(DateTime date) => date.Date >= start.Date && date.Date <= end.Date;

        var invoices = data.Invoices.Where(i => i.Status != InvoiceStatus.Draft && InYear(i.IssueDate)).ToList();
        var expenses = data.Expenses.Where(e => InYear(e.Date)).ToList();
        var payments = data.Payments.Count(p => InYear(p.Date));
        var customers = invoices.Select(i => i.CustomerId).Where(id => id.Length > 0);
        var suppliers = expenses.Select(e => e.SupplierId).OfType<string>().Where(id => id.Length > 0);
        var contacts = customers.Concat(suppliers).Distinct().Count();

        Parts.Add(new PohodaPartRow("Invoices you issued".Translate(), "Vydané faktury", invoices.Count, ShowSummary));
        Parts.Add(new PohodaPartRow("Expenses, as received invoices".Translate(), "Přijaté faktury", expenses.Count, ShowSummary));
        Parts.Add(new PohodaPartRow("Payments in and out of the bank".Translate(), "Banka", payments + expenses.Count, ShowSummary));
        Parts.Add(new PohodaPartRow("Customers and suppliers".Translate(), "Adresář", contacts, ShowSummary));
        ShowSummary();
    }

    private void ShowSummary()
    {
        var records = Parts.Where(p => p.IsIncluded).Sum(p => p.Count);
        SummaryText = records == 0
            ? string.Empty
            : "{0} records in one POHODA XML file.".TranslateFormat(records.ToString("N0"));
    }

    [RelayCommand]
    private void Save()
    {
        // The XML writer is built in the next phase, so saving does nothing yet.
    }
}
