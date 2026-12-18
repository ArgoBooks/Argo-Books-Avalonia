using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>One state program's box on the Payroll setup window: the employee's amount each pay when a private plan sets it, or the employer rate the state assigned.</summary>
public partial class UsProgramSetupRow : ObservableObject
{
    public UsProgramSetupRow(UsProgramRates program, UsStateAccount? saved)
    {
        Code = program.Code;
        Name = program.Name;
        ShowAmount = program.OwnerTyped;
        ShowRate = program.EmployerRateByCompany;
        _amount = saved != null && saved.ProgramAmounts.TryGetValue(program.Code, out decimal amount)
            ? amount.ToString("0.00", CultureInfo.InvariantCulture)
            : string.Empty;
        _rate = saved != null && saved.ProgramEmployerRates.TryGetValue(program.Code, out decimal rate)
            ? (rate * 100m).ToString("0.####", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    public string Code { get; }

    public string Name { get; }

    public bool ShowAmount { get; }

    public bool ShowRate { get; }

    [ObservableProperty]
    private string _amount;

    /// <summary>The rate as a percent, such as 0.5.</summary>
    [ObservableProperty]
    private string _rate;

    /// <summary>The amount, or null when empty; false when the text is not an amount of 0 or more.</summary>
    public bool TryGetAmount(out decimal? amount)
    {
        amount = null;
        if (!ShowAmount)
        {
            return true;
        }

        string text = (Amount ?? string.Empty).Trim().TrimStart('$').Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (!UsStateAccountRow.TryParse(text, out decimal value) || value < 0m)
        {
            return false;
        }

        amount = value;
        return true;
    }

    /// <summary>The rate as a fraction, or null when empty; false when the text is not a percent from 0 to 100.</summary>
    public bool TryGetRate(out decimal? rate)
    {
        rate = null;
        return !ShowRate || UsStateAccountRow.TryGetPercent(Rate, out rate);
    }
}

/// <summary>One state's employer accounts on the Payroll setup window, with the deposit choices and programs the edition gives the state.</summary>
public partial class UsStateAccountRow : ObservableObject
{
    private readonly Action _changed;
    private readonly IReadOnlyList<UsDepositFrequency> _frequencies;

    public UsStateAccountRow(string state, UsStateAccount? saved, Action changed, UsStateRates? rates = null)
    {
        _changed = changed;
        State = state;
        StateName = UsStates.Name(state);
        HasIncomeTax = rates?.HasIncomeTax ?? true;

        // A state with no deposit options in the edition keeps the four common choices, so the row never has none.
        var options = rates?.Deposits.Select(d => d.Frequency).Distinct().ToList() ?? [];
        _frequencies = options.Count > 0
            ? options
            : [UsDepositFrequency.Semiweekly, UsDepositFrequency.Monthly, UsDepositFrequency.Quarterly, UsDepositFrequency.Annually];
        Frequencies = _frequencies.Select(FrequencyName).ToList();

        int index = saved == null ? -1 : IndexOf(_frequencies, saved.DepositFrequency);
        if (index < 0)
        {
            index = IndexOf(_frequencies, UsDepositFrequency.Monthly);
        }

        _frequencyIndex = Math.Max(0, index);

        Programs = (rates?.Programs ?? [])
            .Where(p => p.OwnerTyped || p.EmployerRateByCompany)
            .Select(p => new UsProgramSetupRow(p, saved))
            .ToList();

        _withholdingAccountNumber = saved?.WithholdingAccountNumber ?? string.Empty;
        _unemploymentAccountNumber = saved?.UnemploymentAccountNumber ?? string.Empty;
        decimal? startRate = saved?.UnemploymentRate ?? (rates?.Unemployment.NewEmployerRate is > 0m and var newRate ? newRate : null);
        _unemploymentRate = startRate is { } rate
            ? (rate * 100m).ToString("0.####", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    public string State { get; }

    public string StateName { get; }

    public bool HasIncomeTax { get; }

    public IReadOnlyList<string> Frequencies { get; }

    /// <summary>The programs whose amount or employer rate the owner fills in.</summary>
    public IReadOnlyList<UsProgramSetupRow> Programs { get; }

    public bool HasPrograms => Programs.Count > 0;

    private static int IndexOf(IReadOnlyList<UsDepositFrequency> frequencies, UsDepositFrequency frequency)
    {
        for (int i = 0; i < frequencies.Count; i++)
        {
            if (frequencies[i] == frequency)
            {
                return i;
            }
        }

        return -1;
    }

    private static string FrequencyName(UsDepositFrequency frequency) => frequency switch
    {
        UsDepositFrequency.Semiweekly => "Semiweekly".Translate(),
        UsDepositFrequency.Quarterly => "Quarterly".Translate(),
        UsDepositFrequency.Annually => "Annually".Translate(),
        UsDepositFrequency.Weekly => "Weekly".Translate(),
        UsDepositFrequency.SemiMonthly => "Semi-monthly".Translate(),
        _ => "Monthly".Translate(),
    };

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

    public UsDepositFrequency DepositFrequency => _frequencies[Math.Clamp(FrequencyIndex, 0, _frequencies.Count - 1)];

    /// <summary>The rate as a fraction, or null when empty; false when the text is not a percent from 0 to 100.</summary>
    public bool TryGetRate(out decimal? rate) => TryGetPercent(UnemploymentRate, out rate);

    internal static bool TryParse(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
        || decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);

    /// <summary>A percent such as 2.7 as a fraction, or null when empty; false when the text is not a percent from 0 to 100.</summary>
    internal static bool TryGetPercent(string? percentText, out decimal? rate)
    {
        rate = null;
        string text = (percentText ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (!TryParse(text, out decimal percent) || percent < 0m || percent > 100m)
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
    private readonly UsPayrollRateService _rates;

    public UsPayrollSetupModalViewModel(IUsLocalAreaSource? areas = null, UsPayrollRateService? rates = null)
    {
        _rates = rates ?? UsPayrollRateService.Shared;
        _areas = areas ?? new EditionLocalAreas(_rates);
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

    private static void Store(Dictionary<string, decimal> values, string code, decimal? value)
    {
        if (value is { } set)
        {
            values[code] = set;
        }
        else
        {
            values.Remove(code);
        }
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

        // Setup is for the pay runs to come, so today's edition applies, or the latest one when none covers today.
        var edition = _rates.GetForDate(DateTime.Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault();
        DateTime onDate = edition == null
            ? DateTime.Today
            : DateTime.Today < edition.EffectiveFrom ? edition.EffectiveFrom
            : DateTime.Today > edition.EffectiveTo ? edition.EffectiveTo
            : DateTime.Today;

        StateRows.Clear();
        foreach (string state in active
                     .Select(e => (e.Province ?? string.Empty).Trim().ToUpperInvariant())
                     .Where(p => p.Length > 0)
                     .Distinct()
                     .OrderBy(UsStates.Name, StringComparer.OrdinalIgnoreCase))
        {
            UsStateAccount? saved = setup?.States.FirstOrDefault(s => s.State == state);
            StateRows.Add(new UsStateAccountRow(state, saved, RefreshMissing, edition?.StateFor(state, onDate)));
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

            foreach (UsProgramSetupRow program in row.Programs)
            {
                if (!program.TryGetAmount(out _))
                {
                    Error = $"{row.StateName}, {program.Name}: {"enter an amount of 0 or more.".Translate()}";
                    return;
                }

                if (!program.TryGetRate(out _))
                {
                    Error = $"{row.StateName}, {program.Name}: {"enter a rate from 0 to 100.".Translate()}";
                    return;
                }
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

            foreach (UsProgramSetupRow program in row.Programs)
            {
                program.TryGetAmount(out decimal? amount);
                program.TryGetRate(out decimal? employerRate);
                if (program.ShowAmount)
                {
                    Store(account.ProgramAmounts, program.Code, amount);
                }

                if (program.ShowRate)
                {
                    Store(account.ProgramEmployerRates, program.Code, employerRate);
                }
            }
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
