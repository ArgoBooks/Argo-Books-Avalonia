using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll;
using ArgoBooks.Core.Models.Payroll.India;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services.Payroll.India;
using ArgoBooks.Core.Services.Payroll.India.Rates;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreComponent = ArgoBooks.Core.Models.Payroll.India.IndiaSalaryComponent;

namespace ArgoBooks.ViewModels;

/// <summary>A salary component on the salary components window, with how the Labour Codes and income tax treat it.</summary>
public sealed partial class IndiaComponentRow : ObservableObject
{
    public static IReadOnlyList<IndiaChoice<IndiaComponentPaidAs>> PaidAsOptions { get; } =
    [
        new(IndiaComponentPaidAs.Monthly, "Monthly amount".Translate()), new(IndiaComponentPaidAs.OvertimeHours, "Hours × 2 × rate".Translate()),
        new(IndiaComponentPaidAs.OneOff, "One-off".Translate()),
    ];

    /// <summary>The law's excluded items in plain words; Basic, DA and retaining allowance always count, so they aren't offered.</summary>
    public static IReadOnlyList<IndiaChoice<IndiaCodeWagesTreatment>> CodeWagesOptions { get; } =
    [
        new(IndiaCodeWagesTreatment.Wages, "Yes".Translate()), new(IndiaCodeWagesTreatment.MedicalAllowance, "Yes: medical allowance".Translate()),
        new(IndiaCodeWagesTreatment.HouseRentAllowance, "No: HRA".Translate()), new(IndiaCodeWagesTreatment.Conveyance, "No: conveyance".Translate()),
        new(IndiaCodeWagesTreatment.TravellingAllowance, "No: travelling allowance".Translate()), new(IndiaCodeWagesTreatment.Overtime, "No: overtime".Translate()),
        new(IndiaCodeWagesTreatment.Bonus, "No: bonus".Translate()), new(IndiaCodeWagesTreatment.Commission, "No: commission".Translate()),
        new(IndiaCodeWagesTreatment.EmployerPfOrPension, "No: employer PF or pension".Translate()), new(IndiaCodeWagesTreatment.Gratuity, "No: gratuity".Translate()),
        new(IndiaCodeWagesTreatment.OtherExcluded, "No: other excluded item".Translate()),
    ];

    public static IReadOnlyList<IndiaChoice<IndiaTaxTreatment>> TaxableOptions { get; } =
    [
        new(IndiaTaxTreatment.Taxable, "Yes".Translate()), new(IndiaTaxTreatment.HraOldRegime, "Part, old regime".Translate()),
        new(IndiaTaxTreatment.Exempt, "No".Translate()),
    ];

    private readonly Action _changed;
    private readonly IndiaCodeWagesTreatment _always;

    public IndiaComponentRow(CoreComponent component, bool isNew, Action changed)
    {
        _changed = changed;
        Id = component.Id;
        IsNew = isNew;
        _name = component.Name;
        IsAlwaysCodeWages = component.CodeWages.IsBasicPay();
        _always = component.CodeWages;
        _paidAsIndex = Index(PaidAsOptions, component.PaidAs);
        _codeWagesIndex = IsAlwaysCodeWages ? 0 : Index(CodeWagesOptions, component.CodeWages);
        _taxableIndex = Index(TaxableOptions, component.Taxable);
    }

    public string Id { get; }

    /// <summary>A component added in this window has a name box; the rest keep their names, which pay runs and payslips already show.</summary>
    public bool IsNew { get; }

    public bool IsNamed => !IsNew;

    [ObservableProperty]
    private string _name;

    public IReadOnlyList<IndiaChoice<IndiaComponentPaidAs>> PaidAsChoices => PaidAsOptions;

    public IReadOnlyList<IndiaChoice<IndiaCodeWagesTreatment>> CodeWagesChoices => CodeWagesOptions;

    public IReadOnlyList<IndiaChoice<IndiaTaxTreatment>> TaxableChoices => TaxableOptions;

    [ObservableProperty]
    private int _paidAsIndex;

    public bool IsAlwaysCodeWages { get; }

    [ObservableProperty]
    private int _codeWagesIndex;

    [ObservableProperty]
    private int _taxableIndex;

    public CoreComponent ToComponent(string id) => new()
    {
        Id = id,
        Name = Name.Trim(),
        PaidAs = PaidAsOptions[Math.Clamp(PaidAsIndex, 0, PaidAsOptions.Count - 1)].Value,
        CodeWages = IsAlwaysCodeWages ? _always : CodeWagesOptions[Math.Clamp(CodeWagesIndex, 0, CodeWagesOptions.Count - 1)].Value,
        Taxable = TaxableOptions[Math.Clamp(TaxableIndex, 0, TaxableOptions.Count - 1)].Value,
    };

    public string Snapshot() => $"{Name}:{PaidAsIndex}:{CodeWagesIndex}:{TaxableIndex}";

    private static int Index<T>(IReadOnlyList<IndiaChoice<T>> options, T value) =>
        Math.Max(0, options.ToList().FindIndex(o => EqualityComparer<T>.Default.Equals(o.Value, value)));

    partial void OnNameChanged(string value) => _changed();

    partial void OnPaidAsIndexChanged(int value) => _changed();

    partial void OnCodeWagesIndexChanged(int value) => _changed();

    partial void OnTaxableIndexChanged(int value) => _changed();
}

/// <summary>The salary components window (P3): what each component is paid as, whether it counts as Code wages, and whether it is taxed.</summary>
public partial class IndiaSalaryComponentsModalViewModel : ViewModelBase
{
    private readonly IndiaPayrollRateService _rates;
    private string _snapshot = string.Empty;

    public IndiaSalaryComponentsModalViewModel(IndiaPayrollRateService? rates = null, DateTime? asOf = null)
    {
        _rates = rates ?? IndiaPayrollRateService.Shared;
        AsOf = asOf;
    }

    public DateTime? AsOf { get; set; }

    private DateTime Today => (AsOf ?? DateTime.Today).Date;

    public event EventHandler? ComponentsSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<IndiaComponentRow> Components { get; } = [];

    [ObservableProperty]
    private string _check = string.Empty;

    [ObservableProperty]
    private string _error = string.Empty;

    public bool HasChanges => Snapshot() != _snapshot;

    public void Open()
    {
        IndiaPayrollSetup setup = Data?.Settings.Company.IndiaPayroll ?? new IndiaPayrollSetup();
        Components.Clear();
        foreach (CoreComponent component in setup.Components)
            Components.Add(new IndiaComponentRow(component, isNew: false, Refresh));
        Error = string.Empty;
        _snapshot = Snapshot();
        IsOpen = true;
        if (_rates.IsLoaded)
            Refresh();
        else
            _ = RefreshOnceReadAsync();
    }

    private async Task RefreshOnceReadAsync()
    {
        try
        {
            await _rates.LoadAsync();
        }
        catch (Exception ex)
        {
            App.ErrorLogger?.LogError(ex, Core.Models.Telemetry.ErrorCategory.UI, "Payroll.LoadIndiaRates");
        }

        Refresh();
    }

    [RelayCommand]
    private async Task RequestCloseAsync()
    {
        if (HasChanges && !await ConfirmDiscardEditsAsync())
            return;
        IsOpen = false;
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void AddComponent()
    {
        Components.Add(new IndiaComponentRow(new CoreComponent { Name = string.Empty, CodeWages = IndiaCodeWagesTreatment.Wages }, isNew: true, Refresh));
        Refresh();
    }

    /// <summary>Works out the left-out share for the employee nearest to half, the one a change to the components affects first.</summary>
    private void Refresh()
    {
        IndiaPayrollRateTable? rates = _rates.IsLoaded
            ? _rates.GetForDate(Today) ?? _rates.GetAll().OrderByDescending(t => t.EffectiveFrom).FirstOrDefault()
            : null;
        if (rates == null || Data is not { } data)
        {
            Check = string.Empty;
            return;
        }

        var setup = new IndiaPayrollSetup { Components = Components.Select(r => r.ToComponent(r.Id)).ToList() };
        var nearest = data.Employees
            .Where(e => !e.IsArchived && e.India?.SalaryOn(Today) is not null)
            .Select(e =>
            {
                List<IndiaComponentAmount> salary = e.India!.SalaryOn(Today)!.Components;
                return (Employee: e, Wages: IndiaEmployeeFigures.CodeWages(salary, setup, rates));
            })
            .Where(x => x.Wages.Total > 0m)
            .OrderByDescending(x => x.Wages.LeftOutShare)
            .FirstOrDefault();

        if (nearest.Employee == null)
        {
            Check = string.Empty;
            return;
        }

        IndiaCodeWages w = nearest.Wages;
        string share = IndiaPayText.WholePercent(w.LeftOutShare);
        Check = w.AddedBack > 0m
            ? "{0}: left-out items {1} of {2} ({3}). Over half, so {4} counts as wages.".TranslateFormat(
                nearest.Employee.Name, IndiaPayText.Rupees(w.LeftOut), IndiaPayText.Rupees(w.Total), share, IndiaPayText.Rupees(w.AddedBack))
            : "{0}: left-out items {1} of {2} ({3}). Under half, so nothing is added.".TranslateFormat(
                nearest.Employee.Name, IndiaPayText.Rupees(w.LeftOut), IndiaPayText.Rupees(w.Total), share);
    }

    [RelayCommand]
    private void Save()
    {
        if (!IsOpen || Data is not { } data)
            return;
        if (Components.Any(r => string.IsNullOrWhiteSpace(r.Name)))
        {
            Error = "Enter a name for each component.".Translate();
            return;
        }

        Error = string.Empty;
        IndiaPayrollSetup setup = data.Settings.Company.IndiaPayroll ??= new IndiaPayrollSetup();
        List<CoreComponent> before = Copy(setup.Components);
        var ids = setup.Components.Select(c => c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<CoreComponent> after = Components.Select(r => r.ToComponent(r.IsNew ? NewId(r.Name, ids) : r.Id)).ToList();
        setup.Components = Copy(after);

        HistoryFields.IndiaSalaryComponents.Note(before, after);
        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change salary components",
            () => Put(data, before),
            () => Put(data, after)));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        ComponentsSaved?.Invoke(this, EventArgs.Empty);
    }

    private void Put(CompanyData data, List<CoreComponent> components)
    {
        (data.Settings.Company.IndiaPayroll ??= new IndiaPayrollSetup()).Components = Copy(components);
        App.CompanyManager?.MarkAsChanged();
        ComponentsSaved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>An id from the name, such as "medical-allowance", made unique among the components already saved.</summary>
    private static string NewId(string name, HashSet<string> taken)
    {
        var slug = new StringBuilder();
        foreach (char c in name.Trim().ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
                slug.Append(c);
            else if (slug.Length > 0 && slug[^1] != '-')
                slug.Append('-');
        }

        string id = slug.ToString().Trim('-');
        if (id.Length == 0)
            id = "component";
        string unique = id;
        for (int n = 2; taken.Contains(unique); n++)
            unique = $"{id}-{n}";
        taken.Add(unique);
        return unique;
    }

    private static List<CoreComponent> Copy(List<CoreComponent> components) =>
        JsonSerializer.Deserialize<List<CoreComponent>>(JsonSerializer.Serialize(components))!;

    private string Snapshot() => string.Join(';', Components.Select(c => c.Snapshot()));
}
