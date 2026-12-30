using System.Globalization;
using ArgoBooks.Core.Models.Payroll.Za;
using ArgoBooks.Core.Services;
using ArgoBooks.Core.Services.Payroll.Za;
using ArgoBooks.Localization;
using ArgoBooks.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ArgoBooks.ViewModels;

/// <summary>How the South African payroll windows write amounts, dates and months.</summary>
internal static class ZaPayText
{
    public static string Amount(decimal amount) => MoneyFormat.Number(amount, "ZAR");

    public static string Rand(decimal amount) => MoneyFormat.Format(amount, "ZAR", "R", 2);

    public static string WholeRand(decimal amount) => MoneyFormat.Format(amount, "ZAR", "R", 0);

    public static string Date(DateTime date) => DateFormatService.Format(date);

    public static string MonthName(int month) => new DateTime(2000, month, 1).ToString("MMMM", CultureInfo.InvariantCulture).Translate();

    /// <summary>A month as "December 2026".</summary>
    public static string Month(DateTime date) => "{0} {1}".TranslateFormat(MonthName(date.Month), date.Year);

    /// <summary>A date as "1 March 2026".</summary>
    public static string LongDate(DateTime date) => "{0} {1} {2}".TranslateFormat(date.Day, MonthName(date.Month), date.Year);

    // The names are written out so the translation tool finds them, as the dates only ever ask for them by number.
    private static readonly string[] ShortMonths = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    private static readonly string[] ShortDays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

    public static string ShortMonth(DateTime date) => ShortMonths[date.Month - 1].Translate();

    /// <summary>A date as "7 Jan".</summary>
    public static string DayMonth(DateTime date) => $"{date.Day} {ShortMonth(date)}";

    /// <summary>A date as "7 Jan 2027".</summary>
    public static string ShortDate(DateTime date) => "{0} {1} {2}".TranslateFormat(date.Day, ShortMonth(date), date.Year);

    /// <summary>A due day as "Thu 7 Jan".</summary>
    public static string DueDay(DateTime date) => $"{ShortDays[(int)date.DayOfWeek].Translate()} {DayMonth(date)}";

    /// <summary>A share such as 0.01 as "1%".</summary>
    public static string Percent(decimal share) => (share * 100m).ToString("0.##", CultureInfo.InvariantCulture) + "%";

    public static string Number(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string Days(decimal days) => days.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>The day of the month as "25th", for the pay day and fund due day choices.</summary>
    public static string Ordinal(int day) => (day switch
        {
            1 => "1st", 2 => "2nd", 3 => "3rd", 4 => "4th", 5 => "5th", 6 => "6th", 7 => "7th", 8 => "8th",
            9 => "9th", 10 => "10th", 11 => "11th", 12 => "12th", 13 => "13th", 14 => "14th", 15 => "15th", 16 => "16th",
            17 => "17th", 18 => "18th", 19 => "19th", 20 => "20th", 21 => "21st", 22 => "22nd", 23 => "23rd", 24 => "24th",
            25 => "25th", 26 => "26th", 27 => "27th", 28 => "28th", 29 => "29th", 30 => "30th", 31 => "31st",
            _ => day.ToString(CultureInfo.InvariantCulture),
        }).Translate();

    /// <summary>An amount as typed: blank is zero, and anything that isn't a number gives false.</summary>
    public static bool TryAmount(string? text, out decimal amount)
    {
        amount = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        string digits = new((text).Where(c => !char.IsWhiteSpace(c) && c is not (',' or 'R' or '%')).ToArray());
        return decimal.TryParse(digits, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out amount);
    }

    public static decimal AmountOf(string? text) => TryAmount(text, out decimal amount) ? amount : 0m;

    public static string Typed(decimal amount) => amount == 0m ? string.Empty : Amount(amount);

    public static string TypedNumber(decimal value) => value == 0m ? string.Empty : Number(value);

    public static string Digits(string? text) => new((text ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());
}

/// <summary>One entry in a South African window's list: the value saved and the words shown.</summary>
public sealed record ZaChoice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>An industry code in the searchable list, shown as "10710 Manufacture of bakery products".</summary>
public sealed record ZaIndustryChoice(string Code, string Description)
{
    public string Name => $"{Code} {Description}";

    public override string ToString() => Name;
}

/// <summary>A country a passport is issued by, kept by SARS's three-letter code and shown by its name.</summary>
public sealed record ZaCountryChoice(string Code, string Name)
{
    public override string ToString() => Name;
}

/// <summary>One line of a grey card: a name and its amount, the totals in bold.</summary>
public sealed record ZaTaxLine(string Name, string Amount, bool IsTotal = false);

/// <summary>An allowance paid every month, as typed on the Pay tab.</summary>
public sealed partial class ZaAllowanceRow : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<ZaAllowanceRow> _remove;

    public ZaAllowanceRow(IReadOnlyList<ZaChoice<ZaAllowanceKind>> kinds, ZaFixedAllowance allowance, Action changed, Action<ZaAllowanceRow> remove)
    {
        _changed = changed;
        _remove = remove;
        Kinds = kinds;
        _kindIndex = Math.Max(0, kinds.ToList().FindIndex(k => k.Value == allowance.Kind));
        _name = allowance.Name;
        _monthly = ZaPayText.Typed(allowance.MonthlyAmount);
        _mostlyBusiness = allowance.MostlyBusiness;
    }

    public IReadOnlyList<ZaChoice<ZaAllowanceKind>> Kinds { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTravel))]
    private int _kindIndex;

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private string _monthly;

    [ObservableProperty]
    private bool _mostlyBusiness;

    public ZaAllowanceKind Kind => KindIndex >= 0 && KindIndex < Kinds.Count ? Kinds[KindIndex].Value : ZaAllowanceKind.OtherTaxable;

    public bool IsTravel => Kind == ZaAllowanceKind.Travel;

    public bool IsValid => ZaPayText.TryAmount(Monthly, out decimal amount) && amount >= 0m;

    public bool IsComplete => Name.Trim().Length > 0 && ZaPayText.AmountOf(Monthly) > 0m;

    public ZaFixedAllowance ToSaved() => new()
    {
        Kind = Kind,
        Name = Name.Trim(),
        MonthlyAmount = ZaPayText.AmountOf(Monthly),
        MostlyBusiness = IsTravel && MostlyBusiness,
    };

    public string Snapshot() => $"{KindIndex}:{Name}:{Monthly}:{MostlyBusiness}";

    // A name left as the last kind's own name follows the kind, so picking a kind fills the name in.
    partial void OnKindIndexChanged(int oldValue, int newValue)
    {
        string oldName = oldValue >= 0 && oldValue < Kinds.Count ? Kinds[oldValue].Label : string.Empty;
        if ((Name.Trim().Length == 0 || Name == oldName) && newValue >= 0 && newValue < Kinds.Count)
            Name = Kinds[newValue].Label;
        _changed();
    }

    partial void OnMonthlyChanged(string value) => _changed();

    partial void OnMostlyBusinessChanged(bool value) => _changed();

    partial void OnNameChanged(string value) => _changed();

    [RelayCommand]
    private void Remove() => _remove(this);
}

/// <summary>A staff loan on the Pay tab: a summary line, and the editor its Edit button opens.</summary>
public sealed partial class ZaLoanRow : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<ZaLoanRow> _remove;

    public ZaLoanRow(ZaStaffLoan loan, bool editing, Action changed, Action<ZaLoanRow> remove)
    {
        _changed = changed;
        _remove = remove;
        Id = loan.Id;
        _name = loan.Name;
        _lentOn = loan.LentOn == default ? null : new DateTimeOffset(loan.LentOn);
        _amount = ZaPayText.Typed(loan.Amount);
        _interest = ZaPayText.Number(loan.InterestRate * 100m);
        _repayment = ZaPayText.Typed(loan.RepaymentPerPay);
        _isEditing = editing;
    }

    public string Id { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private DateTimeOffset? _lentOn;

    [ObservableProperty]
    private string _amount;

    [ObservableProperty]
    private string _interest;

    [ObservableProperty]
    private string _repayment;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummary))]
    private bool _isEditing;

    public bool IsSummary => !IsEditing;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string _owing = string.Empty;

    public bool IsValid =>
        ZaPayText.TryAmount(Amount, out decimal amount) && amount >= 0m
        && ZaPayText.TryAmount(Interest, out decimal interest) && interest >= 0m && interest <= 100m
        && ZaPayText.TryAmount(Repayment, out decimal repayment) && repayment >= 0m;

    public bool IsComplete => LentOn != null && ZaPayText.AmountOf(Amount) > 0m;

    public ZaStaffLoan ToSaved() => new()
    {
        Id = Id,
        Name = Name.Trim().Length > 0 ? Name.Trim() : "Staff loan".Translate(),
        LentOn = LentOn?.Date ?? default,
        Amount = ZaPayText.AmountOf(Amount),
        InterestRate = ZaPayText.AmountOf(Interest) / 100m,
        RepaymentPerPay = ZaPayText.AmountOf(Repayment),
    };

    public string Snapshot() => $"{Id}:{Name}:{LentOn}:{Amount}:{Interest}:{Repayment}";

    partial void OnNameChanged(string value) => _changed();

    partial void OnLentOnChanged(DateTimeOffset? value) => _changed();

    partial void OnAmountChanged(string value) => _changed();

    partial void OnInterestChanged(string value) => _changed();

    partial void OnRepaymentChanged(string value) => _changed();

    [RelayCommand]
    private void Edit() => IsEditing = !IsEditing;

    [RelayCommand]
    private void Remove() => _remove(this);
}

/// <summary>A retirement fund or union the employee belongs to, with both sides' contributions, on the Funds tab.</summary>
public sealed partial class ZaFundRow : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<ZaFundRow> _remove;

    public ZaFundRow(IReadOnlyList<ZaChoice<string>> funds, IReadOnlyList<ZaChoice<ZaFundBasis>> bases, ZaFundMembership membership, Action changed, Action<ZaFundRow> remove)
    {
        _changed = changed;
        _remove = remove;
        Funds = funds;
        Bases = bases;
        _fundIndex = Math.Max(0, funds.ToList().FindIndex(f => f.Value == membership.FundId));
        _basisIndex = Math.Max(0, bases.ToList().FindIndex(b => b.Value == membership.Basis));
        _employee = ZaPayText.TypedNumber(membership.Employee);
        _employer = ZaPayText.TypedNumber(membership.Employer);
    }

    public IReadOnlyList<ZaChoice<string>> Funds { get; }

    public IReadOnlyList<ZaChoice<ZaFundBasis>> Bases { get; }

    [ObservableProperty]
    private int _fundIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Unit))]
    private int _basisIndex;

    [ObservableProperty]
    private string _employee;

    [ObservableProperty]
    private string _employer;

    [ObservableProperty]
    private string _thisPay = string.Empty;

    public string FundId => FundIndex >= 0 && FundIndex < Funds.Count ? Funds[FundIndex].Value : string.Empty;

    public ZaFundBasis Basis => BasisIndex >= 0 && BasisIndex < Bases.Count ? Bases[BasisIndex].Value : ZaFundBasis.PercentOfSalary;

    public string Unit => Basis == ZaFundBasis.PercentOfSalary ? "% of salary".Translate() : "a month".Translate();

    public bool IsValid =>
        ZaPayText.TryAmount(Employee, out decimal employee) && employee >= 0m
        && ZaPayText.TryAmount(Employer, out decimal employer) && employer >= 0m
        && (Basis != ZaFundBasis.PercentOfSalary || (employee <= 100m && employer <= 100m));

    public ZaFundMembership ToSaved() => new()
    {
        FundId = FundId,
        Basis = Basis,
        Employee = ZaPayText.AmountOf(Employee),
        Employer = ZaPayText.AmountOf(Employer),
    };

    public string Snapshot() => $"{FundIndex}:{BasisIndex}:{Employee}:{Employer}";

    partial void OnFundIndexChanged(int value) => _changed();

    partial void OnBasisIndexChanged(int value) => _changed();

    partial void OnEmployeeChanged(string value) => _changed();

    partial void OnEmployerChanged(string value) => _changed();

    [RelayCommand]
    private void Remove() => _remove(this);
}

/// <summary>One figure on the Before Argo tab, kept by its IRP5 code or by what it is.</summary>
public sealed partial class ZaBeforeArgoRow(string key, string name, decimal amount, bool isCount, Action changed) : ObservableObject
{
    public string Key { get; } = key;

    public string Name { get; } = name;

    /// <summary>The number of pays, typed as a whole number rather than an amount.</summary>
    public bool IsCount { get; } = isCount;

    [ObservableProperty]
    private string _amount = isCount ? (amount == 0m ? string.Empty : ((int)amount).ToString(CultureInfo.InvariantCulture)) : ZaPayText.Typed(amount);

    public decimal Value => ZaPayText.AmountOf(Amount);

    public bool IsValid => ZaPayText.TryAmount(Amount, out decimal value) && value >= 0m && (!IsCount || value == Math.Floor(value));

    partial void OnAmountChanged(string value) => changed();
}
