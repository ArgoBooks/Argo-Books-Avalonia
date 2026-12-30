using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using ArgoBooks.Core.Data;
using ArgoBooks.Core.Models.Payroll.Sg;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>A pay item on the pay items window, with how it is paid, how CPF counts it and the IR8A box it goes in.</summary>
public sealed partial class SgPayItemRow : ObservableObject
{
    private static readonly SgPaidAs[] PaidAsValues =
        [SgPaidAs.MonthlyAmount, SgPaidAs.OneOff, SgPaidAs.HoursTimesRate, SgPaidAs.OvertimeHours, SgPaidAs.DaysDailyBasic, SgPaidAs.DaysDailyGross];

    private static readonly SgCpfWage[] CpfValues = [SgCpfWage.Ordinary, SgCpfWage.Additional, SgCpfWage.None];

    private static readonly SgIr8aBox[] BoxValues =
    [
        SgIr8aBox.Salary, SgIr8aBox.Bonus, SgIr8aBox.DirectorFees, SgIr8aBox.Allowances, SgIr8aBox.Commission,
        SgIr8aBox.LumpSum, SgIr8aBox.LossOfOffice, SgIr8aBox.Pension, SgIr8aBox.NotTaxable,
    ];

    /// <summary>The reasons IRAS accepts for leaving pay off the IR8A, saved in English as the item's reason.</summary>
    private static readonly string[] ReasonValues = ["Reimbursement of work expenses", "Medical or dental reimbursement", "Other"];

    public static IReadOnlyList<string> PaidAsOptions { get; } =
    [
        "Monthly amount".Translate(), "One-off".Translate(), "Hours × rate".Translate(), "Hours × 1.5 × hourly basic".Translate(),
        "Days × daily basic".Translate(), "Days × daily gross".Translate(),
    ];

    public static IReadOnlyList<string> CpfOptions { get; } = ["Ordinary".Translate(), "Additional".Translate(), "None".Translate()];

    public static IReadOnlyList<string> BoxOptions { get; } =
    [
        "a) Salary".Translate(), "b) Bonus".Translate(), "c) Director's fees".Translate(), "d1) Allowances".Translate(), "d2) Commission".Translate(),
        "d3) Lump sum (gratuity, notice pay, ex-gratia)".Translate(), "d3) Compensation for loss of office".Translate(), "d4) Pension".Translate(),
        "Not taxable".Translate(),
    ];

    public static IReadOnlyList<string> ReasonOptions { get; } =
        ["Reimbursement of work expenses".Translate(), "Medical or dental reimbursement".Translate(), "Other".Translate()];

    public static IReadOnlyList<string> InGrossRateOptions { get; } = ["Yes".Translate(), "No".Translate()];

    private static readonly int NotTaxableIndex = Array.IndexOf(BoxValues, SgIr8aBox.NotTaxable);

    private readonly Action _changed;
    private readonly Action<SgPayItemRow> _remove;

    public SgPayItemRow(SgPayItem item, bool isNew, bool inUse, Action changed, Action<SgPayItemRow> remove)
    {
        _changed = changed;
        _remove = remove;
        Id = item.Id;
        Role = item.Role;
        BuiltIn = item.BuiltIn;
        IsNew = isNew;
        CanDelete = !item.BuiltIn && !inUse;
        _name = item.Name;
        _paidAsIndex = Math.Max(0, Array.IndexOf(PaidAsValues, item.PaidAs));
        _cpfIndex = Math.Max(0, Array.IndexOf(CpfValues, item.Cpf));
        _boxIndex = Array.IndexOf(BoxValues, item.Ir8aBox);
        _reasonIndex = item.Ir8aBox == SgIr8aBox.NotTaxable && item.NotTaxableReason is { } reason ? Array.IndexOf(ReasonValues, reason) : -1;
        _inGrossRateIndex = item.InGrossRate ? 0 : 1;
    }

    public string Id { get; }

    public SgItemRole Role { get; }

    public bool BuiltIn { get; }

    public bool IsNew { get; }

    /// <summary>The engine works out built-in items by what they are for, so only an added item picks how it is paid.</summary>
    public bool ChoosesPaidAs => !BuiltIn;

    /// <summary>A built-in item can't go, and nor can an item someone's salary lists, since their next pay run would have nothing to pay it as.</summary>
    public bool CanDelete { get; }

    public IReadOnlyList<string> PaidAsChoices => PaidAsOptions;

    public IReadOnlyList<string> CpfChoices => CpfOptions;

    public IReadOnlyList<string> BoxChoices => BoxOptions;

    public IReadOnlyList<string> ReasonChoices => ReasonOptions;

    public IReadOnlyList<string> InGrossRateChoices => InGrossRateOptions;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PaidAsText))]
    private int _paidAsIndex;

    public string PaidAsText => PaidAsOptions[Math.Clamp(PaidAsIndex, 0, PaidAsOptions.Count - 1)];

    [ObservableProperty]
    private int _cpfIndex;

    /// <summary>The IR8A box as a place in <see cref="BoxChoices"/>; -1 until one is picked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotTaxable))]
    private int _boxIndex;

    public bool IsNotTaxable => BoxIndex == NotTaxableIndex;

    [ObservableProperty]
    private int _reasonIndex;

    [ObservableProperty]
    private int _inGrossRateIndex;

    public bool HasBox => BoxIndex >= 0 && BoxIndex < BoxValues.Length;

    public bool HasReason => !IsNotTaxable || (ReasonIndex >= 0 && ReasonIndex < ReasonValues.Length);

    public SgPayItem ToItem(string id) => new()
    {
        Id = id,
        Name = Name.Trim(),
        Role = Role,
        PaidAs = PaidAsValues[Math.Clamp(PaidAsIndex, 0, PaidAsValues.Length - 1)],
        Cpf = CpfValues[Math.Clamp(CpfIndex, 0, CpfValues.Length - 1)],
        Ir8aBox = HasBox ? BoxValues[BoxIndex] : SgIr8aBox.Unset,
        NotTaxableReason = IsNotTaxable && HasReason ? ReasonValues[ReasonIndex] : null,
        InGrossRate = InGrossRateIndex == 0,
        BuiltIn = BuiltIn,
    };

    public string Snapshot() => $"{Name}:{PaidAsIndex}:{CpfIndex}:{BoxIndex}:{ReasonIndex}:{InGrossRateIndex}";

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private void Remove()
    {
        if (CanDelete)
            _remove(this);
    }

    partial void OnNameChanged(string value) => _changed();

    partial void OnPaidAsIndexChanged(int value) => _changed();

    partial void OnCpfIndexChanged(int value) => _changed();

    partial void OnBoxIndexChanged(int value) => _changed();

    partial void OnReasonIndexChanged(int value) => _changed();

    partial void OnInGrossRateIndexChanged(int value) => _changed();
}

/// <summary>The pay items window (P3): how each kind of pay is paid, how CPF counts it and which IR8A box it goes in.</summary>
public partial class SgPayItemsModalViewModel : ViewModelBase
{
    private string _snapshot = string.Empty;

    /// <summary>The date the screens tool sets on every window; the pay items read no dates.</summary>
    public DateTime? AsOf { get; set; }

    /// <summary>Raised after a save or its undo, so the pages and windows showing pay items can refresh.</summary>
    public event EventHandler? ItemsSaved;

    private static CompanyData? Data => App.CompanyManager?.CompanyData;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<SgPayItemRow> Items { get; } = [];

    [ObservableProperty]
    private string _error = string.Empty;

    public bool HasChanges => Snapshot() != _snapshot;

    public void Open()
    {
        CompanyData? data = Data;
        List<SgPayItem> saved = data?.Settings.Company.SgPayroll?.PayItems ?? [];
        // A built-in item missing from an older file comes back, so every payroll has all thirteen.
        IEnumerable<SgPayItem> items = saved.Count == 0
            ? SgPayItem.Defaults()
            : saved.Concat(SgPayItem.Defaults().Where(d => !saved.Any(s => Same(s.Id, d.Id))));
        HashSet<string> inUse = InSalaries(data);

        Items.Clear();
        foreach (SgPayItem item in items)
            Items.Add(new SgPayItemRow(item, isNew: false, inUse.Contains(item.Id), Changed, Remove));
        Error = string.Empty;
        _snapshot = Snapshot();
        IsOpen = true;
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
    private void AddItem()
    {
        var item = new SgPayItem { Role = SgItemRole.Custom, PaidAs = SgPaidAs.MonthlyAmount, Cpf = SgCpfWage.Ordinary, Ir8aBox = SgIr8aBox.Unset };
        Items.Add(new SgPayItemRow(item, isNew: true, inUse: false, Changed, Remove));
    }

    private void Remove(SgPayItemRow row) => Items.Remove(row);

    private void Changed() => Error = string.Empty;

    [RelayCommand]
    private void Save()
    {
        if (!IsOpen || Data is not { } data)
            return;
        if (Problem() is { } problem)
        {
            Error = problem;
            return;
        }

        Error = string.Empty;
        SgPayrollSetup setup = data.Settings.Company.SgPayroll ??= new SgPayrollSetup();
        List<SgPayItem> before = Copy(setup.PayItems);
        var ids = setup.PayItems.Select(i => i.Id).Concat(Items.Where(r => !r.IsNew).Select(r => r.Id)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<SgPayItem> after = Items.Select(r => r.ToItem(r.IsNew ? NewId(r.Name, ids) : r.Id)).ToList();
        setup.PayItems = Copy(after);

        App.UndoRedoManager.RecordAction(new DelegateAction(
            "Change pay items",
            () => Put(data, before),
            () => Put(data, after)));

        App.CompanyManager?.MarkAsChanged();
        IsOpen = false;
        ItemsSaved?.Invoke(this, EventArgs.Empty);
        App.SgPayrollHub?.RaiseChanged();
    }

    /// <summary>What stops the items saving: an item without a name, without an IR8A box, or not taxable without a reason.</summary>
    private string? Problem()
    {
        if (Items.Any(r => string.IsNullOrWhiteSpace(r.Name)))
            return "Enter a name for each item.".Translate();
        if (Items.FirstOrDefault(r => !r.HasBox) is { } unboxed)
            return "Pick an IR8A box for {0}.".TranslateFormat(unboxed.Name.Trim());
        if (Items.FirstOrDefault(r => !r.HasReason) is { } unexplained)
            return "Pick why {0} is not taxable.".TranslateFormat(unexplained.Name.Trim());
        return null;
    }

    private void Put(CompanyData data, List<SgPayItem> items)
    {
        (data.Settings.Company.SgPayroll ??= new SgPayrollSetup()).PayItems = Copy(items);
        App.CompanyManager?.MarkAsChanged();
        ItemsSaved?.Invoke(this, EventArgs.Empty);
        App.SgPayrollHub?.RaiseChanged();
    }

    /// <summary>The items any employee's salary lists, at any date.</summary>
    private static HashSet<string> InSalaries(CompanyData? data) =>
        (data?.Employees ?? [])
            .Where(e => e.Sg != null)
            .SelectMany(e => e.Sg!.Salaries.SelectMany(s => s.Items).Select(i => i.ItemId))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>An id from the name, such as "uniform-allowance", made unique among the items already saved.</summary>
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
            id = "item";
        string unique = id;
        for (int n = 2; taken.Contains(unique); n++)
            unique = $"{id}-{n}";
        taken.Add(unique);
        return unique;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static List<SgPayItem> Copy(List<SgPayItem> items) =>
        JsonSerializer.Deserialize<List<SgPayItem>>(JsonSerializer.Serialize(items))!;

    private string Snapshot() => string.Join(';', Items.Select(r => r.Snapshot()));
}
