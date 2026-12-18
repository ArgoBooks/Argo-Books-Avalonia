using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One state's employer accounts on the Payroll setup window.</summary>
public partial class UsStateAccountRow : ObservableObject
{
    private readonly Action _changed;

    public UsStateAccountRow(string state, UsStateAccount? saved, Action changed)
    {
        _changed = changed;
        State = state;
        StateName = UsStates.Name(state);
        HasIncomeTax = UsStateForms.For(state).HasIncomeTax;
        _withholdingAccountNumber = saved?.WithholdingAccountNumber ?? string.Empty;
        _unemploymentAccountNumber = saved?.UnemploymentAccountNumber ?? string.Empty;
        _unemploymentRate = saved?.UnemploymentRate is { } rate
            ? (rate * 100m).ToString("0.####", CultureInfo.InvariantCulture)
            : string.Empty;
        _frequencyIndex = (int)(saved?.DepositFrequency ?? UsDepositFrequency.Monthly);
    }

    public string State { get; }

    public string StateName { get; }

    public bool HasIncomeTax { get; }

    public IReadOnlyList<string> Frequencies { get; } =
        ["Semiweekly".Translate(), "Monthly".Translate(), "Quarterly".Translate(), "Annually".Translate()];

    [ObservableProperty]
    private string _withholdingAccountNumber;

    [ObservableProperty]
    private string _unemploymentAccountNumber;

    /// <summary>The rate as a percent, such as 2.7.</summary>
    [ObservableProperty]
    private string _unemploymentRate;

    [ObservableProperty]
    private int _frequencyIndex;

    partial void OnUnemploymentRateChanged(string value) => _changed();

    public UsDepositFrequency DepositFrequency => (UsDepositFrequency)Math.Clamp(FrequencyIndex, 0, 3);

    /// <summary>The rate as a fraction, or null when empty; false when the text is not a percent from 0 to 100.</summary>
    public bool TryGetRate(out decimal? rate)
    {
        rate = null;
        string text = (UnemploymentRate ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal percent)
            && !decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out percent))
        {
            return false;
        }

        if (percent < 0m || percent > 100m)
        {
            return false;
        }

        rate = percent / 100m;
        return true;
    }
}

/// <summary>One local tax collector's account number on the Payroll setup window.</summary>
public partial class UsLocalAccountRow : ObservableObject
{
    public UsLocalAccountRow(string collectorId, string collectorName, string accountNumber)
    {
        CollectorId = collectorId;
        CollectorName = collectorName;
        _accountNumber = accountNumber;
    }

    public string CollectorId { get; }

    public string CollectorName { get; }

    [ObservableProperty]
    private string _accountNumber;
}

/// <summary>The window for the employer's US payroll accounts: EIN, IRS deposits, state accounts and local accounts.</summary>
public partial class UsPayrollSetupModalViewModel : ObservableObject
{
    private readonly IUsLocalAreaSource _areas;

    public UsPayrollSetupModalViewModel(IUsLocalAreaSource? areas = null)
    {
        _areas = areas ?? new EditionLocalAreas(UsPayrollRateService.Shared);
    }

    public ObservableCollection<UsStateAccountRow> StateRows { get; } = [];

    public ObservableCollection<UsLocalAccountRow> LocalRows { get; } = [];

    public IReadOnlyList<string> IrsSchedules { get; } = ["Monthly".Translate(), "Semiweekly".Translate()];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MissingForPayRun))]
    [NotifyPropertyChangedFor(nameof(HasMissing))]
    private string _ein = string.Empty;

    [ObservableProperty]
    private int _irsScheduleIndex;

    [ObservableProperty]
    private bool _filesForm944;

    [ObservableProperty]
    private string _error = string.Empty;

    /// <summary>What still has to be filled in before the first pay run.</summary>
    public IReadOnlyList<string> MissingForPayRun
    {
        get
        {
            var missing = new List<string>();
            if (Digits(Ein).Length != 9)
            {
                missing.Add("Employer identification number (EIN)".Translate());
            }

            foreach (UsStateAccountRow row in StateRows)
            {
                if (string.IsNullOrWhiteSpace(row.UnemploymentRate))
                {
                    missing.Add($"{row.StateName} {"unemployment rate".Translate()}");
                }
            }

            return missing;
        }
    }

    public bool HasMissing => MissingForPayRun.Count > 0;

    public bool HasStateRows => StateRows.Count > 0;

    public bool HasLocalRows => LocalRows.Count > 0;

    private static string Digits(string? text) => new((text ?? string.Empty).Where(char.IsAsciiDigit).ToArray());

    private static string FormatEin(string? text)
    {
        string digits = Digits(text);
        return digits.Length == 9 ? $"{digits[..2]}-{digits[2..]}" : (text ?? string.Empty).Trim();
    }

    private void RefreshMissing()
    {
        OnPropertyChanged(nameof(MissingForPayRun));
        OnPropertyChanged(nameof(HasMissing));
    }

    /// <summary>Opens the window, with a row for every state and local collector the current employees need.</summary>
    public void Open()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        CompanyInfo company = data.Settings.Company;
        UsPayrollSetup? setup = company.UsPayroll;

        Ein = FormatEin(company.Ein);
        IrsScheduleIndex = setup?.IrsDepositSchedule == UsIrsDepositSchedule.Semiweekly ? 1 : 0;
        FilesForm944 = setup?.FilesForm944 ?? false;
        Error = string.Empty;

        var active = data.Employees.Where(e => !e.IsArchived).ToList();

        StateRows.Clear();
        foreach (string state in active
                     .Select(e => (e.Province ?? string.Empty).Trim().ToUpperInvariant())
                     .Where(p => p.Length > 0)
                     .Distinct()
                     .OrderBy(UsStates.Name, StringComparer.OrdinalIgnoreCase))
        {
            UsStateAccount? saved = setup?.States.FirstOrDefault(s => s.State == state);
            StateRows.Add(new UsStateAccountRow(state, saved, RefreshMissing));
        }

        LocalRows.Clear();
        var collectors = new Dictionary<string, UsLocalArea>();
        foreach (var employee in active)
        {
            IEnumerable<string> ids = employee.Us == null
                ? []
                : employee.Us.WorkLocalAreaIds.Concat(employee.Us.HomeLocalAreaIds);
            foreach (string id in ids)
            {
                UsLocalArea? area = _areas.Find(id);
                if (area != null)
                {
                    collectors.TryAdd(area.CollectorId, area);
                }
            }
        }

        foreach (UsLocalArea area in collectors.Values.OrderBy(a => a.CollectorName, StringComparer.OrdinalIgnoreCase))
        {
            string number = setup?.LocalAccounts.FirstOrDefault(a => a.CollectorId == area.CollectorId)?.AccountNumber
                            ?? string.Empty;
            LocalRows.Add(new UsLocalAccountRow(area.CollectorId, area.CollectorName, number));
        }

        OnPropertyChanged(nameof(HasStateRows));
        OnPropertyChanged(nameof(HasLocalRows));
        RefreshMissing();
        IsOpen = true;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void Save()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        string ein = Digits(Ein);
        if (ein.Length != 0 && ein.Length != 9)
        {
            Error = "Enter the EIN as 9 digits, such as 12-3456789.".Translate();
            return;
        }

        foreach (UsStateAccountRow row in StateRows)
        {
            if (!row.TryGetRate(out _))
            {
                Error = $"{row.StateName}: {"enter an unemployment rate from 0 to 100.".Translate()}";
                return;
            }
        }

        Error = string.Empty;

        CompanyInfo company = data.Settings.Company;
        string? oldEin = company.Ein;
        UsPayrollSetup? oldSetup = company.UsPayroll;
        string? oldSetupJson = oldSetup == null ? null : JsonSerializer.Serialize(oldSetup);

        UsPayrollSetup setup = oldSetupJson == null
            ? new UsPayrollSetup()
            : JsonSerializer.Deserialize<UsPayrollSetup>(oldSetupJson) ?? new UsPayrollSetup();

        setup.IrsDepositSchedule = IrsScheduleIndex == 1 ? UsIrsDepositSchedule.Semiweekly : UsIrsDepositSchedule.Monthly;
        setup.FilesForm944 = FilesForm944;

        // Accounts for states and collectors nobody works in now stay in the model, so they come back when someone works there again.
        foreach (UsStateAccountRow row in StateRows)
        {
            row.TryGetRate(out decimal? rate);
            UsStateAccount? account = setup.States.FirstOrDefault(s => s.State == row.State);
            if (account == null)
            {
                account = new UsStateAccount { State = row.State };
                setup.States.Add(account);
            }

            account.WithholdingAccountNumber = (row.WithholdingAccountNumber ?? string.Empty).Trim();
            account.UnemploymentAccountNumber = (row.UnemploymentAccountNumber ?? string.Empty).Trim();
            account.UnemploymentRate = rate;
            account.DepositFrequency = row.DepositFrequency;
        }

        foreach (UsLocalAccountRow row in LocalRows)
        {
            UsLocalAccount? account = setup.LocalAccounts.FirstOrDefault(a => a.CollectorId == row.CollectorId);
            if (account == null)
            {
                account = new UsLocalAccount { CollectorId = row.CollectorId };
                setup.LocalAccounts.Add(account);
            }

            account.CollectorName = row.CollectorName;
            account.AccountNumber = (row.AccountNumber ?? string.Empty).Trim();
        }

        string? newEin = ein.Length == 0 ? null : ein;
        string newSetupJson = JsonSerializer.Serialize(setup);

        company.UsPayroll = setup;
        company.Ein = newEin;

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change payroll setup".Translate(),
            () =>
            {
                company.UsPayroll = oldSetupJson == null ? null : JsonSerializer.Deserialize<UsPayrollSetup>(oldSetupJson);
                company.Ein = oldEin;
                App.CompanyManager?.MarkAsChanged();
            },
            () =>
            {
                company.UsPayroll = JsonSerializer.Deserialize<UsPayrollSetup>(newSetupJson);
                company.Ein = newEin;
                App.CompanyManager?.MarkAsChanged();
            }));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
    }
}
