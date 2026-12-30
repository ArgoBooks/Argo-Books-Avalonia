using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models;
using ArgoBooks.Core.Models.Payroll.Us;
using ArgoBooks.Core.Models.Payroll.Us.Rates;
using ArgoBooks.Core.Services.Payroll.Us;
using ArgoBooks.Core.Services.Payroll.Us.Efw2;
using ArgoBooks.Core.Services.Payroll.Us.Local;
using ArgoBooks.Core.Services.Payroll.Us.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using ArgoBooks.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A kind of employer on the Payroll setup window, with the words it is shown in.</summary>
public sealed record UsKindOfEmployerOption(UsKindOfEmployer Kind, string Label);

/// <summary>One state program's boxes on the Payroll setup window: the employee's amount each pay when a private plan sets it, the employer rate the state assigned, or the part of the cost employees pay when the owner chooses it.</summary>
public partial class UsProgramSetupRow : ObservableObject
{
    private readonly Action? _changed;

    /// <param name="companyEmployees">The company's employee count, which decides whether a small-employer exemption applies; null when unknown.</param>
    public UsProgramSetupRow(UsProgramRates program, UsStateAccount? saved, Action? changed = null, int? companyEmployees = null)
    {
        _changed = changed;
        Code = program.Code;
        Name = program.Name;
        ShowAmount = program.OwnerTyped;
        ShowRate = program.EmployerRateByCompany;
        ShowShare = program.EmployeeMaxShare != null && !program.OwnerTyped;
        MaxShare = program.EmployeeMaxShare ?? 0m;

        // A rate the state sets for each company and the edition leaves at zero, such as Massachusetts' EMAC, has no safe default unless the company is too small to owe it.
        RateRequired = program.EmployerRateByCompany && program.EmployerRate == 0m
                       && !(program.EmployerExemptUnder is { } exemptUnder && companyEmployees < exemptUnder);
        ShareLabel = "{0}, part employees pay %".TranslateFormat(program.Name);
        SharePlaceholder = "Up to {0}%".TranslateFormat((MaxShare * 100m).ToString("0.##", CultureInfo.CurrentCulture));

        // With a chosen split the state's rate is the whole contribution, such as Delaware's 0.8%, and employees' part comes out of it.
        bool wholeContribution = ShowRate && ShowShare;
        RatePlaceholder = wholeContribution ? "Total contribution rate %".Translate() : "Your employer rate %".Translate();
        RateNote = wholeContribution
            ? "The whole contribution. Employees can pay up to {0}% of it.".TranslateFormat((MaxShare * 100m).ToString("0.##", CultureInfo.CurrentCulture))
            : string.Empty;
        _amount = saved != null && saved.ProgramAmounts.TryGetValue(program.Code, out decimal amount)
            ? amount.ToString("0.00", CultureInfo.InvariantCulture)
            : string.Empty;
        _rate = saved != null && saved.ProgramEmployerRates.TryGetValue(program.Code, out decimal rate)
            ? (rate * 100m).ToString("0.####", CultureInfo.InvariantCulture)
            : string.Empty;
        _share = saved != null && saved.ProgramEmployeeShares.TryGetValue(program.Code, out decimal share)
            ? (share * 100m).ToString("0.####", CultureInfo.InvariantCulture)
            : program.EmployeeDefaultShare is { } defaultShare
                ? (defaultShare * 100m).ToString("0.####", CultureInfo.InvariantCulture)
                : string.Empty;
    }

    public string Code { get; }

    public string Name { get; }

    public bool ShowAmount { get; }

    public bool ShowRate { get; }

    public bool ShowShare { get; }

    /// <summary>True when a pay run can't start until the owner types the rate, even as 0.</summary>
    public bool RateRequired { get; }

    /// <summary>The largest part of the cost employees may pay, as a fraction.</summary>
    public decimal MaxShare { get; }

    public string ShareLabel { get; }

    public string RatePlaceholder { get; }

    /// <summary>What the rate covers when employees pay part of it, or empty when the employer pays it alone.</summary>
    public string RateNote { get; }

    public bool HasRateNote => RateNote.Length > 0;

    public string SharePlaceholder { get; }

    [ObservableProperty]
    private string _amount;

    /// <summary>The rate as a percent, such as 0.5.</summary>
    [ObservableProperty]
    private string _rate;

    /// <summary>The part of the cost employees pay, as a percent of it, such as 25.</summary>
    [ObservableProperty]
    private string _share;

    [ObservableProperty]
    private string? _amountError;

    [ObservableProperty]
    private string? _rateError;

    [ObservableProperty]
    private string? _shareError;

    partial void OnRateChanged(string value) => _changed?.Invoke();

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

        if (!Behaviors.CurrencyInputBehavior.TryParse(text, out decimal value) || value < 0m)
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

    /// <summary>The employees' part as a fraction of the cost, or null when empty; false when the text is not a percent from 0 to the state's limit.</summary>
    public bool TryGetShare(out decimal? share)
    {
        share = null;
        return !ShowShare || (UsStateAccountRow.TryGetPercent(Share, out share) && (share ?? 0m) <= MaxShare);
    }
}

/// <summary>One state's employer accounts on the Payroll setup window, with the deposit choices and programs the edition gives the state.</summary>
public partial class UsStateAccountRow : ObservableObject
{
    private readonly Action _changed;
    private readonly IReadOnlyList<UsDepositFrequency> _frequencies;

    /// <param name="works">False for a state where employees only live, which needs a withholding account and no unemployment account or programs.</param>
    public UsStateAccountRow(string state, UsStateAccount? saved, Action changed, UsStateRates? rates = null, bool works = true,
        int? companyEmployees = null)
    {
        _changed = changed;
        State = state;
        StateName = UsStates.Name(state);
        HasIncomeTax = rates?.HasIncomeTax ?? true;
        ShowUnemployment = works;

        _frequencies = UsStateDeposits.Choices(rates);
        Frequencies = _frequencies.Select(f => FrequencyName(f, rates)).ToList();
        _frequencyIndex = Math.Max(0, IndexOf(_frequencies, UsStateDeposits.Choose(rates, saved)));

        Programs = (works ? rates?.Programs ?? [] : [])
            .Where(p => p.OwnerTyped || p.EmployerRateByCompany || p.EmployeeMaxShare != null)
            .Select(p => new UsProgramSetupRow(p, saved, changed, companyEmployees))
            .ToList();

        _withholdingAccountNumber = saved?.WithholdingAccountNumber ?? string.Empty;
        _unemploymentAccountNumber = saved?.UnemploymentAccountNumber ?? string.Empty;
        _unemploymentRate = StartRate(saved, rates) is { } rate
            ? (rate * 100m).ToString("0.####", CultureInfo.InvariantCulture)
            : string.Empty;
    }

    /// <summary>The unemployment rate the row starts with: the saved one, or the edition's new-employer rate, or null when neither exists.</summary>
    internal static decimal? StartRate(UsStateAccount? saved, UsStateRates? rates) =>
        saved?.UnemploymentRate ?? (rates?.Unemployment.NewEmployerRate is > 0m and var newRate ? newRate : null);

    public string State { get; }

    public string StateName { get; }

    public bool HasIncomeTax { get; }

    /// <summary>True for a state an employee works in, whose unemployment account and rate the owner fills in.</summary>
    public bool ShowUnemployment { get; }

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

    private static string FrequencyName(UsDepositFrequency frequency, UsStateRates? rates) => frequency switch
    {
        UsDepositFrequency.Semiweekly => "Semiweekly".Translate(),
        UsDepositFrequency.Quarterly => "Quarterly".Translate(),
        UsDepositFrequency.Annually => "Annually".Translate(),
        UsDepositFrequency.Weekly => "Weekly".Translate(),
        UsDepositFrequency.SemiMonthly => "Semi-monthly".Translate(),
        UsDepositFrequency.MonthlyEarly => rates?.Deposits.FirstOrDefault(d => d.Frequency == frequency)?.Due.Day is { } day
            ? "Monthly, due by day {0}".TranslateFormat(day)
            : "Monthly, due earlier".Translate(),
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
    private string? _unemploymentRateError;

    [ObservableProperty]
    private int _frequencyIndex;

    partial void OnUnemploymentRateChanged(string value) => _changed();

    public UsDepositFrequency DepositFrequency => _frequencies[Math.Clamp(FrequencyIndex, 0, _frequencies.Count - 1)];

    /// <summary>The rate as a fraction, or null when empty; false when the text is not a percent from 0 to 100.</summary>
    public bool TryGetRate(out decimal? rate) => TryGetPercent(UnemploymentRate, out rate);

    /// <summary>A percent such as 2.7 as a fraction, or null when empty; false when the text is not a percent from 0 to 100.</summary>
    internal static bool TryGetPercent(string? percentText, out decimal? rate)
    {
        rate = null;
        string text = (percentText ?? string.Empty).Trim().TrimEnd('%').Trim();
        if (text.Length == 0)
        {
            return true;
        }

        if (!NumberCulture.TryParsePercent(text, out decimal percent) || percent < 0m || percent > 100m)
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

    /// <summary>The kinds of employer the W-3 and the SSA file can report, in words an owner knows their business by.</summary>
    public IReadOnlyList<UsKindOfEmployerOption> KindsOfEmployer { get; } =
    [
        new(UsKindOfEmployer.None, "An ordinary business".Translate()),
        new(UsKindOfEmployer.TaxExempt, "A tax-exempt nonprofit, such as a charity, foundation or club".Translate()),
        new(UsKindOfEmployer.StateOrLocalGovernment, "A state or local government, such as a city, county or school district".Translate()),
        new(UsKindOfEmployer.TaxExemptStateOrLocalGovernment, "A state or local government the IRS also lists as a 501(c)(3) charity".Translate()),
        new(UsKindOfEmployer.FederalGovernment, "A federal government agency".Translate()),
    ];

    [ObservableProperty]
    private int _kindOfEmployerIndex;

    [ObservableProperty]
    private string? _einError;

    /// <summary>What still has to be filled in before the first pay run.</summary>
    public IReadOnlyList<string> MissingForPayRun => UsPayrollSetupCheck.Missing(Ein, StateRows);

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
    public void Open(bool thenRunPayroll = false)
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        _thenRunPayroll = thenRunPayroll;
        CompanyInfo company = data.Settings.Company;
        UsPayrollSetup? setup = company.UsPayroll;

        Ein = FormatEin(company.Ein);
        IrsScheduleIndex = setup?.IrsDepositSchedule == UsIrsDepositSchedule.Semiweekly ? 1 : 0;
        FilesForm944 = setup?.FilesForm944 ?? false;
        KindOfEmployerIndex = Math.Max(0, KindsOfEmployer.ToList().FindIndex(k => k.Kind == (setup?.KindOfEmployer ?? UsKindOfEmployer.None)));
        EinError = null;

        var active = data.Employees.Where(e => !e.IsArchived).ToList();

        StateRows.Clear();
        foreach (UsStateAccountRow row in UsPayrollSetupCheck.StateRows(data, _rates, RefreshMissing))
        {
            StateRows.Add(row);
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

    // Set when Run payroll sent the user here, so saving a complete setup carries on into the pay run.
    private bool _thenRunPayroll;

    [RelayCommand]
    private void Close() => IsOpen = false;

    private void ClearErrors()
    {
        EinError = null;
        foreach (UsStateAccountRow row in StateRows)
        {
            row.UnemploymentRateError = null;
            foreach (UsProgramSetupRow program in row.Programs)
            {
                program.AmountError = null;
                program.RateError = null;
                program.ShareError = null;
            }
        }
    }

    [RelayCommand]
    private void Save()
    {
        CompanyData? data = App.CompanyManager?.CompanyData;
        if (data == null)
        {
            return;
        }

        ClearErrors();

        string ein = Digits(Ein);
        if (ein.Length != 0 && ein.Length != 9)
        {
            EinError = "Enter the EIN as 9 digits, such as 12-3456789.".Translate();
            return;
        }

        if (ein.Length != 0 && !Efw2Input.IsValidEin(ein))
        {
            EinError = "An EIN never starts with {0}. Check it against the IRS letter that gave you the number.".TranslateFormat(ein[..2]);
            return;
        }

        foreach (UsStateAccountRow row in StateRows)
        {
            if (row.ShowUnemployment && !row.TryGetRate(out _))
            {
                row.UnemploymentRateError = $"{row.StateName}: {"enter an unemployment rate from 0 to 100.".Translate()}";
                return;
            }

            foreach (UsProgramSetupRow program in row.Programs)
            {
                if (!program.TryGetAmount(out _))
                {
                    program.AmountError = $"{row.StateName}, {program.Name}: {"enter an amount of 0 or more.".Translate()}";
                    return;
                }

                if (!program.TryGetRate(out _))
                {
                    program.RateError = $"{row.StateName}, {program.Name}: {"enter a rate from 0 to 100.".Translate()}";
                    return;
                }

                if (!program.TryGetShare(out _))
                {
                    program.ShareError = "{0}, {1}: enter the part employees pay as a percent from 0 to {2}.".TranslateFormat(
                        row.StateName, program.Name, (program.MaxShare * 100m).ToString("0.##", CultureInfo.CurrentCulture));
                    return;
                }
            }
        }

        CompanyInfo company = data.Settings.Company;
        HistoryValues history = HistoryFields.UsSetup.Capture(company);
        string? oldEin = company.Ein;
        UsPayrollSetup? oldSetup = company.UsPayroll;
        string? oldSetupJson = oldSetup == null ? null : JsonSerializer.Serialize(oldSetup);

        UsPayrollSetup setup = oldSetupJson == null
            ? new UsPayrollSetup()
            : JsonSerializer.Deserialize<UsPayrollSetup>(oldSetupJson) ?? new UsPayrollSetup();

        setup.IrsDepositSchedule = IrsScheduleIndex == 1 ? UsIrsDepositSchedule.Semiweekly : UsIrsDepositSchedule.Monthly;
        setup.FilesForm944 = FilesForm944;
        setup.KindOfEmployer = KindsOfEmployer[Math.Clamp(KindOfEmployerIndex, 0, KindsOfEmployer.Count - 1)].Kind;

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
            account.DepositFrequency = row.DepositFrequency;
            if (row.ShowUnemployment)
            {
                account.UnemploymentAccountNumber = (row.UnemploymentAccountNumber ?? string.Empty).Trim();
                account.UnemploymentRate = rate;
            }

            foreach (UsProgramSetupRow program in row.Programs)
            {
                program.TryGetAmount(out decimal? amount);
                program.TryGetRate(out decimal? employerRate);
                program.TryGetShare(out decimal? share);
                if (program.ShowAmount)
                {
                    Store(account.ProgramAmounts, program.Code, amount);
                }

                if (program.ShowRate)
                {
                    Store(account.ProgramEmployerRates, program.Code, employerRate);
                }

                if (program.ShowShare)
                {
                    Store(account.ProgramEmployeeShares, program.Code, share);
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

        if (newSetupJson != oldSetupJson || newEin != oldEin)
        {
            company.UsPayroll = setup;
            company.Ein = newEin;

            HistoryFields.UsSetup.Note(history, company);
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
        }

        IsOpen = false;

        if (_thenRunPayroll && !HasMissing)
        {
            App.PayRunModalsViewModel?.OpenRunModal();
        }
    }
}
