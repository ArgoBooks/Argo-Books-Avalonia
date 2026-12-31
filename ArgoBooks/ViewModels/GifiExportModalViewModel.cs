using System.Collections.ObjectModel;
using System.Globalization;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Common;
using ArgoBooks.Core.Models.Telemetry;
using ArgoBooks.Core.Models.Tracking;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.AccountantExports;
using ArgoBooks.Core.Utilities;
using ArgoBooks.Helpers;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Shared.Telemetry;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A financial year in a year picker, named by the year it ends in.</summary>
public sealed record ExportYearOption(int YearEnding, string Label)
{
    public override string ToString() => Label;

    /// <summary>Each year as the owner reads it: the calendar year, or the day it ends on for a year that starts in another month.</summary>
    public static List<ExportYearOption> For(CompanyData data, IEnumerable<int> years)
    {
        var start = FinancialYear.For(data);
        return years.Select(year => new ExportYearOption(year, start.IsJanuary
                ? year.ToString(CultureInfo.InvariantCulture)
                : "Year ending {0}".TranslateFormat(DateFormats.Format(start.Ending(year).End, data.Settings.Localization.DateFormat))))
            .ToList();
    }
}

/// <summary>A GIFI item in a code picker.</summary>
public sealed record GifiCodeOption(string Code, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One account of the books and the GIFI code it is reported under.</summary>
public partial class GifiAccountRow : ObservableObject
{
    private readonly Action<GifiAccountRow> _changed;

    public GifiAccountRow(BookAccount account, string name, string amountText, IReadOnlyList<GifiCodeOption> choices, string code, Action<GifiAccountRow> changed)
    {
        Account = account;
        Name = name;
        AmountText = amountText;
        Choices = choices;
        _selected = choices.FirstOrDefault(c => c.Code == code);
        _changed = changed;
    }

    public BookAccount Account { get; }

    public string Name { get; }

    public string AmountText { get; }

    public IReadOnlyList<GifiCodeOption> Choices { get; }

    [ObservableProperty]
    private GifiCodeOption? _selected;

    partial void OnSelectedChanged(GifiCodeOption? value) => _changed(this);
}

/// <summary>GIFI file: a Canadian corporation's balance sheet and income statement for a year, as the file its T2 tax software imports.</summary>
public partial class GifiExportModalViewModel : ViewModelBase
{
    private GifiYear? _year;
    private bool _loading;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<ExportYearOption> Years { get; } = [];

    [ObservableProperty]
    private ExportYearOption? _selectedYear;

    public ObservableCollection<GifiAccountRow> BalanceSheetRows { get; } = [];

    public ObservableCollection<GifiAccountRow> IncomeRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccounts))]
    private bool _hasFigures;

    public bool HasAccounts => HasFigures && (BalanceSheetRows.Count > 0 || IncomeRows.Count > 0);

    [ObservableProperty]
    private string _totalAssetsText = string.Empty;

    [ObservableProperty]
    private string _totalLiabilitiesText = string.Empty;

    [ObservableProperty]
    private string _totalEquityText = string.Empty;

    [ObservableProperty]
    private string _totalRevenueText = string.Empty;

    [ObservableProperty]
    private string _totalExpensesText = string.Empty;

    [ObservableProperty]
    private string _netIncomeText = string.Empty;

    [ObservableProperty]
    private string? _noticeMessage;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CloseCommand))]
    private bool _isSaving;

    partial void OnSelectedYearChanged(ExportYearOption? value)
    {
        if (!_loading)
            Load();
    }

    public void Open()
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null)
            return;

        _loading = true;
        var years = AccountantExportAvailability.FinancialYears(data, DateTime.Today);
        Years.Clear();
        foreach (var option in ExportYearOption.For(data, years))
            Years.Add(option);
        var initial = AccountantExportAvailability.DefaultYear(years, data, DateTime.Today);
        SelectedYear = Years.FirstOrDefault(y => y.YearEnding == initial) ?? Years.FirstOrDefault();
        _loading = false;

        ErrorMessage = null;
        StatusMessage = null;
        Load();
        IsOpen = true;
    }

    private bool CanRun() => !IsSaving;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private void Close() => IsOpen = false;

    private void Load()
    {
        BalanceSheetRows.Clear();
        IncomeRows.Clear();
        NoticeMessage = null;
        _year = null;

        var data = App.CompanyManager?.CompanyData;
        if (data == null || SelectedYear == null)
        {
            HasFigures = false;
            return;
        }

        _year = GifiExport.Build(data, SelectedYear.YearEnding, data.Settings.AccountantExports?.GifiCodes);
        if (_year == null)
        {
            HasFigures = false;
            NoticeMessage = "Some exchange rates for this year have not downloaded yet. Connect to the internet and open this again.".Translate();
            return;
        }

        var french = LanguageService.Instance.CurrentIsoCode == "fr";
        var balanceChoices = Choices(BookAccountKind.Asset, french);
        var incomeChoices = Choices(BookAccountKind.Revenue, french);
        var cad = CurrencyInfo.GetByCode(GifiExport.Currency);
        foreach (var account in _year.Accounts)
        {
            var balanceSheet = GifiCodes.IsBalanceSheet(account.Kind);
            var row = new GifiAccountRow(account, AccountLabel(account), cad.Format(AmountShown(account)),
                balanceSheet ? balanceChoices : incomeChoices, _year.Statement.CodeByAccount[account.Key], OnCodeChanged);
            (balanceSheet ? BalanceSheetRows : IncomeRows).Add(row);
        }

        HasFigures = true;
        OnPropertyChanged(nameof(HasAccounts));
        if (!HasAccounts)
            NoticeMessage = "Nothing was recorded in this year, so the file would be empty. Choose another year.".Translate();
        ShowTotals();
    }

    /// <summary>A balance the way a statement shows it: what is owned, owed or earned as a positive amount, and an expense as a positive amount too.</summary>
    private static decimal AmountShown(BookAccount account) => account.Kind switch
    {
        BookAccountKind.Liability or BookAccountKind.Equity or BookAccountKind.Revenue => -account.Balance,
        _ => account.Balance
    };

    private static List<GifiCodeOption> Choices(BookAccountKind kind, bool french) =>
        GifiCodes.ChoicesFor(kind).Select(c => new GifiCodeOption(c.Code, $"{c.Code} {c.NameIn(french)}")).ToList();

    private void OnCodeChanged(GifiAccountRow row)
    {
        var data = App.CompanyManager?.CompanyData;
        if (data == null || _year == null || row.Selected == null)
            return;

        var settings = data.Settings.AccountantExports ??= new AccountantExportSettings();
        if (row.Selected.Code == GifiDefaults.CodeFor(row.Account))
            settings.GifiCodes.Remove(row.Account.Key);
        else
            settings.GifiCodes[row.Account.Key] = row.Selected.Code;
        App.CompanyManager?.MarkAsChanged();

        _year = _year with { Statement = GifiStatement.Build(_year.Accounts, settings.GifiCodes) };
        ShowTotals();
    }

    private void ShowTotals()
    {
        if (_year == null)
            return;
        var cad = CurrencyInfo.GetByCode(GifiExport.Currency);
        var statement = _year.Statement;
        TotalAssetsText = cad.Format(statement.TotalAssets);
        TotalLiabilitiesText = cad.Format(statement.TotalLiabilities);
        TotalEquityText = cad.Format(statement.TotalEquity);
        TotalRevenueText = cad.Format(statement.TotalRevenue);
        TotalExpensesText = cad.Format(statement.TotalExpenses);
        NetIncomeText = cad.Format(statement.NetIncome);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task SaveAsync()
    {
        ErrorMessage = null;
        StatusMessage = null;
        var data = App.CompanyManager?.CompanyData;
        if (data == null || _year == null || !HasAccounts)
            return;

        var topLevel = App.DesktopMainWindow;
        if (topLevel?.StorageProvider == null)
            return;

        var company = SafeFileName.Create(App.CompanyManager?.CurrentCompanyName, "Company");
        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save GIFI File".Translate(),
            SuggestedFileName = $"{company} GIFI {SelectedYear?.YearEnding}{GifiFile.Extension}",
            DefaultExtension = "gfi",
            FileTypeChoices = [new FilePickerFileType("GIFI") { Patterns = ["*" + GifiFile.Extension] }]
        });
        if (file == null)
            return;

        IsSaving = true;
        try
        {
            var text = GifiFile.Write(_year.Statement, GifiExport.CompanyOf(data), _year.End, DateTime.Now, AppInfo.VersionNumber);
            var path = file.Path.LocalPath;
            await File.WriteAllBytesAsync(path, GifiFile.Encode(text));
            StatusMessage = "Saved {0}.".TranslateFormat(Path.GetFileName(path));
            _ = App.TelemetryManager?.TrackFeatureAsync(FeatureName.AccountantPackSent, "gifi");
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, ErrorCategory.FileSystem, "GifiExport.Save");
            ErrorMessage = "Could not save the file: {0}".TranslateFormat(ErrorText.For(ex));
        }
        finally
        {
            IsSaving = false;
        }
    }

    private static string AccountLabel(BookAccount account) => account.Key switch
    {
        BookAccountKeys.Cash => "Cash".Translate(),
        BookAccountKeys.Receivables => "Accounts receivable".Translate(),
        BookAccountKeys.Inventory => "Inventory".Translate(),
        BookAccountKeys.FixedAssets => "Property and equipment".Translate(),
        BookAccountKeys.AccumulatedDepreciation => "Accumulated depreciation".Translate(),
        BookAccountKeys.Payables => "Accounts payable".Translate(),
        BookAccountKeys.SalesTaxOwed => "Sales tax owed".Translate(),
        BookAccountKeys.UnregisteredTax => "Tax collected for places you're not registered in".Translate(),
        BookAccountKeys.SecurityDeposits => "Security deposits".Translate(),
        BookAccountKeys.PayrollOwing => "Payroll remittances owing".Translate(),
        BookAccountKeys.TdsOwed => "TDS payable".Translate(),
        BookAccountKeys.TcsOwed => "TCS payable".Translate(),
        BookAccountKeys.Loans => "Loans".Translate(),
        BookAccountKeys.OpeningBalance => "Opening balance".Translate(),
        BookAccountKeys.OwnerContributions => "Owner money in".Translate(),
        BookAccountKeys.OwnerDraws => "Owner money out".Translate(),
        BookAccountKeys.OwnersEquity => "Owner's equity".Translate(),
        BookAccountKeys.RetainedEarnings => "Retained earnings at the start of the year".Translate(),
        BookAccountKeys.Refunds => "Refunds".Translate(),
        BookAccountKeys.SalesTaxKept => "Sales tax kept".Translate(),
        BookAccountKeys.AssetDisposals => "Gain or loss on assets sold".Translate(),
        BookAccountKeys.CostOfGoodsSold => "Cost of goods sold".Translate(),
        BookAccountKeys.Wages => "Wages".Translate(),
        BookAccountKeys.EmployerContributions => "Employer payroll contributions".Translate(),
        BookAccountKeys.Depreciation => "Depreciation".Translate(),
        BookAccountKeys.BadDebts => "Bad debts".Translate(),
        BookAccountKeys.RevenuePrefix => "Sales with no category".Translate(),
        BookAccountKeys.ExpensePrefix => "Expenses with no category".Translate(),
        _ => account.Name
    };
}
