using System.Globalization;
using System.Text.RegularExpressions;
using ArgoBooks.Core.Models.Payroll.India.Rates;
using ArgoBooks.Core.Services;
using ArgoBooks.Localization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ArgoBooks.ViewModels;

/// <summary>How the India payroll windows write amounts, dates and months.</summary>
internal static class IndiaPayText
{
    public static string Amount(decimal amount) => MoneyFormat.Number(amount, "INR");

    public static string Rupees(decimal amount) => MoneyFormat.Format(amount, "INR", "₹", 0);

    public static string Date(DateTime date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    public static string LongDate(DateTime date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    public static string MonthName(int month) => new DateTime(2000, month, 1).ToString("MMMM", CultureInfo.InvariantCulture).Translate();

    public static string Percent(decimal share) => (share * 100m).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static string WholePercent(decimal share) => Math.Round(share * 100m, 0, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture) + "%";

    /// <summary>Words joined as "a, b and c".</summary>
    public static string List(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => "{0} and {1}".TranslateFormat(string.Join(", ", items.Take(items.Count - 1)), items[^1]),
    };

    /// <summary>An amount as typed: blank is zero, and anything that isn't a number gives false.</summary>
    public static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (IndiaFieldText.ParseRupees(text) is not { } parsed)
            return false;
        amount = parsed;
        return true;
    }

    public static decimal AmountOf(string? text) => TryAmount(text, out decimal amount) ? amount : 0m;

    public static string Typed(decimal amount) => amount == 0m ? string.Empty : Amount(amount);
}

/// <summary>One salary component on the employee window's Salary tab: its monthly amount as typed, and the year's.</summary>
public sealed partial class IndiaSalaryRow : ObservableObject
{
    private readonly Action _changed;

    public IndiaSalaryRow(IReadOnlyList<IndiaChoice<string>> choices, string componentId, decimal amount, bool isPicked, Action changed)
    {
        _changed = changed;
        Choices = choices;
        _choiceIndex = Math.Max(0, choices.ToList().FindIndex(c => c.Value == componentId));
        _monthly = IndiaPayText.Typed(amount);
        IsPickable = !isPicked;
    }

    public IReadOnlyList<IndiaChoice<string>> Choices { get; }

    /// <summary>A row added with "Add component" picks its component from a list; the rest show the component's name.</summary>
    public bool IsPickable { get; }

    public bool IsNamed => !IsPickable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ComponentId), nameof(Name))]
    private int _choiceIndex;

    public string ComponentId => ChoiceIndex >= 0 && ChoiceIndex < Choices.Count ? Choices[ChoiceIndex].Value : string.Empty;

    public string Name => ChoiceIndex >= 0 && ChoiceIndex < Choices.Count ? Choices[ChoiceIndex].Label : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Yearly))]
    private string _monthly;

    public decimal Amount => IndiaPayText.AmountOf(Monthly);

    public bool IsValid => IndiaPayText.TryAmount(Monthly, out decimal amount) && amount >= 0m;

    public string Yearly => IsValid && Amount != 0m ? IndiaPayText.Amount(Amount * 12) : string.Empty;

    partial void OnChoiceIndexChanged(int value) => _changed();

    partial void OnMonthlyChanged(string value) => _changed();
}

/// <summary>A worked-out line under the salary: gross pay, the employer's costs and the cost to the company.</summary>
public sealed record IndiaFigureRow(string Name, string Monthly, string Yearly);

/// <summary>A deduction the employee declares for the old regime, and whether its proof has come in.</summary>
public sealed partial class IndiaDeclarationRow(string key, string name, string limit, bool asksForProof, decimal amount, bool proof, Action changed)
    : ObservableObject
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    public string Limit { get; } = limit;

    public bool HasLimit => Limit.Length > 0;

    public bool AsksForProof { get; } = asksForProof;

    [ObservableProperty]
    private string _declared = IndiaPayText.Typed(amount);

    [ObservableProperty]
    private bool _proofReceived = proof;

    public bool IsValid => IndiaPayText.TryAmount(Declared, out decimal value) && value >= 0m;

    public decimal Amount => IndiaPayText.AmountOf(Declared);

    partial void OnDeclaredChanged(string value) => changed();

    partial void OnProofReceivedChanged(bool value) => changed();
}

/// <summary>A line of the tax card on the Income tax tab.</summary>
public sealed record IndiaEmployeeTaxLine(string Name, string Amount, bool IsTotal = false);

/// <summary>An amount an earlier employer paid or took this tax year.</summary>
public sealed partial class IndiaEarlierEmployerRow(string key, string name, string note, decimal amount, Action changed) : ObservableObject
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    public string Note { get; } = note;

    public bool HasNote => Note.Length > 0;

    [ObservableProperty]
    private string _amount = IndiaPayText.Typed(amount);

    public bool IsValid => IndiaPayText.TryAmount(Amount, out decimal value) && value >= 0m;

    public decimal Value => IndiaPayText.AmountOf(Amount);

    partial void OnAmountChanged(string value) => changed();
}

/// <summary>A month this tax year the company paid the employee before it ran payroll in Argo Books.</summary>
public sealed partial class IndiaEarlierMonthRow : ObservableObject
{
    private readonly Action _changed;

    public IndiaEarlierMonthRow(DateTime month, Core.Models.Payroll.India.IndiaEarlierMonth? saved, Action changed)
    {
        _changed = changed;
        Month = month;
        _gross = IndiaPayText.Typed(saved?.Gross ?? 0m);
        _providentFund = IndiaPayText.Typed(saved?.ProvidentFund ?? 0m);
        _esi = IndiaPayText.Typed(saved?.Esi ?? 0m);
        _professionalTax = IndiaPayText.Typed(saved?.ProfessionalTax ?? 0m);
        _welfareFund = IndiaPayText.Typed(saved?.LabourWelfareFund ?? 0m);
        _tds = IndiaPayText.Typed(saved?.Tds ?? 0m);
    }

    public DateTime Month { get; }

    public string MonthLabel => Month.ToString("MMM yyyy", CultureInfo.InvariantCulture);

    [ObservableProperty]
    private string _gross;

    [ObservableProperty]
    private string _providentFund;

    [ObservableProperty]
    private string _esi;

    [ObservableProperty]
    private string _professionalTax;

    [ObservableProperty]
    private string _welfareFund;

    [ObservableProperty]
    private string _tds;

    private IEnumerable<string> Texts => [Gross, ProvidentFund, Esi, ProfessionalTax, WelfareFund, Tds];

    public bool IsValid => Texts.All(t => IndiaPayText.TryAmount(t, out decimal value) && value >= 0m);

    public bool IsEmpty => Texts.All(t => IndiaPayText.AmountOf(t) == 0m);

    public Core.Models.Payroll.India.IndiaEarlierMonth ToSaved() => new()
    {
        Month = Month,
        Gross = IndiaPayText.AmountOf(Gross),
        ProvidentFund = IndiaPayText.AmountOf(ProvidentFund),
        Esi = IndiaPayText.AmountOf(Esi),
        ProfessionalTax = IndiaPayText.AmountOf(ProfessionalTax),
        LabourWelfareFund = IndiaPayText.AmountOf(WelfareFund),
        Tds = IndiaPayText.AmountOf(Tds),
    };

    public string Snapshot() => string.Join('|', Texts);

    partial void OnGrossChanged(string value) => _changed();

    partial void OnProvidentFundChanged(string value) => _changed();

    partial void OnEsiChanged(string value) => _changed();

    partial void OnProfessionalTaxChanged(string value) => _changed();

    partial void OnWelfareFundChanged(string value) => _changed();

    partial void OnTdsChanged(string value) => _changed();
}

/// <summary>An ID a state gives the employee for one of its levies, such as Madhya Pradesh's Samagra ID, checked against the state's pattern.</summary>
public sealed partial class IndiaStateIdRow(string key, IndiaIdFormat format, string text) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = format.Name;

    public string Example { get; } = format.Example;

    [ObservableProperty]
    private string _text = text;

    [ObservableProperty]
    private string _error = string.Empty;

    public string Cleaned => Text.Trim().ToUpperInvariant();

    /// <summary>Blank is allowed, so someone can be paid before the state gives them the ID.</summary>
    public bool Check()
    {
        bool ok = Cleaned.Length == 0 || format.Pattern.Length == 0 || Regex.IsMatch(Cleaned, format.Pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        Error = ok ? string.Empty : "{0} should look like {1}.".TranslateFormat(Label, Example);
        return ok;
    }
}
